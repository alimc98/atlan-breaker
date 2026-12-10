package engine

import "testing"

func TestStatsSplitsUsageByDirection(t *testing.T) {
	e := &Engine{usage: map[string]int64{}, upUse: map[string]int64{}, dnUse: map[string]int64{}, l4: newL4(nil)}
	e.addUsage("198.51.100.7", 100, true)
	e.addUsage("198.51.100.7", 900, false)
	e.addUsage("198.51.100.9", 50, false)

	s := e.Stats()
	if s.UpUsage["198.51.100.7"] != 100 || s.DnUsage["198.51.100.7"] != 900 {
		t.Fatalf("client up %d down %d, want 100 900", s.UpUsage["198.51.100.7"], s.DnUsage["198.51.100.7"])
	}
	if s.Usage["198.51.100.7"] != 1000 || s.Usage["198.51.100.9"] != 50 {
		t.Fatalf("totals %v, want 1000 and 50", s.Usage)
	}
	if again := e.Stats(); len(again.UpUsage) != 0 || len(again.DnUsage) != 0 {
		t.Fatalf("second Stats still has usage: up %v down %v", again.UpUsage, again.DnUsage)
	}
}
