package dnssrv

import (
	"context"
	"net/netip"
	"testing"

	"github.com/miekg/dns"
)

func TestWhitelistedQueriesAreCounted(t *testing.T) {
	s := New(nil, nil, nil, nil, nil)
	p := NewPolicy()
	p.Whitelist = true
	p.AddClient(&ClientRule{ID: 7, Name: "a", All: true}, []string{"198.51.100.7"})
	s.SetPolicy(p)

	q := new(dns.Msg)
	q.SetQuestion("example.com.", dns.TypeA)
	for i := 0; i < 3; i++ {
		s.Answer(context.Background(), q, netip.MustParseAddr("198.51.100.7"), "udp")
	}
	s.Answer(context.Background(), q, netip.MustParseAddr("203.0.113.9"), "udp")

	got := s.TakeRequests()
	if got[7] != 3 || len(got) != 1 {
		t.Fatalf("counted %v, want only client 7 with 3", got)
	}
	if again := s.TakeRequests(); len(again) != 0 {
		t.Fatalf("second take returned %v, want empty", again)
	}
}
