package engine

import (
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

func TestMarksDecoupledFromGroupID(t *testing.T) {
	cfg := Config{Groups: []GroupConf{
		{ID: 1, Layer: "L4", Pool: "198.51.100.1", Ports: []store.Port{{Proto: "both", From: 80}}},
		{ID: 65537, Layer: "L4", Pool: "198.51.100.2", Ports: []store.Port{{Proto: "both", From: 80}}},
	}}
	mm := marks(cfg)
	if mm[1] == mm[65537] {
		t.Fatalf("ids 1 and 65537 share the mark 0x%08x", mm[1])
	}
	if len(mm) != 2 {
		t.Fatalf("marks %v, want two", mm)
	}
}

func TestMarksUniqueDense(t *testing.T) {
	cfg := Config{}
	for i := int64(1); i <= 10; i++ {
		cfg.Groups = append(cfg.Groups, GroupConf{
			ID: i * 1000, Layer: "L4", Pool: "198.51.100.1",
			Ports: []store.Port{{Proto: "both", From: 80}}, // gaps between the ids
		})
	}
	// a group that gets no rules must get no mark
	cfg.Groups = append(cfg.Groups, GroupConf{ID: 500, Layer: "L7"})
	mm := marks(cfg)
	if _, ok := mm[500]; ok {
		t.Fatal("an excluded group got a mark")
	}
	seen := map[uint32]bool{}
	n := uint32(1)
	for _, g := range l4Groups(cfg) {
		if want := markBase | n; mm[g.ID] != want {
			t.Fatalf("group %d has mark 0x%08x, want 0x%08x", g.ID, mm[g.ID], want)
		}
		if seen[mm[g.ID]] {
			t.Fatalf("mark 0x%08x assigned twice", mm[g.ID])
		}
		seen[mm[g.ID]] = true
		n++
	}
	if seen[markBase] {
		t.Fatal("mark 0 (markBase alone) was assigned")
	}
}
