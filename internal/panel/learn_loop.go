package panel

import (
	"context"
	"crypto/tls"
	"errors"
	"net"
	"strings"
	"syscall"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

// learnedGroupPrefix names the groups that hold domains the learner filed, one per source group,
// so each learned name uses the same entry node and exits as the group it was seen next to.
const learnedGroupPrefix = "یادگیری خودکار: "

// learnLoop checks the suggestions of the learner every 30 seconds.
func (p *Panel) learnLoop(ctx context.Context) {
	t := time.NewTicker(30 * time.Second)
	defer t.Stop()
	for {
		select {
		case <-ctx.Done():
			return
		case <-t.C:
			p.learnStep()
		}
	}
}

// probeNeeded is how many probes of one name must fail with a network error before the name
// counts as blocked. One error is often a passing glitch, and filing a working name into the
// relay group would send its traffic through the exits for no reason.
const probeNeeded = 3

// learnStep probes a few suggestions. A name that opens from here stays out of the groups: it
// needs no relay. A name that keeps failing from here goes into the learned group of its source.
func (p *Panel) learnStep() {
	if p.learner == nil {
		return
	}
	const perTick = 10
	for i, s := range p.learner.Suggestions() {
		if i >= perTick {
			return
		}
		src, err := p.DB.Group(s.GroupID)
		if s.GroupID == 0 {
			// repeated with no group before it (the blocked-site case): borrow the relay of an
			// existing L7 group, so the learned name goes out the same exits
			src, err = p.fallbackGroup()
			if err != nil {
				// nothing to attach to: the admin accepts it by hand once a group exists
				continue
			}
		} else if err != nil || src.Layer != "L7" {
			// a Layer 4 source needs ports and a pool, so the admin accepts those by hand
			continue
		}
		switch probeDirect(s.Name) {
		case probeNoName:
			// does not resolve from here: nothing to relay, drop it for good
			p.rejectName(s.Name)
			continue
		case probeOpen:
			p.clearProbe(s.Name)
			p.rejectName(s.Name)
			continue
		case probeOther:
			// a certificate or protocol error: the name answers, so it needs no relay
			p.clearProbe(s.Name)
			p.rejectName(s.Name)
			continue
		}
		// probeNetwork: a reset or timeout, the case a relay can fix
		if n := p.probeFails(s.Name); n < probeNeeded {
			continue
		}
		if err := p.fileLearned(src, s.Name); err != nil {
			p.rejectName(s.Name)
			p.Log.Warn("learned domain not filed", "comp", "dns", "name", s.Name, "err", err)
		}
	}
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
	return nil
}

type probeResult int

const (
	probeOpen    probeResult = iota // a TLS handshake completed
	probeNoName                     // the name does not resolve from here
	probeNetwork                    // reset, timeout or refused: the case a relay can fix
	probeOther                      // the server answered but the handshake failed (cert, protocol)
)

// probeDirect tries a TLS handshake to the name on 443 from this server. The handshake matters,
// not the certificate: SNI filtering resets the connection after the hello, which a plain TCP
// connect does not show.
func probeDirect(name string) probeResult {
	ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
	defer cancel()
	if addrs, err := net.DefaultResolver.LookupHost(ctx, name); err != nil || len(addrs) == 0 {
		return probeNoName
	}
	d := &net.Dialer{Timeout: 5 * time.Second}
	conn, err := tls.DialWithDialer(d, "tcp", net.JoinHostPort(name, "443"), &tls.Config{
		ServerName: name,
		// only the handshake matters here, not the certificate
		InsecureSkipVerify: true, //nolint:gosec
	})
	if err == nil {
		conn.Close()
		return probeOpen
	}
	var ne net.Error
	if errors.As(err, &ne) || errors.Is(err, syscall.ECONNRESET) || errors.Is(err, syscall.ECONNREFUSED) {
		return probeNetwork
	}
	return probeOther
}

// keyLearnRejected is the settings key that keeps the names the admin or the probe rejected.
const keyLearnRejected = "learn_rejected"

// rejectName drops a name from the suggestions for good and saves the list, so a restart does
// not propose it again.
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
