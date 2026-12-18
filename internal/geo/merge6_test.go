package geo

import (
	"net/netip"
	"testing"
)

// pref builds a v6 range from the address s, with the range's hi ending at the
// given last byte (so "2001:db8::" + 0xff is 2001:db8::/120).
func pref(t *testing.T, s string, hiLast byte) ([16]byte, [16]byte) {
	t.Helper()
	a, err := netip.ParseAddr(s)
	if err != nil {
		t.Fatalf("bad address %q: %v", s, err)
	}
	lo := a.As16()
	hi := lo
	hi[15] = hiLast
	return lo, hi
}

func TestMerge6(t *testing.T) {
	// adjacent with a carry over 0xff (…:00ff + 1 = …:0100) and same cc: one range
	lo1, hi1 := pref(t, "2001:db8::", 0xff)
	lo2, hi2 := pref(t, "2001:db8::100", 0xff)
	got := merge6([]range6{{lo1, hi1, 1}, {lo2, hi2, 1}})
	if len(got) != 1 || got[0].lo != lo1 || got[0].hi != hi2 {
		t.Fatalf("adjacent ranges did not merge: %v", got)
	}

	// overlapping and same cc: one range keeping the wider bounds
	lo3, hi3 := pref(t, "2001:db8::200", 0xff)
	_, hi4 := pref(t, "2001:db8::200", 0xff)
	hi4[14] = 0x03 // 2001:db8::3ff
	got = merge6([]range6{{lo3, hi3, 1}, {lo3, hi4, 1}})
	if len(got) != 1 || got[0].hi != hi4 {
		t.Fatalf("overlapping ranges did not merge: %v", got)
	}

	// disjoint and same cc: two ranges
	lo5, hi5 := pref(t, "2001:db8::400", 0xff)
	lo6, hi6 := pref(t, "2001:db8::600", 0xff)
	got = merge6([]range6{{lo5, hi5, 1}, {lo6, hi6, 1}})
	if len(got) != 2 {
		t.Fatalf("disjoint ranges merged: %v", got)
	}

	// adjacent but different cc: two ranges
	got = merge6([]range6{{lo1, hi1, 1}, {lo2, hi2, 2}})
	if len(got) != 2 {
		t.Fatalf("ranges of different countries merged: %v", got)
	}

	// a hi of all 0xff cannot be incremented, so the all-zeros range stays apart
	var max [16]byte
	for i := range max {
		max[i] = 0xff
	}
	got = merge6([]range6{{lo1, max, 1}, {[16]byte{}, [16]byte{}, 1}})
	if len(got) != 2 {
		t.Fatalf("the maximum range merged past its end: %v", got)
	}

	// adjacent with a carry over 0xff: fold across the boundary (…:00ff + 1 = …:0100)
	lo7, hi7 := pref(t, "2001:db8::500", 0xff)
	got = merge6([]range6{{lo5, hi5, 1}, {lo7, hi7, 1}})
	if len(got) != 1 || got[0].hi != hi7 {
		t.Fatalf("ranges across a carry did not merge: %v", got)
	}
}
