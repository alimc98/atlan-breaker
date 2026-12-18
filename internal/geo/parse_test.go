package geo

import (
	"net/netip"
	"strings"
	"testing"

	"google.golang.org/protobuf/encoding/protowire"
)

// geoEntry builds one geoip.dat entry: a country code, a list of CIDRs and a reverse flag.
func geoEntry(code string, reverse bool, cidrs ...[]byte) []byte {
	b := protowire.AppendTag(nil, 1, protowire.BytesType)
	b = protowire.AppendBytes(b, []byte(code))
	for _, c := range cidrs {
		b = protowire.AppendTag(b, 2, protowire.BytesType)
		b = protowire.AppendBytes(b, c)
	}
	if reverse {
		b = protowire.AppendTag(b, 3, protowire.VarintType)
		b = protowire.AppendVarint(b, 1)
	}
	wrapped := protowire.AppendTag(nil, 1, protowire.BytesType)
	return protowire.AppendBytes(wrapped, b)
}

// cidr is one geoip.dat CIDR: the address bytes and a prefix length.
func cidr(ip []byte, bits int) []byte {
	b := protowire.AppendTag(nil, 1, protowire.BytesType)
	b = protowire.AppendBytes(b, ip)
	b = protowire.AppendTag(b, 2, protowire.VarintType)
	return protowire.AppendVarint(b, uint64(bits))
}

func TestParseIPV4AndV6(t *testing.T) {
	raw := geoEntry("de", false, cidr(netip.MustParseAddr("203.0.113.0").AsSlice(), 24), cidr(netip.MustParseAddr("2001:db8:aa::").AsSlice(), 48))
	raw = append(raw, geoEntry("us", false, cidr(netip.MustParseAddr("198.51.100.0").AsSlice(), 24))...)
	g, err := ParseIP(raw)
	if err != nil {
		t.Fatal(err)
	}
	if g.Codes() != 2 {
		t.Fatalf("codes = %d, want 2", g.Codes())
	}
	for _, c := range []struct {
		addr netip.Addr
		want string
	}{
		{netip.MustParseAddr("203.0.113.5"), "DE"},
		{netip.MustParseAddr("203.0.114.5"), ""},
		{netip.MustParseAddr("198.51.100.9"), "US"},
		{netip.MustParseAddr("2001:db8:aa::1"), "DE"},
		{netip.MustParseAddr("2001:db8:ab::1"), ""},
		// an IPv4 address shown as a mapped IPv6 is still v4
		{netip.MustParseAddr("::ffff:203.0.113.5"), "DE"},
	} {
		if got := g.Country(c.addr); got != c.want {
			t.Errorf("%s: got %q, want %q", c.addr, got, c.want)
		}
	}
	if g.Country(netip.Addr{}) != "" {
		t.Error("the zero address got a country")
	}
}

func TestParseIPSkipsNonLookups(t *testing.T) {
	// a code longer than two letters and a reversed list are counted but never matched
	raw := geoEntry("de", false, cidr(netip.MustParseAddr("203.0.113.0").AsSlice(), 24))
	raw = append(raw, geoEntry("spam", false, cidr(netip.MustParseAddr("198.51.100.0").AsSlice(), 24))...)
	raw = append(raw, geoEntry("rdns", true, cidr(netip.MustParseAddr("192.0.2.0").AsSlice(), 24))...)
	g, err := ParseIP(raw)
	if err != nil {
		t.Fatal(err)
	}
	if g.Codes() != 3 {
		t.Fatalf("codes = %d, want 3 (the skipped lists are still entries)", g.Codes())
	}
	if got := g.Country(netip.MustParseAddr("198.51.100.9")); got != "" {
		t.Fatalf("a bad-code range matched: %q", got)
	}
	if got := g.Country(netip.MustParseAddr("192.0.2.9")); got != "" {
		t.Fatalf("a reversed list matched: %q", got)
	}
	if got := g.Country(netip.MustParseAddr("203.0.113.9")); got != "DE" {
		t.Fatalf("got %q, want DE", got)
	}
}

func TestParseIPTruncated(t *testing.T) {
	// a length that runs past the end of the file
	raw := append([]byte{0x0a, 0x20}, []byte("only four")...)
	if _, err := ParseIP(raw); err == nil || !strings.Contains(err.Error(), "geoip: bad entry") {
		t.Fatalf("err = %v, want geoip: bad entry", err)
	}
}

func TestParseIPEmpty(t *testing.T) {
	if _, err := ParseIP(nil); err == nil || !strings.Contains(err.Error(), "geoip: no entries") {
		t.Fatalf("err = %v, want geoip: no entries", err)
	}
}

func TestParseIPMergesAdjacentV4(t *testing.T) {
	// two neighbouring /24s of one country become one range, so the lookup spans the seam
	raw := geoEntry("de", false, cidr(netip.MustParseAddr("203.0.113.0").AsSlice(), 24))
	raw = append(raw, geoEntry("de", false, cidr(netip.MustParseAddr("203.0.114.0").AsSlice(), 24))...)
	g, err := ParseIP(raw)
	if err != nil {
		t.Fatal(err)
	}
	if len(g.v4) != 1 {
		t.Fatalf("%d v4 ranges, want 1 merged range", len(g.v4))
	}
	if got := g.Country(netip.MustParseAddr("203.0.113.255")); got != "DE" {
		t.Fatalf("the low block broke: %q", got)
	}
	if got := g.Country(netip.MustParseAddr("203.0.114.1")); got != "DE" {
		t.Fatalf("the high block broke: %q", got)
	}
}

func TestParseIPV6StaysSeparate(t *testing.T) {
	// v6 ranges are looked up per range; merging them is not wired up (plan 007)
	raw := geoEntry("de", false, cidr(netip.MustParseAddr("2001:db8:aa::").AsSlice(), 64))
	raw = append(raw, geoEntry("de", false, cidr(netip.MustParseAddr("2001:db8:ab::").AsSlice(), 64))...)
	g, err := ParseIP(raw)
	if err != nil {
		t.Fatal(err)
	}
	if len(g.v6) != 2 {
		t.Fatalf("%d v6 ranges, want 2: no v6 merge yet", len(g.v6))
	}
	for _, a := range []string{"2001:db8:aa::1", "2001:db8:ab::1"} {
		if got := g.Country(netip.MustParseAddr(a)); got != "DE" {
			t.Errorf("%s: got %q, want DE", a, got)
		}
	}
}
