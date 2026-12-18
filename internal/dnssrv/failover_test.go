package dnssrv

import (
	"context"
	"net/netip"
	"testing"

	"github.com/miekg/dns"

	"github.com/Sir-MmD/dns-ui/internal/logs"
)

// failoverTargets builds the primary and two failover targets of the L7 group.
// The primary is 203.0.113.10 (node 1), the alternates 203.0.113.31 (node 3)
// and 203.0.113.41 (node 4); up says which of them answer.
func failoverTargets(t *testing.T, primaryUp, firstUp, secondUp bool) *Policy {
	t.Helper()
	p := testPolicy(t, false)
	p.Groups[1].Mode = "failover"
	p.Targets[1].Up = primaryUp
	p.Targets[3] = &Target{NodeID: 3, Addr4: netip.MustParseAddr("203.0.113.31"), Up: firstUp}
	p.Targets[4] = &Target{NodeID: 4, Addr4: netip.MustParseAddr("203.0.113.41"), Up: secondUp}
	g := p.Groups[1]
	g.Alternates = []*Target{p.Targets[3], p.Targets[4]}
	return p
}

func TestPickTarget(t *testing.T) {
	primary := &Target{NodeID: 1, Addr4: netip.MustParseAddr("203.0.113.10")}
	first := &Target{NodeID: 3, Addr4: netip.MustParseAddr("203.0.113.31")}
	second := &Target{NodeID: 4, Addr4: netip.MustParseAddr("203.0.113.41")}

	// primary up wins over any mode
	primary.Up = true
	g := &GroupRule{Mode: "failover", Alternates: []*Target{first, second}}
	if got := g.pickTarget(primary); got != primary {
		t.Fatalf("pickTarget with a live primary picked %+v, want the primary", got)
	}

	// primary down: the first live alternate wins, in configured order
	primary.Up = false
	second.Up = true
	if got := g.pickTarget(primary); got != second {
		t.Fatalf("pickTarget picked %+v, want the second alternate (the first is down)", got)
	}

	// nothing up: the primary is still answered (fail-open, never SERVFAIL)
	second.Up = false
	if got := g.pickTarget(primary); got != primary {
		t.Fatalf("pickTarget with nothing up picked %+v, want the primary", got)
	}

	// failover off: the primary is answered even when it is down and an alternate is live
	second.Up = true
	g = &GroupRule{Mode: "rr", Alternates: []*Target{first, second}}
	if got := g.pickTarget(primary); got != primary {
		t.Fatalf("pickTarget in rr mode picked %+v, want the primary", got)
	}
	g = &GroupRule{Alternates: []*Target{first, second}}
	if got := g.pickTarget(primary); got != primary {
		t.Fatalf("pickTarget with no mode picked %+v, want the primary", got)
	}

	// no alternates: the primary, failover or not
	g = &GroupRule{Mode: "failover"}
	if got := g.pickTarget(primary); got != primary {
		t.Fatalf("pickTarget without alternates picked %+v, want the primary", got)
	}

	// a nil alternate (a dead exit target row) is skipped
	second.Up = true
	g = &GroupRule{Mode: "failover", Alternates: []*Target{nil, second}}
	if got := g.pickTarget(primary); got != second {
		t.Fatalf("pickTarget picked %+v, want the second alternate past the nil one", got)
	}

	// no primary: the group has no target row at all
	if got := g.pickTarget(nil); got != nil {
		t.Fatalf("pickTarget without a primary picked %+v, want nil", got)
	}
}

func TestAnswerFailover(t *testing.T) {
	s := New(nil, nil, nil, nil, nil)
	p := failoverTargets(t, false, false, true)
	s.SetPolicy(p)
	ip, ttl := queryA(t, s, "a.l7.example.com.", netip.MustParseAddr("198.51.100.7"))
	if ip != netip.MustParseAddr("203.0.113.41") {
		t.Fatalf("answer %s, want the live alternate 203.0.113.41", ip)
	}
	if ttl != 60 {
		t.Fatalf("ttl %d, want the policy TTL 60", ttl)
	}

	// the log records the node whose address was served, not the entry node
	q := new(dns.Msg)
	q.SetQuestion("a.l7.example.com.", dns.TypeA)
	e := &logs.Query{}
	if _, handled := s.group(context.Background(), q, p, p.Groups[1], netip.MustParseAddr("198.51.100.7"), e); !handled {
		t.Fatal("the group did not handle the query")
	}
	if e.NodeID != 4 {
		t.Fatalf("logged node %d, want the alternate's node 4", e.NodeID)
	}
	if e.Answer != "203.0.113.41" {
		t.Fatalf("logged answer %q, want 203.0.113.41", e.Answer)
	}
}

func TestAnswerFailoverRecovers(t *testing.T) {
	s := New(nil, nil, nil, nil, nil)
	p := failoverTargets(t, false, false, true)
	s.SetPolicy(p)
	ip, _ := queryA(t, s, "a.l7.example.com.", netip.MustParseAddr("198.51.100.7"))
	if ip != netip.MustParseAddr("203.0.113.41") {
		t.Fatalf("answer %s, want the alternate while the primary is down", ip)
	}
	p.Targets[1].Up = true
	ip, _ = queryA(t, s, "a.l7.example.com.", netip.MustParseAddr("198.51.100.7"))
	if ip != netip.MustParseAddr("203.0.113.10") {
		t.Fatalf("answer %s, want the primary back after recovery", ip)
	}
}

func TestAnswerFailoverMissingAlternate(t *testing.T) {
	// node 5 is an exit with no target row: the panel drops it when building
	// Alternates, and pickTarget skips a nil row defensively either way
	s := New(nil, nil, nil, nil, nil)
	p := failoverTargets(t, false, false, true)
	p.Targets[3] = nil
	p.Groups[1].Alternates[0] = nil
	s.SetPolicy(p)
	ip, _ := queryA(t, s, "a.l7.example.com.", netip.MustParseAddr("198.51.100.7"))
	if ip != netip.MustParseAddr("203.0.113.41") {
		t.Fatalf("answer %s, want the next live alternate 203.0.113.41", ip)
	}
}

func TestAnswerFailoverL4Unaffected(t *testing.T) {
	// the pool answer of an L4 group does not care that the entry node is dead
	s := New(nil, nil, nil, nil, nil)
	p := failoverTargets(t, false, false, true)
	p.Targets[2].Up = false
	s.SetPolicy(p)
	ip, ttl := queryA(t, s, "a.l4.example.com.", netip.MustParseAddr("198.51.100.7"))
	if ip != netip.MustParseAddr("198.51.100.1") {
		t.Fatalf("answer %s, want the pool 198.51.100.1", ip)
	}
	if ttl != 30 {
		t.Fatalf("ttl %d, want 30 for a pool answer", ttl)
	}
}
