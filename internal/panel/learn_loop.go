package panel

import (
	"context"
	"crypto/tls"
	"encoding/json"
	"errors"
	"io"
	"net"
	"net/http"
	"net/netip"
	"strconv"
	"strings"
	"sync"
	"syscall"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

// learnedGroupPrefix names the groups that hold domains the learner filed, one per source group,
// so each learned name uses the same entry node and exits as the group it was seen next to.
const learnedGroupPrefix = "یادگیری خودکار: "

// learnHold is how long a name stays out of the suggestions after a probe. A name that opens from
// here, or does not resolve, is looked at again after this, so a block that comes later is seen.
const learnHold = 6 * time.Hour

// learnRecheckEvery is how often a learned name is probed again from here. learnUnfileAfter
// probes in a row that open take it back out of its learned group: the block has lifted.
// learnRecheckPerTick bounds the probes one tick spends on them.
const (
	learnRecheckEvery   = 30 * time.Minute
	learnUnfileAfter    = 2
	learnRecheckPerTick = 3
)

// recheckState is what the panel remembers about a learned name between two probes. It is saved
// with the learn book, so a restart does not start the count again.
type recheckState struct {
	at    time.Time // when the name was last probed
	opens int       // probes in a row that opened
}

// MarshalJSON saves the state by field names: both fields are unexported, so the default
// marshaling of the struct would drop them.
func (s recheckState) MarshalJSON() ([]byte, error) {
	return json.Marshal(learnRecheckJSON{At: s.at, Opens: s.opens})
}

// UnmarshalJSON reads a state saved by MarshalJSON back.
func (s *recheckState) UnmarshalJSON(b []byte) error {
	var j learnRecheckJSON
	if err := json.Unmarshal(b, &j); err != nil {
		return err
	}
	s.at, s.opens = j.At, j.Opens
	return nil
}

// learnRecheckJSON is the saved form of recheckState.
type learnRecheckJSON struct {
	At    time.Time `json:"at"`
	Opens int       `json:"opens"`
}

// learnLoop checks the suggestions and the learned names every 15 seconds, so a blocked site is
// filed within about a minute of its first visits.
func (p *Panel) learnLoop(ctx context.Context) {
	t := time.NewTicker(15 * time.Second)
	defer t.Stop()
	for {
		select {
		case <-ctx.Done():
			return
		case <-t.C:
			p.learnStep()
			p.learnRecheck()
			p.saveLearnBook()
		}
	}
}

// probeNeeded is how many probes of one name must show a block before the name is filed. One
// answer is often a passing glitch, and filing a working name into the relay group would send its
// traffic through the exits for no reason. A game name cut on its own port is a stronger sign
// (a TCP reset or a dead port on every try), so Layer 4 needs one probe fewer.
const (
	probeNeeded   = 3
	probeNeededL4 = 2
)

// learnFilterHold is how long a name that Iran's own filter cuts stays out of the suggestions.
// Such a name is not a sanction case: the relay is not made for it, so it is not filed and only
// looked at again much later.
const learnFilterHold = 24 * time.Hour

// sanctionHosts is a short list of well-known services that refuse this country for legal
// reasons. Iran cuts most of them at the connection level too, so the probe only ever sees a
// reset or a refused port, never the sanction page. A name under one of these is filed on that
// cut. The list is short on purpose: a name that is only filtered here must not get in.
var sanctionHosts = []string{
	"binance.com", "binance.us", "coinbase.com", "kraken.com", "bybit.com", "okx.com",
	"kucoin.com", "crypto.com", "bitstamp.net", "bitfinex.com", "gemini.com",
	"docker.io", "hub.docker.com", "ghcr.io",
}

// sanctionHostsNow returns the list the admin set in the panel, or the built-in one.
func (p *Panel) sanctionHostsNow() []string {
	if h := config.LoadDNS(p.DB).SanctionHosts; len(h) > 0 {
		return h
	}
	return sanctionHosts
}

// knownSanction reports whether name, or the domain it is under, is a known sanctioned service.
func (p *Panel) knownSanction(name string) bool {
	name = strings.ToLower(name)
	for _, h := range p.sanctionHostsNow() {
		h = strings.ToLower(strings.TrimSpace(h))
		if h == "" {
			continue
		}
		if name == h || strings.HasSuffix(name, "."+h) {
			return true
		}
	}
	return false
}

// filesHere reports whether a probe result is a reason to put the name in a relay group. A
// sanction block (the server answered and refused this country: 451, or a 403 carrying a
// sanction notice, or a plain 403 on Iran-side — a real answer with no bot-check markers) is
// proof on its own, and so is a Layer 4 filter cut (a game name reset on its own ports, with no
// HTTP answer to read). A name that resolves to the filter's sinkhole IPs (10.10.34.x) or is
// cut with a reset or a TLS mismatch is only filed when it is a known sanctioned service
// (sanctionHosts): Iran sinks and resets ordinary filtered sites the same way (social networks
// and the like), and those must not land in the relay on their own.
func (p *Panel) filesHere(res probeResult, layer, name string) bool {
	if res == probeGeo {
		return true
	}
	if layer == "L4" && res == probeFilter {
		return true
	}
	if res != probeFilter && res != probeProtocol && res != probeSinkhole {
		return false
	}
	return p.knownSanction(name)
}

// onlineFromHere reports whether this server still reaches the internet at all. A probe only
// proves a block when the server itself is online: during an outage every name looks cut, and a
// wave of wrong names would land in the relay group. The answer is cached for a minute.
var (
	controlMu sync.Mutex
	controlAt time.Time
	controlOK bool
)

func onlineFromHere() bool {
	controlMu.Lock()
	defer controlMu.Unlock()
	if !controlAt.IsZero() && time.Since(controlAt) < time.Minute {
		return controlOK
	}
	controlAt = time.Now()
	d := &net.Dialer{Timeout: 4 * time.Second}
	c, err := d.Dial("tcp", "1.1.1.1:443")
	if err == nil {
		c.Close()
	}
	controlOK = err == nil
	return controlOK
}

// The probes and the online check hit the network; learnStep goes through these variables so
// tests can replace them.
var (
	learnProbeDirect = probeDirect
	learnProbeL4     = probeL4
	learnOnline      = onlineFromHere
)

// learnStep probes a few suggestions. A name blocked from here goes into the learned group of its
// source: an answer page that refuses this country (403/451), a TLS version or cipher mismatch,
// or a reset, timeout or refused connection. A name that opens and one that does not resolve are
// held and looked at again later.
func (p *Panel) learnStep() {
	if p.learner == nil {
		return
	}
	const perTick = 10
	probed := 0
	// one digest message per tick: the names filed in this pass
	var learned []string
	defer func() {
		if len(learned) > 0 {
			p.learnDigest(learned, true)
		}
	}()
	// groups change only on Rebuild: one load serves the whole pass, the
	// per-suggestion DB.Group round trip is gone
	groups, _ := p.DB.Groups()
	byID := map[int64]*store.Group{}
	for _, g := range groups {
		byID[g.ID] = g
	}
	var fallback, l7 *store.Group
	var fallbackErr, l7Err error
	fallbackDone, l7Done := false, false
	for _, s := range p.learner.Suggestions() {
		if probed >= perTick {
			return
		}
		repeated := s.GroupID == 0
		src := byID[s.GroupID]
		if repeated {
			// repeated with no group before it (the blocked-site case): borrow the relay of an
			// existing L7 group, so the learned name goes out the same exits
			if !fallbackDone {
				fallback, fallbackErr = p.fallbackGroupFor()
				fallbackDone = true
			}
			if fallbackErr != nil {
				// nothing to attach to yet: the name waits until a group exists
				continue
			}
			src = fallback
		} else if src == nil || (src.Layer != "L7" && src.Layer != "L4") {
			continue
		}
		if last, ok := p.lastProbe(s.Name); ok && blockedFromHere(last) && config.LoadDNS(p.DB).AutoOff {
			continue // the admin files blocked names by hand: no need to ask again
		}
		probed++
		var res probeResult
		switch {
		case !repeated && src.Layer == "L4":
			// a game or app that does not use HTTPS: ask the ports of its group
			res = learnProbeL4(s.Name, src.Ports)
		case !repeated:
			res = learnProbeDirect(s.Name)
		default:
			// A repeated name can be a blocked website while the admin pointed repeated names
			// at a Layer 4 group for missing games. The HTTPS probe runs first: a sanction page
			// or the filter's sinkhole means a website, which goes to the Layer 7 learned group
			// whatever ports the Layer 4 group forwards. Everything else is tried on the ports
			// of the configured group after all.
			res = learnProbeDirect(s.Name)
			if p.filesHere(res, "L7", s.Name) {
				if !l7Done {
					l7, l7Err = p.fallbackGroup()
					l7Done = true
				}
				if l7Err == nil {
					src = l7
				}
			} else if src.Layer == "L4" {
				res = learnProbeL4(s.Name, src.Ports)
			}
		}
		p.setSeen(s.Name, res)
		if !blockedFromHere(res) {
			// the page opened, or the name does not resolve: nothing to file. Look again later,
			// and forget any failed probes of the name.
			p.clearProbe(s.Name)
			p.holdName(s.Name)
			continue
		}
		// a block is only a block while this server can reach the internet at all
		if !learnOnline() {
			p.holdName(s.Name)
			continue
		}
		if !p.filesHere(res, src.Layer, s.Name) {
			// Iran's filter cuts this name, not a sanction: a social network or another site
			// filtered here works abroad on its own, so the relay is not for it. Keep it out of
			// the suggestions for a day and forget the failed probes.
			p.clearProbe(s.Name)
			p.learnHoldFor(s.Name, learnFilterHold)
			continue
		}
		// the relay is what a name blocked from here needs, whichever way the filter cuts it
		need := probeNeeded
		if src.Layer == "L4" {
			need = probeNeededL4
		}
		if n := p.probeFails(s.Name); n < need {
			continue
		}
		if config.LoadDNS(p.DB).AutoOff {
			// the admin files these by hand: the name stays listed
			continue
		}
		if dst, err := p.fileLearned(src, s.Name); err != nil {
			p.holdName(s.Name)
			p.Log.Warn("learned domain not filed", "comp", "dns", "name", s.Name, "err", err)
		} else {
			p.Rebuild()
			p.Log.Info("domain learned", "comp", "dns", "name", s.Name, "group", dst.Name)
			p.DB.Audit(store.AuditEntry{Kind: "dns", Event: "Domain learned", Details: s.Name + " into " + dst.Name})
			learned = append(learned, s.Name)
		}
	}
}

// holdName keeps a name out of the suggestions for learnHold, in memory only.
func (p *Panel) holdName(name string) {
	p.learnHoldFor(name, learnHold)
}

// learnHoldFor keeps a name out of the suggestions for d, in memory only.
func (p *Panel) learnHoldFor(name string, d time.Duration) {
	if p.learner == nil {
		return
	}
	p.learner.Hold(name, time.Now(), d)
}

// probeFails counts the failed probes of a name since the last success, and forgets the count
// when the name opens. The count is saved with the learn book, so a restart does not start it
// again.
func (p *Panel) probeFails(name string) int {
	p.probeMu.Lock()
	defer p.probeMu.Unlock()
	if p.probeCount == nil {
		p.probeCount = map[string]int{}
	}
	p.probeCount[name]++
	p.bookDirty = true
	return p.probeCount[name]
}

var errLearnedOff = errors.New("the learned group of this group is turned off")

// errNoFallback means no enabled L7 group can carry a repeated name.
var errNoFallback = errors.New("no enabled Layer 7 group to carry this name")

// fallbackGroupFor is where a repeated name with no group goes. When the admin picked a Layer 4
// group for the learner, the name is probed on that group's ports and filed into a Layer 4
// learned group: a game that does not use HTTPS cannot work through an L7 relay. Otherwise the
// name falls back to an L7 group with exits.
func (p *Panel) fallbackGroupFor() (*store.Group, error) {
	if id := config.LoadDNS(p.DB).LearnL4Group; id > 0 {
		if g, err := p.DB.Group(id); err == nil && g.Enabled && g.Layer == "L4" && len(g.Ports) > 0 {
			return g, nil
		}
	}
	return p.fallbackGroup()
}

// fallbackGroup is where a repeated name goes when no group domain came before it: the first
// enabled L7 group with exits, most recently used first, so a learned name rides the same
// relay the rest of the blocked traffic already uses.
func (p *Panel) fallbackGroup() (*store.Group, error) {
	groups, err := p.DB.Groups()
	if err != nil {
		return nil, err
	}
	var best *store.Group
	for _, g := range groups {
		if !g.Enabled || g.Layer != "L7" {
			continue
		}
		if len(g.ExitIDs) == 0 && g.NodeID == 0 {
			continue // a plain group with no relay: it would send the name out directly
		}
		if strings.HasPrefix(g.Name, learnedGroupPrefix) {
			continue // never copy a learned group into another
		}
		if best == nil || g.Position > best.Position {
			best = g
		}
	}
	if best == nil {
		return nil, errNoFallback
	}
	return best, nil
}

// localRelay returns this server's own node when it runs a managed outbound (WARP or VLESS). A
// known sanctioned service is usually cut at the connection level, and its own edge often refuses
// the exits of the fleet as well, so such a name goes out through this server's outbound instead.
func (p *Panel) localRelay() *store.Node {
	nodes, err := p.DB.Nodes()
	if err != nil {
		return nil
	}
	for _, n := range nodes {
		if n.Local && n.Enabled && n.L7 && n.OutMode != "" {
			return n
		}
	}
	return nil
}

// fileLearned adds name to the learned group of src and returns that group. The caller rebuilds
// the DNS policy afterwards.
func (p *Panel) fileLearned(src *store.Group, name string) (*store.Group, error) {
	want := learnedGroupPrefix + src.Name
	groups, err := p.DB.Groups()
	if err != nil {
		return nil, err
	}
	var dst *store.Group
	maxPos := 0
	for _, g := range groups {
		if g.Position > maxPos {
			maxPos = g.Position
		}
		if g.Name == want {
			dst = g
		}
	}
	if dst == nil {
		dst = &store.Group{Name: want, Enabled: true, Position: maxPos + 1, Layer: src.Layer,
			NodeID: src.NodeID, ExitIDs: src.ExitIDs, ExitMode: src.ExitMode}
		if src.Layer == "L4" {
			// the learned name needs the same ports and a pool IP of its own, like the group it
			// was learned next to; validateGroup picks a free pool IP below
			dst.Ports = append([]store.Port(nil), src.Ports...)
			dst.PoolAuto = true
			dst.ExitIDs, dst.ExitMode = nil, ""
		} else if p.knownSanction(name) {
			if n := p.localRelay(); n != nil {
				// the service refuses the exits too: dial it from this server's own outbound
				dst.NodeID = n.ID
				dst.ExitIDs, dst.ExitMode = []int64{}, "rr"
			}
		}
	} else if !dst.Enabled {
		// the admin turned this group off: do not turn it back on
		return nil, errLearnedOff
	}
	for _, d := range dst.Domains {
		if d == name {
			if p.learner != nil {
				p.learner.Accept(name)
			}
			return dst, nil
		}
	}
	dst.Domains = append(dst.Domains, name)
	if err := p.validateGroup(dst); err != nil {
		return nil, err
	}
	if err := p.DB.SaveGroup(dst); err != nil {
		return nil, err
	}
	if p.learner != nil {
		p.learner.Accept(name)
	}
	return dst, nil
}

// learnRecheck probes the learned names again, a few per tick, and takes a name back out once it
// has opened learnUnfileAfter times in a row. The probe is direct, not through the relay, so it
// shows whether the block still stands.
func (p *Panel) learnRecheck() {
	if p.learner == nil {
		return
	}
	names := p.learnedNames()
	listed := make(map[string]bool, len(names))
	for _, n := range names {
		listed[n.Name] = true
	}
	p.probeMu.Lock()
	if p.recheck == nil {
		p.recheck = map[string]recheckState{}
	}
	for n := range p.recheck {
		if !listed[n] {
			delete(p.recheck, n)
			p.bookDirty = true
		}
	}
	p.probeMu.Unlock()

	checked := 0
	// one digest message per tick: the names taken back out in this pass
	var removed []string
	defer func() {
		if len(removed) > 0 {
			p.learnDigest(removed, false)
		}
	}()
	for _, ln := range names {
		name := ln.Name
		if checked >= learnRecheckPerTick {
			return
		}
		p.probeMu.Lock()
		st := p.recheck[name]
		p.probeMu.Unlock()
		if time.Since(st.at) < learnRecheckEvery {
			continue
		}
		checked++
		res := probeDirect(name)
		if ln.Layer == "L4" {
			res = probeL4(name, ln.Ports)
		}
		p.setSeen(name, res)
		p.probeMu.Lock()
		st = p.recheck[name]
		if res == probeOpen || res == probeNoName || res == probeBot {
			// the block is gone: the page answered, the name no longer exists, or the page now
			// only refuses a bot. A TLS mismatch, a reset and a timeout are still blocks from
			// here, so they keep the name filed
			st.opens++
		} else {
			st.opens = 0
		}
		st.at = time.Now()
		p.recheck[name] = st
		p.bookDirty = true
		p.probeMu.Unlock()
		if st.opens >= learnUnfileAfter {
			if p.unfileLearned(name) {
				removed = append(removed, name)
			}
		}
	}
}

// learnedInfo is one name in a learned group, with what the probe needs to check it again.
type learnedInfo struct {
	Name  string
	Layer string
	Ports []store.Port
}

// learnedNames lists the domains in the learned groups: the names the panel filed itself.
func (p *Panel) learnedNames() []learnedInfo {
	groups, err := p.DB.Groups()
	if err != nil {
		return nil
	}
	var out []learnedInfo
	for _, g := range groups {
		if !strings.HasPrefix(g.Name, learnedGroupPrefix) {
			continue
		}
		for _, d := range g.Domains {
			out = append(out, learnedInfo{Name: d, Layer: g.Layer, Ports: g.Ports})
		}
	}
	return out
}

// unfileLearned takes a name out of its learned group: it opens from here again, so the relay
// no longer needs it. It reports whether the name was actually taken out.
func (p *Panel) unfileLearned(name string) bool {
	groups, err := p.DB.Groups()
	if err != nil {
		p.Log.Warn("learned domain not removed", "comp", "dns", "name", name, "err", err)
		return false
	}
	for _, g := range groups {
		if !strings.HasPrefix(g.Name, learnedGroupPrefix) {
			continue
		}
		for i, d := range g.Domains {
			if d != name {
				continue
			}
			g.Domains = append(g.Domains[:i], g.Domains[i+1:]...)
			if err := p.DB.SaveGroup(g); err != nil {
				p.Log.Warn("learned domain not removed", "comp", "dns", "name", name, "err", err)
				return false
			}
			p.holdName(name)
			p.Rebuild()
			p.Log.Info("domain unlearned", "comp", "dns", "name", name, "group", g.Name)
			p.DB.Audit(store.AuditEntry{Kind: "dns", Event: "Learned domain removed", Details: name + " from " + g.Name})
			return true
		}
	}
	return false
}

type probeResult int

const (
	probeOpen     probeResult = iota // the page answered
	probeNoName                      // the name does not resolve from here
	probeFilter                      // reset, timeout, refused or a handshake that died: the filter on this side
	probeGeo                         // HTTP 451, or a 403 from the site's own server: refused country
	probeBot                         // HTTP 403 with bot-check markers: a challenge or WAF refusal
	probeProtocol                    // TLS version or cipher mismatch: the filter cut the handshake
	probeSinkhole                    // the name resolved to the filter's own sinkhole IPs (10.10.34.x): direct is dead, the relay is the only way
)

// blockedFromHere reports whether a probe result means the filter on this side cut the name: an
// answer page that refuses this country (403/451), a TLS version or cipher mismatch (a browser
// shows ERR_SSL_VERSION_OR_CIPHER_MISMATCH), or a reset, timeout or refused connection. The
// same site answers normally from abroad, so the relay is the fix for all of them.
func blockedFromHere(res probeResult) bool {
	return res == probeGeo || res == probeProtocol || res == probeFilter || res == probeSinkhole
}

// isProtocolError reports a TLS version, cipher or record mismatch: the handshake is refused by
// the protocol itself. A reset or a timeout is not one of these.
func isProtocolError(err error) bool {
	var rh tls.RecordHeaderError
	if errors.As(err, &rh) {
		return true
	}
	var alert tls.AlertError
	if errors.As(err, &alert) {
		switch alert {
		case 70, 40: // protocol_version, handshake_failure
			return true
		}
	}
	return false
}

// setSeen remembers what the last probe of a name saw, so the list can say why it is there.
// The map is truncated when it grows past 10000 names, which bounds the saved book too.
func (p *Panel) setSeen(name string, res probeResult) {
	p.probeMu.Lock()
	defer p.probeMu.Unlock()
	if p.probeSeen == nil || len(p.probeSeen) > 10000 {
		p.probeSeen = map[string]probeResult{}
	}
	p.probeSeen[name] = res
	p.bookDirty = true
}

// lastProbe is what the last probe of a name saw, and whether the name was probed at all.
func (p *Panel) lastProbe(name string) (probeResult, bool) {
	p.probeMu.Lock()
	defer p.probeMu.Unlock()
	res, ok := p.probeSeen[name]
	return res, ok
}

// probeLabel is the last probe of a name in words for the list; empty when it was not probed.
func (p *Panel) probeLabel(name string) string {
	if res, ok := p.lastProbe(name); ok {
		return res.String()
	}
	return ""
}

// String names a probe result for the learned list. Short: the list shows it as a tag next to
// the domain, and a long sentence wraps badly on a phone.
func (r probeResult) String() string {
	switch r {
	case probeOpen:
		return "opens"
	case probeNoName:
		return "no DNS answer"
	case probeFilter:
		return "reset or timeout"
	case probeGeo:
		return "sanction · 403/451"
	case probeBot:
		return "403 · not sanction"
	case probeProtocol:
		return "TLS mismatch"
	case probeSinkhole:
		return "filter sinkhole"
	}
	return ""
}

// isProtocolText reports a protocol mismatch by the text the standard library gives it: the
// server refused every version, cipher or offer this probe makes. A browser shows this as
// ERR_SSL_VERSION_OR_CIPHER_MISMATCH.
func isProtocolText(err error) bool {
	msg := err.Error()
	for _, s := range []string{"protocol version not supported", "no cipher suite supported", "handshake failure"} {
		if strings.Contains(msg, s) {
			return true
		}
	}
	return false
}

// classify403 decides what a 403 answer means: a sanction notice — or a plain refusal with no
// bot-check markers — is a real answer from the site's own server, so it files the name; a bot
// challenge or a WAF refusal is not a country refusal, so it stays out.
func classify403(body []byte, header http.Header) probeResult {
	if sanctionNotice(body) {
		return probeGeo
	}
	if botCheck(body, header) {
		return probeBot
	}
	// a plain 403 on Iran-side is a real answer from the site's own server — a refusal worth
	// filing, not the filter's cut (which never answers with a clean 403 at all)
	return probeGeo
}

// probeDirect asks the name on 443 from this server and reads the HTTP status. A sanction page
// is HTTP 403 or 451: the server answered, so the name resolves and the TLS handshake works,
// and the relay is what the page would need. A plain 403 with neither a sanction notice nor a
// bot-check marker is a plain refusal from the site's own server — a real answer, not the
// filter's cut — so it is filed too. The filter itself looks different: it resets, blackholes
// or refuses the connection, or cuts the handshake with a version or cipher mismatch (a browser
// shows ERR_SSL_VERSION_OR_CIPHER_MISMATCH). Those are blocks from this side too, so they are
// filed as well. The certificate is not checked: only the answer matters.
func probeDirect(name string) probeResult {
	ctx, cancel := context.WithTimeout(context.Background(), 12*time.Second)
	defer cancel()
	if addrs, err := net.DefaultResolver.LookupHost(ctx, name); err != nil || len(addrs) == 0 {
		return probeNoName
	} else if sinkholed(addrs) {
		// a local answer from the filter: not the site's own address. Direct can never work
		// for this name, so it is its own result (probeSinkhole), not a generic filter cut.
		return probeSinkhole
	}
	d := &net.Dialer{Timeout: 5 * time.Second}
	tr := &http.Transport{
		DialContext: d.DialContext,
		TLSClientConfig: &tls.Config{
			ServerName:         name,
			InsecureSkipVerify: true, //nolint:gosec
		},
		DisableKeepAlives: true,
	}
	defer tr.CloseIdleConnections()
	hc := &http.Client{
		Transport: tr,
		Timeout:   10 * time.Second,
		// a redirect is an answer from a working site, not the page itself
		CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse },
	}
	req, err := http.NewRequestWithContext(ctx, "GET", "https://"+net.JoinHostPort(name, "443")+"/", nil)
	if err != nil {
		return probeFilter
	}
	req.Header.Set("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)")
	resp, err := hc.Do(req)
	if err != nil {
		// a TLS version or cipher mismatch: the filter cut the handshake. A name cut this way is
		// filed like a sanction page; from abroad the same site answers normally.
		if isProtocolError(err) || isProtocolText(err) {
			return probeProtocol
		}
		// reset, timeout, refused or a TLS handshake that died: the filter on this side
		return probeFilter
	}
	defer resp.Body.Close()
	body, _ := io.ReadAll(io.LimitReader(resp.Body, 64<<10))
	switch resp.StatusCode {
	case http.StatusUnavailableForLegalReasons:
		return probeGeo // 451 says the reason is legal, so it is a sanction block
	case http.StatusForbidden:
		return classify403(body, resp.Header)
	}
	return probeOpen
}

// sinkholeIPs are answers the Iranian filter gives for a name it cuts, instead of the site's own
// address. A name that resolves to one of them is filtered here, whatever the port says. Next to
// the IPv4 10.10.34.x answer the filter also returns an AAAA in its own block that repeats the
// same numbers, for example 2001:4188:2:600:10:10:34:35 beside 10.10.34.35.
var (
	sinkholeIPs = [][4]byte{{10, 10, 34, 0}}
	sinkhole6   = netip.MustParsePrefix("2001:4188:2:600:10:10:34::/112")
)

// sinkholed reports whether every address is a filter sinkhole: IPv4 10.10.34.x or the filter's
// IPv6 sinkhole answered beside it. A real address next to a sinkhole one means the name still
// has a real target, so it is not sinkholed.
func sinkholed(addrs []string) bool {
	if len(addrs) == 0 {
		return false
	}
	for _, a := range addrs {
		ip, err := netip.ParseAddr(a)
		if err != nil {
			return false
		}
		ip = ip.Unmap()
		if ip.Is4() {
			v4 := ip.As4()
			local := false
			for _, n := range sinkholeIPs {
				if v4[0] == n[0] && v4[1] == n[1] && v4[2] == n[2] {
					local = true
					break
				}
			}
			if !local {
				return false
			}
			continue
		}
		if !sinkhole6.Contains(ip) {
			return false
		}
	}
	return true
}

// sanctionWords are what a page says when it refuses this country for legal reasons.
// The list carries the wording of the large CDNs and platforms (Cloudflare's "Sorry, you have been
// blocked / You are unable to access" page, Cloudflare error 1009, CloudFront's country block,
// OpenAI's region error) beside the plain "not available in your country" sentences.
var sanctionWords = []string{
	"sanction",
	"not available in your country",
	"not available in your region",
	"not available in your location",
	"not available in your territory",
	"unavailable in your country",
	"unavailable in your region",
	"unavailable in your location",
	"not supported in your country",
	"not supported in your region",
	"not accessible from your country",
	"not available from your location",
	"country, region, or territory not supported",
	"unsupported_country",
	"restricted location",
	"region is restricted",
	"restricted in your country",
	"geo-block",
	"geoblock",
	"due to legal restrictions",
	"export control",
	"banned your country",
	"banned in your country",
	"blocked in your country",
	"block access from your country",
	"error code: 1009",
	"you are unable to access", // Cloudflare's block page for a refused country
}

// sanctionNotice reports whether a page body carries a sanction or region notice.
func sanctionNotice(body []byte) bool {
	s := strings.ToLower(string(body))
	for _, w := range sanctionWords {
		if strings.Contains(s, w) {
			return true
		}
	}
	return false
}

// botCheckWords are what a bot check, a challenge page or a WAF refusal says: a bot wall, a
// challenge to prove you are not a bot, a security check the page asks for. A 403 carrying any of
// these is not a country refusal, so it is not filed. The Iran filter never answers with a clean
// server header or a bot-check page, so this list only has to tell the site's own refusals apart.
var botCheckWords = []string{
	"just a moment",
	"attention required",
	"checking your browser",
	"checking if the site connection is secure",
	"cf-ray",
	"ray id",
	"cf-chl",
	"cloudflare",
	"verify you are human",
	"are you human",
	"please verify",
	"security check",
	"enable javascript and cookies",
	"enable js and cookies",
	"enable cookies and javascript",
	"ddos protection",
	"request blocked",
	"blocked by",
	"captcha",
	"bot check",
}

// botCheck reports whether a 403 answer looks like a bot check rather than a real refusal. The
// markers are the same shapes a challenge or a wall uses on a data-centre address: a Cloudflare
// challenge page, a WAF interstitial, or a bot wall — never the Iran filter. A 403 with none of
// them and no sanction notice is a plain refusal from the site's own server: a real answer.
func botCheck(body []byte, header http.Header) bool {
	s := strings.ToLower(string(body))
	for _, w := range botCheckWords {
		if strings.Contains(s, w) {
			return true
		}
	}
	// a Cloudflare challenge or a WAF refusal is also named in the headers. The server line alone
	// stays out of it on purpose: a plain 403 on AWS, nginx or Varnish is a real site answer.
	if header.Get("cf-ray") != "" {
		return true
	}
	server := strings.ToLower(header.Get("server"))
	if strings.Contains(server, "cloudflare") {
		return true
	}
	return false
}

// probeL4 checks a name on the ports of a Layer 4 group: a game or an app that does not use
// HTTPS. UDP cannot show a filter without the app's own protocol, so TCP does the work: a port
// that accepts the connection, or refuses it (the host answers, the port is closed), proves the
// name is reachable; a reset or a timeout on every port is the filter.
func probeL4(name string, ports []store.Port) probeResult {
	ctx, cancel := context.WithTimeout(context.Background(), 12*time.Second)
	defer cancel()
	addrs, err := net.DefaultResolver.LookupHost(ctx, name)
	if err != nil || len(addrs) == 0 {
		return probeNoName
	}
	if sinkholed(addrs) {
		// the name is the filter's sinkhole, not the site: no port answers, whatever list the
		// group asks for. Same verdict as the HTTPS probe, so the name is filed for the relay.
		return probeSinkhole
	}
	addr := addrs[0]
	for _, a := range addrs {
		if ip := net.ParseIP(a); ip != nil && ip.To4() != nil {
			addr = a
			break
		}
	}
	list := tcpPorts(ports)
	if len(list) == 0 {
		// a UDP-only group: the HTTPS probe is the only thing left to try
		return probeDirect(name)
	}
	d := &net.Dialer{Timeout: 4 * time.Second}
	cut := 0
	for _, port := range list {
		conn, err := d.DialContext(ctx, "tcp", net.JoinHostPort(addr, strconv.Itoa(port)))
		if err == nil {
			conn.Close()
			return probeOpen
		}
		if errors.Is(err, syscall.ECONNREFUSED) {
			return probeOpen // the host is there; only this port is closed
		}
		cut++
	}
	if cut == len(list) {
		return probeFilter
	}
	return probeOpen
}

// tcpPorts picks up to four TCP ports of a group to probe, common ones first.
func tcpPorts(ports []store.Port) []int {
	var out []int
	have := map[int]bool{}
	add := func(p int) {
		if p < 1 || p > 65535 || have[p] || len(out) >= 4 {
			return
		}
		have[p] = true
		out = append(out, p)
	}
	for _, p := range ports {
		if p.Proto == "udp" {
			continue
		}
		for _, want := range []int{443, 80, 8080, 5222, 3478} {
			if want >= p.From && want <= p.Last() {
				add(want)
			}
		}
		add(p.From)
	}
	return out
}

// keyLearnRejected is the settings key that keeps the names the admin rejected.
const keyLearnRejected = "learn_rejected"

// rejectName drops a name from the suggestions for good and saves the list, so a restart does
// not propose it again. Only the admin rejects names for good; the probe holds them for a while.
func (p *Panel) rejectName(name string) {
	if p.learner == nil {
		return
	}
	p.learner.Reject(name)
	if err := p.DB.PutJSON(keyLearnRejected, p.learner.Rejected()); err != nil {
		p.Log.Warn("rejected names not saved", "comp", "dns", "err", err)
	}
}

// clearProbe forgets the failed probes of a name that answered. It only marks the book dirty
// when there was a count to forget, so a quiet tick does not rewrite the blob.
func (p *Panel) clearProbe(name string) {
	p.probeMu.Lock()
	defer p.probeMu.Unlock()
	if _, ok := p.probeCount[name]; ok {
		delete(p.probeCount, name)
		p.bookDirty = true
	}
}

// keyLearnBook is the settings key that keeps the learner's probe bookkeeping.
const keyLearnBook = "learn_book"

// learnBook is what the panel saves of the learner's probe bookkeeping under keyLearnBook.
// probeSeen keeps the String() name of each result: names survive a renumbering of the
// constants better than raw numbers do.
type learnBook struct {
	Recheck map[string]recheckState `json:"recheck"`
	Seen    map[string]string       `json:"seen"`
	Fails   map[string]int          `json:"fails"`
}

// probeFromText reads a probe result saved by its String() name back.
func probeFromText(s string) (probeResult, bool) {
	for r := probeOpen; r <= probeSinkhole; r++ {
		if r.String() == s {
			return r, true
		}
	}
	return 0, false
}

// loadLearnBook feeds the bookkeeping the last run saved into the in-memory maps, at startup
// next to the rejected names. Recheck entries older than learnHold are dropped: their next
// probe is due anyway.
func (p *Panel) loadLearnBook() {
	var book learnBook
	if err := p.DB.GetJSON(keyLearnBook, &book); err != nil {
		p.Log.Warn("learn book not loaded", "comp", "dns", "err", err)
		return
	}
	p.probeMu.Lock()
	defer p.probeMu.Unlock()
	for name, st := range book.Recheck {
		if time.Since(st.at) >= learnHold {
			continue
		}
		if p.recheck == nil {
			p.recheck = map[string]recheckState{}
		}
		p.recheck[name] = st
	}
	if p.probeSeen == nil {
		p.probeSeen = map[string]probeResult{}
	}
	for name, s := range book.Seen {
		if r, ok := probeFromText(s); ok {
			p.probeSeen[name] = r
		}
	}
	if p.probeCount == nil {
		p.probeCount = map[string]int{}
	}
	for name, n := range book.Fails {
		p.probeCount[name] = n
	}
}

// saveLearnBook writes the bookkeeping to the store once, after a tick that changed something.
// probeMu is held only to snapshot the maps: the DB write runs outside the lock.
func (p *Panel) saveLearnBook() {
	p.probeMu.Lock()
	if !p.bookDirty {
		p.probeMu.Unlock()
		return
	}
	p.bookDirty = false
	book := learnBook{
		Recheck: make(map[string]recheckState, len(p.recheck)),
		Seen:    make(map[string]string, len(p.probeSeen)),
		Fails:   make(map[string]int, len(p.probeCount)),
	}
	for name, st := range p.recheck {
		book.Recheck[name] = st
	}
	for name, r := range p.probeSeen {
		book.Seen[name] = r.String()
	}
	for name, n := range p.probeCount {
		book.Fails[name] = n
	}
	p.probeMu.Unlock()
	if err := p.DB.PutJSON(keyLearnBook, book); err != nil {
		p.Log.Warn("learn book not saved", "comp", "dns", "err", err)
		p.probeMu.Lock()
		p.bookDirty = true
		p.probeMu.Unlock()
	}
}
