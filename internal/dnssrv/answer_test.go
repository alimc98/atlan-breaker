package dnssrv

import (
	"context"
	"io"
	"log/slog"
	"net"
	"net/netip"
	"testing"
	"time"

	"github.com/miekg/dns"

	"github.com/Sir-MmD/dns-ui/internal/logs"
	"github.com/Sir-MmD/dns-ui/internal/match"
	"github.com/Sir-MmD/dns-ui/internal/resolver"
)

// fakeMapper records MapL4 calls for the answer tests.
type fakeMapper struct {
	nodeID, groupID int64
	pool, client    netip.Addr
	name            string
	calls           int
	err             error
}

func (m *fakeMapper) MapL4(ctx context.Context, nodeID, groupID int64, pool, client netip.Addr, name string) error {
	m.calls++
	m.nodeID, m.groupID, m.pool, m.client, m.name = nodeID, groupID, pool, client, name
	return m.err
}

// clientSpec pairs a whitelist client with its addresses (AddClient takes them apart).
type clientSpec struct {
	c   *ClientRule
	ips []string
}

// testPolicy builds a policy with an L7 group (1) and an L4 group (2) under *.l7.example.com
// and *.l4.example.com, plus an optional whitelist.
func testPolicy(t *testing.T, wl bool, cs ...clientSpec) *Policy {
	t.Helper()
	p := NewPolicy()
	p.Whitelist = wl
	p.Matcher = match.Build([]match.Group{
		{ID: 1, Domains: []string{"*.l7.example.com"}},
		{ID: 2, Domains: []string{"*.l4.example.com"}},
	}, nil)
	p.Groups[1] = &GroupRule{ID: 1, Name: "relay", Layer: logs.L7, NodeID: 1}
	p.Groups[2] = &GroupRule{ID: 2, Name: "games", Layer: logs.L4, NodeID: 2, Pool: netip.MustParseAddr("198.51.100.1")}
	p.Targets[1] = &Target{NodeID: 1, Addr4: netip.MustParseAddr("203.0.113.10"), Addr6: netip.MustParseAddr("2001:db8::10")}
	// the L4 group also needs a target row (unused for the pool answer)
	p.Targets[2] = &Target{NodeID: 2}
	for _, c := range cs {
		p.AddClient(c.c, c.ips)
	}
	return p
}

// query sends one query through Answer and returns the reply.
func query(t *testing.T, s *Server, name string, qtype uint16, client netip.Addr) *dns.Msg {
	t.Helper()
	q := new(dns.Msg)
	q.SetQuestion(name, qtype)
	return s.Answer(context.Background(), q, client, "udp")
}

// aOf returns the answer A record of a reply.
func aOf(t *testing.T, m *dns.Msg) (netip.Addr, uint32) {
	t.Helper()
	if len(m.Answer) != 1 {
		t.Fatalf("answers = %d, want 1 (%v)", len(m.Answer), m)
	}
	a, ok := m.Answer[0].(*dns.A)
	if !ok {
		t.Fatalf("answer is %T, want *dns.A", m.Answer[0])
	}
	ip, ok := netip.AddrFromSlice(a.A)
	if !ok {
		t.Fatalf("bad A record %v", a.A)
	}
	return ip.Unmap(), a.Hdr.Ttl
}

// queryA is query narrowed to A records.
func queryA(t *testing.T, s *Server, name string, client netip.Addr) (netip.Addr, uint32) {
	t.Helper()
	return aOf(t, query(t, s, name, dns.TypeA, client))
}

// deadServer returns a server whose upstream is a closed loopback port: upstream lookups
// fail at once and stay offline.
func deadServer(t *testing.T) *Server {
	t.Helper()
	s := New(nil, nil, nil, nil, nil)
	r, err := resolver.New([]string{"127.0.0.1:1"}, 0)
	if err != nil {
		t.Fatal(err)
	}
	s.SetResolver(r)
	return s
}

func TestAnswerL7Target(t *testing.T) {
	s := New(nil, nil, nil, nil, nil)
	s.SetPolicy(testPolicy(t, false))
	ip, ttl := queryA(t, s, "a.l7.example.com.", netip.MustParseAddr("198.51.100.7"))
	if ip != netip.MustParseAddr("203.0.113.10") {
		t.Fatalf("answer %s, want the target 203.0.113.10", ip)
	}
	if ttl != 60 {
		t.Fatalf("ttl %d, want the policy TTL 60", ttl)
	}
}

func TestAnswerL7AAAA(t *testing.T) {
	s := New(nil, nil, nil, nil, nil)
	s.SetPolicy(testPolicy(t, false))
	m := query(t, s, "a.l7.example.com.", dns.TypeAAAA, netip.MustParseAddr("198.51.100.7"))
	if len(m.Answer) != 1 {
		t.Fatalf("answers = %d, want 1", len(m.Answer))
	}
	aaaa, ok := m.Answer[0].(*dns.AAAA)
	if !ok {
		t.Fatalf("answer is %T, want *dns.AAAA", m.Answer[0])
	}
	if ip, _ := netip.AddrFromSlice(aaaa.AAAA); ip.Unmap() != netip.MustParseAddr("2001:db8::10") {
		t.Fatalf("answer %v, want 2001:db8::10", ip)
	}

	// a target without an AAAA gets an empty answer so the client falls back to A
	p := testPolicy(t, false)
	p.Targets[1].Addr6 = netip.Addr{}
	s.SetPolicy(p)
	m = query(t, s, "a.l7.example.com.", dns.TypeAAAA, netip.MustParseAddr("198.51.100.7"))
	if len(m.Answer) != 0 || m.Rcode != dns.RcodeSuccess {
		t.Fatalf("got %d answers rcode %d, want an empty success", len(m.Answer), m.Rcode)
	}
}

func TestAnswerMissingTargetGoesUpstream(t *testing.T) {
	s := deadServer(t)
	p := testPolicy(t, false)
	p.Targets[1] = nil // the group's node is not connected
	s.SetPolicy(p)
	// no upstreams configured: the upstream path answers SERVFAIL
	m := query(t, s, "a.l7.example.com.", dns.TypeA, netip.MustParseAddr("198.51.100.7"))
	if m.Rcode != dns.RcodeServerFailure {
		t.Fatalf("rcode %d, want SERVFAIL from the upstream path", m.Rcode)
	}
}

func TestAnswerL4PoolAndMapping(t *testing.T) {
	mapper := &fakeMapper{}
	s := New(nil, nil, nil, mapper, nil)
	s.SetPolicy(testPolicy(t, false))
	client := netip.MustParseAddr("198.51.100.7")
	ip, ttl := queryA(t, s, "a.l4.example.com.", client)
	if ip != netip.MustParseAddr("198.51.100.1") {
		t.Fatalf("answer %s, want the pool 198.51.100.1", ip)
	}
	if ttl != 30 {
		t.Fatalf("ttl %d, want 30 for a pool answer", ttl)
	}
	if mapper.calls != 1 {
		t.Fatalf("MapL4 called %d times, want 1", mapper.calls)
	}
	if mapper.groupID != 2 || mapper.nodeID != 2 || mapper.name != "a.l4.example.com" {
		t.Fatalf("mapping %+v, want group 2 node 2 name a.l4.example.com", mapper)
	}
	if mapper.pool != netip.MustParseAddr("198.51.100.1") || mapper.client != client {
		t.Fatalf("mapping %+v, want pool 198.51.100.1 client %s", mapper, client)
	}

	// the same name again is served from the cache: no second mapping
	queryA(t, s, "a.l4.example.com.", client)
	if mapper.calls != 1 {
		t.Fatalf("MapL4 called %d times after a repeat, want 1", mapper.calls)
	}
}

func TestAnswerL4MappingFails(t *testing.T) {
	mapper := &fakeMapper{err: context.DeadlineExceeded}
	s := New(slog.New(slog.NewTextHandler(io.Discard, nil)), nil, nil, mapper, nil)
	s.SetPolicy(testPolicy(t, false))
	q := new(dns.Msg)
	q.SetQuestion("a.l4.example.com.", dns.TypeA)
	m := s.Answer(context.Background(), q, netip.MustParseAddr("198.51.100.7"), "udp")
	if m.Rcode != dns.RcodeServerFailure {
		t.Fatalf("rcode %d, want SERVFAIL when the mapping fails", m.Rcode)
	}
}

func TestAnswerL4IPv6ClientNotMapped(t *testing.T) {
	mapper := &fakeMapper{}
	s := deadServer(t)
	s.mapper = mapper
	s.SetPolicy(testPolicy(t, false))
	m := query(t, s, "a.l4.example.com.", dns.TypeAAAA, netip.MustParseAddr("2001:db8::7"))
	if len(m.Answer) != 0 || m.Rcode != dns.RcodeSuccess {
		t.Fatalf("got %d answers rcode %d, want an empty success", len(m.Answer), m.Rcode)
	}
	// a v6 client asking for A gets the pool, but no mapping is installed for it
	ip, _ := queryA(t, s, "a.l4.example.com.", netip.MustParseAddr("2001:db8::7"))
	if ip != netip.MustParseAddr("198.51.100.1") {
		t.Fatalf("answer %s, want the pool", ip)
	}
	if mapper.calls != 0 {
		t.Fatalf("MapL4 called %d times for a v6 client, want 0", mapper.calls)
	}
}

func TestAnswerUnknownNameGoesUpstream(t *testing.T) {
	s := deadServer(t)
	s.SetPolicy(testPolicy(t, false))
	m := query(t, s, "other.example.org.", dns.TypeA, netip.MustParseAddr("198.51.100.7"))
	if m.Rcode != dns.RcodeServerFailure {
		t.Fatalf("rcode %d, want SERVFAIL from the upstream path", m.Rcode)
	}
}

func TestAnswerUpstreamReplies(t *testing.T) {
	// a UDP upstream on loopback: the upstream path relays its answer
	pc, err := net.ListenPacket("udp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer pc.Close()
	go func() {
		buf := make([]byte, 4096)
		for {
			n, addr, err := pc.ReadFrom(buf)
			if err != nil {
				return
			}
			q := new(dns.Msg)
			if q.Unpack(buf[:n]) != nil {
				continue
			}
			m := new(dns.Msg)
			m.SetReply(q)
			m.Answer = append(m.Answer, &dns.A{
				Hdr: dns.RR_Header{Name: q.Question[0].Name, Rrtype: dns.TypeA, Class: dns.ClassINET, Ttl: 120},
				A:   netip.MustParseAddr("192.0.2.99").AsSlice(),
			})
			b, _ := m.Pack()
			pc.WriteTo(b, addr)
		}
	}()
	s := New(nil, nil, nil, nil, nil)
	r, err := resolver.New([]string{pc.LocalAddr().String()}, 0)
	if err != nil {
		t.Fatal(err)
	}
	s.SetResolver(r)
	s.SetPolicy(testPolicy(t, false))
	m := query(t, s, "other.example.org.", dns.TypeA, netip.MustParseAddr("198.51.100.7"))
	if m.Rcode != dns.RcodeSuccess {
		t.Fatalf("rcode %d, want success from the upstream", m.Rcode)
	}
	ip, ttl := aOf(t, m)
	if ip != netip.MustParseAddr("192.0.2.99") || ttl != 120 {
		t.Fatalf("answer %s ttl %d, want 192.0.2.99 ttl 120", ip, ttl)
	}
}

func TestAnswerWhitelist(t *testing.T) {
	blocked := clientSpec{&ClientRule{ID: 1, Name: "off", Blocked: true}, []string{"198.51.100.7"}}
	limited := clientSpec{&ClientRule{ID: 2, Name: "games only", Groups: map[int64]bool{2: true}}, []string{"198.51.100.9"}}
	s := deadServer(t)
	s.SetPolicy(testPolicy(t, true, blocked, limited))

	// a blocked client is refused before anything else
	m := query(t, s, "a.l7.example.com.", dns.TypeA, netip.MustParseAddr("198.51.100.7"))
	if m.Rcode != dns.RcodeRefused {
		t.Fatalf("rcode %d, want REFUSED for a blocked client", m.Rcode)
	}
	// an unknown client is refused too (whitelist mode)
	m = query(t, s, "a.l7.example.com.", dns.TypeA, netip.MustParseAddr("198.51.100.8"))
	if m.Rcode != dns.RcodeRefused {
		t.Fatalf("rcode %d, want REFUSED for an unknown client", m.Rcode)
	}
	// a client limited to group 2 may use the L4 group
	ip, _ := queryA(t, s, "a.l4.example.com.", netip.MustParseAddr("198.51.100.9"))
	if ip != netip.MustParseAddr("198.51.100.1") {
		t.Fatalf("answer %s, want the pool for a client of group 2", ip)
	}
	// but its L7 query goes upstream instead of the group
	m = query(t, s, "a.l7.example.com.", dns.TypeA, netip.MustParseAddr("198.51.100.9"))
	if m.Rcode != dns.RcodeServerFailure {
		t.Fatalf("rcode %d, want SERVFAIL: group 1 is not allowed for this client", m.Rcode)
	}
}

func TestAnswerBadQueries(t *testing.T) {
	s := New(nil, nil, nil, nil, nil)
	s.SetPolicy(testPolicy(t, false))
	// a reply is not answered
	q := new(dns.Msg)
	q.SetQuestion("a.l7.example.com.", dns.TypeA)
	q.Response = true
	m := s.Answer(context.Background(), q, netip.MustParseAddr("198.51.100.7"), "udp")
	if m.Rcode != dns.RcodeFormatError {
		t.Fatalf("rcode %d, want FORMERR for a response", m.Rcode)
	}
	// no question
	m = s.Answer(context.Background(), new(dns.Msg), netip.MustParseAddr("198.51.100.7"), "udp")
	if m.Rcode != dns.RcodeFormatError {
		t.Fatalf("rcode %d, want FORMERR with no question", m.Rcode)
	}
	// the Android private DNS probe is answered NXDOMAIN locally
	m = query(t, s, "dnsotls.lab.ncom.", dns.TypeA, netip.MustParseAddr("198.51.100.7"))
	if m.Rcode != dns.RcodeNameError {
		t.Fatalf("rcode %d, want NXDOMAIN for the probe", m.Rcode)
	}
}

func TestAnswerTypeHTTPS(t *testing.T) {
	s := New(nil, nil, nil, nil, nil)
	s.SetPolicy(testPolicy(t, false))
	m := query(t, s, "a.l7.example.com.", dns.TypeHTTPS, netip.MustParseAddr("198.51.100.7"))
	if len(m.Answer) != 0 || m.Rcode != dns.RcodeSuccess {
		t.Fatalf("got %d answers rcode %d, want an empty success for HTTPS", len(m.Answer), m.Rcode)
	}
}

func TestAnswerL4CacheExpires(t *testing.T) {
	mapper := &fakeMapper{}
	s := New(nil, nil, nil, mapper, nil)
	s.SetPolicy(testPolicy(t, false))
	client := netip.MustParseAddr("198.51.100.7")
	queryA(t, s, "a.l4.example.com.", client)
	// a different name of the same group re-points the mapping
	queryA(t, s, "b.l4.example.com.", client)
	if mapper.calls != 2 || mapper.name != "b.l4.example.com" {
		t.Fatalf("mapping calls %d name %q, want 2 with the new name", mapper.calls, mapper.name)
	}
	// an entry older than a minute maps again
	s.recent.Store(mapKey{2, client}, mapSeen{name: "a.l4.example.com", at: time.Now().Add(-2 * time.Minute)})
	queryA(t, s, "a.l4.example.com.", client)
	if mapper.calls != 3 || mapper.name != "a.l4.example.com" {
		t.Fatalf("mapping calls %d name %q, want 3 with the stale entry refreshed", mapper.calls, mapper.name)
	}
}
