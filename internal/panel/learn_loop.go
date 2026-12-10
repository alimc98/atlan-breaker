package panel

import (
	"context"
	"crypto/tls"
	"errors"
	"io"
	"net"
	"net/http"
	"strings"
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

// recheckState is what the panel remembers about a learned name between two probes. It is kept in
// memory: a restart starts the count again.
type recheckState struct {
	at    time.Time // when the name was last probed
	opens int       // probes in a row that opened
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
		}
	}
}

// probeNeeded is how many probes of one name must answer 403 or 451 before the name counts as a
// sanction. One answer is often a passing glitch, and filing a working name into the relay group
// would send its traffic through the exits for no reason.
const probeNeeded = 3

// learnStep probes a few suggestions. Only a name that answers 403 or 451 goes into the learned
// group of its source: a server that refuses this country is what the relay is for. A name that
// opens, one that does not resolve and one the state filter resets are held and looked at again
// later; relaying those is not this service's job.
func (p *Panel) learnStep() {
	if p.learner == nil {
		return
	}
	const perTick = 10
	probed := 0
	var fallback *store.Group
	var fallbackErr error
	fallbackDone := false
	for _, s := range p.learner.Suggestions() {
		if probed >= perTick {
			return
		}
		src, err := p.DB.Group(s.GroupID)
		if s.GroupID == 0 {
			// repeated with no group before it (the blocked-site case): borrow the relay of an
			// existing L7 group, so the learned name goes out the same exits
			if !fallbackDone {
				fallback, fallbackErr = p.fallbackGroup()
				fallbackDone = true
			}
			if fallbackErr != nil {
				// nothing to attach to yet: the name waits until a group exists
				continue
			}
			src, err = fallback, nil
		} else if err != nil || src.Layer != "L7" {
			// a Layer 4 source needs ports and a pool, so the admin accepts those by hand
			continue
		}
		if last, ok := p.lastProbe(s.Name); ok && last == probeGeo && config.LoadDNS(p.DB).AutoOff {
			continue // a sanction the admin files by hand: no need to ask again
		}
		probed++
		res := probeDirect(s.Name)
		p.setSeen(s.Name, res)
		switch res {
		case probeGeo:
			// the server answered 403 or 451: a sanction, the case the relay fixes
			if n := p.probeFails(s.Name); n < probeNeeded {
				continue
			}
			if config.LoadDNS(p.DB).AutoOff {
				// the admin files these by hand: the name stays listed
				continue
			}
			if err := p.fileLearned(src, s.Name); err != nil {
				p.holdName(s.Name)
				p.Log.Warn("learned domain not filed", "comp", "dns", "name", s.Name, "err", err)
			}
			continue
		}
		// open, a name that does not resolve, a TLS protocol mismatch (ERR_SSL_VERSION_OR_CIPHER_
		// MISMATCH), or the state filter: none is a sanction, so nothing is filed. Look again
		// later, and forget any failed probes of the name.
		p.clearProbe(s.Name)
		p.holdName(s.Name)
	}
}

// holdName keeps a name out of the suggestions for learnHold, in memory only.
func (p *Panel) holdName(name string) {
	if p.learner == nil {
		return
	}
	p.learner.Hold(name, time.Now(), learnHold)
}

// probeFails counts the failed probes of a name since the last success, and forgets the count
// when the name opens. It is kept in memory: a restart starts the count again.
func (p *Panel) probeFails(name string) int {
	p.probeMu.Lock()
	defer p.probeMu.Unlock()
	if p.probeCount == nil {
		p.probeCount = map[string]int{}
	}
	p.probeCount[name]++
	return p.probeCount[name]
}

var errLearnedOff = errors.New("the learned group of this group is turned off")

// errNoFallback means no enabled L7 group can carry a repeated name.
var errNoFallback = errors.New("no enabled Layer 7 group to carry this name")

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

// fileLearned adds name to the learned group of src and rebuilds the policy.
func (p *Panel) fileLearned(src *store.Group, name string) error {
	want := learnedGroupPrefix + src.Name
	groups, err := p.DB.Groups()
	if err != nil {
		return err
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
	} else if !dst.Enabled {
		// the admin turned this group off: do not turn it back on
		return errLearnedOff
	}
	for _, d := range dst.Domains {
		if d == name {
			p.learner.Accept(name)
			return nil
		}
	}
	dst.Domains = append(dst.Domains, name)
	if err := p.validateGroup(dst); err != nil {
		return err
	}
	if err := p.DB.SaveGroup(dst); err != nil {
		return err
	}
	p.learner.Accept(name)
	p.Rebuild()
	p.Log.Info("domain learned", "comp", "dns", "name", name, "group", want)
	p.DB.Audit(store.AuditEntry{Kind: "dns", Event: "Domain learned", Details: name + " into " + want})
	return nil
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
		listed[n] = true
	}
	p.probeMu.Lock()
	if p.recheck == nil {
		p.recheck = map[string]recheckState{}
	}
	for n := range p.recheck {
		if !listed[n] {
			delete(p.recheck, n)
		}
	}
	p.probeMu.Unlock()

	checked := 0
	for _, name := range names {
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
		p.setSeen(name, res)
		p.probeMu.Lock()
		st = p.recheck[name]
		if res == probeOpen || res == probeNoName || res == probeFilter {
			// the sanction is gone: the page answered, the name no longer exists, or the state
			// filter took over, which is no job for this service either. A protocol mismatch is
			// neither: the server answered in a protocol this probe does not speak, so it does
			// not count toward unfiling
			st.opens++
		} else {
			st.opens = 0
		}
		st.at = time.Now()
		p.recheck[name] = st
		p.probeMu.Unlock()
		if st.opens >= learnUnfileAfter {
			p.unfileLearned(name)
		}
	}
}

// learnedNames lists the domains in the learned groups: the names the panel filed itself.
func (p *Panel) learnedNames() []string {
	groups, err := p.DB.Groups()
	if err != nil {
		return nil
	}
	var out []string
	for _, g := range groups {
		if strings.HasPrefix(g.Name, learnedGroupPrefix) {
			out = append(out, g.Domains...)
		}
	}
	return out
}

// unfileLearned takes a name out of its learned group: it opens from here again, so the relay
// no longer needs it.
func (p *Panel) unfileLearned(name string) {
	groups, err := p.DB.Groups()
	if err != nil {
		p.Log.Warn("learned domain not removed", "comp", "dns", "name", name, "err", err)
		return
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
				return
			}
			p.holdName(name)
			p.Rebuild()
			p.Log.Info("domain unlearned", "comp", "dns", "name", name, "group", g.Name)
			p.DB.Audit(store.AuditEntry{Kind: "dns", Event: "Learned domain removed", Details: name + " from " + g.Name})
			return
		}
	}
}

type probeResult int

const (
	probeOpen     probeResult = iota // the server answered with something other than 403 or 451
	probeNoName                      // the name does not resolve from here
	probeFilter                      // reset, timeout, refused or a handshake that died: the state filter
	probeGeo                         // HTTP 403 or 451: the server answered and refused this country
	probeProtocol                    // TLS version or cipher mismatch: another protocol, not a sanction
)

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
// Kept in memory: a restart forgets it until the name is probed again.
func (p *Panel) setSeen(name string, res probeResult) {
	p.probeMu.Lock()
	defer p.probeMu.Unlock()
	if p.probeSeen == nil || len(p.probeSeen) > 10000 {
		p.probeSeen = map[string]probeResult{}
	}
	p.probeSeen[name] = res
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

// String names a probe result for the learned list.
func (r probeResult) String() string {
	switch r {
	case probeOpen:
		return "open from here"
	case probeNoName:
		return "does not resolve"
	case probeFilter:
		return "reset or timeout"
	case probeGeo:
		return "sanction (403/451)"
	case probeProtocol:
		return "TLS protocol mismatch"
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

// probeDirect asks the name on 443 from this server and reads the HTTP status. A sanction page
// is HTTP 403 (or 451 for legal reasons): the server answered, so the name resolves and the TLS
// handshake works, and the relay is what the page would need. The state filter looks different:
// it resets or blackholes the connection before any answer, so the handshake or the first bytes
// never arrive, and relaying such a name is a job for a censorship bypass, not this service.
// The certificate is not checked: only the answer matters.
func probeDirect(name string) probeResult {
	ctx, cancel := context.WithTimeout(context.Background(), 12*time.Second)
	defer cancel()
	if addrs, err := net.DefaultResolver.LookupHost(ctx, name); err != nil || len(addrs) == 0 {
		return probeNoName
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
		// a TLS version or cipher mismatch: the server does not speak the protocol this probe
		// offers. That is a protocol problem, not a sanction, so it is never filed.
		if isProtocolError(err) || isProtocolText(err) {
			return probeProtocol
		}
		// reset, timeout, refused or a TLS handshake that died: the filter, never a reason to file
		return probeFilter
	}
	defer resp.Body.Close()
	_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, 64<<10))
	if resp.StatusCode == http.StatusForbidden || resp.StatusCode == http.StatusUnavailableForLegalReasons {
		return probeGeo
	}
	return probeOpen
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

// clearProbe forgets the failed probes of a name that answered.
func (p *Panel) clearProbe(name string) {
	p.probeMu.Lock()
	defer p.probeMu.Unlock()
	delete(p.probeCount, name)
}
