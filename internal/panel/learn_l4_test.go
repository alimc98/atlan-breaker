package panel

import (
	"path/filepath"
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

// TestFallbackGroupForLayer4: a repeated name with no group goes to the Layer 4 group the admin
// picked, so the probe uses its ports, and keeps the L7 fallback otherwise.
func TestFallbackGroupForLayer4(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "dns-ui.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	local := &store.Node{Name: "local", Local: true, Enabled: true, L7: true, L4: true, Pool: []string{"45.13.38.166"}}
	exit := &store.Node{Name: "exit", Enabled: true, L7: true}
	for _, n := range []*store.Node{local, exit} {
		if err := db.SaveNode(n); err != nil {
			t.Fatal(err)
		}
	}
	l7 := &store.Group{Name: "Streaming", Enabled: true, Layer: "L7", NodeID: local.ID, ExitIDs: []int64{exit.ID}}
	l4 := &store.Group{Name: "Games", Enabled: true, Layer: "L4", NodeID: local.ID,
		Ports: []store.Port{{Proto: "udp", From: 27000, To: 27100}}, PoolAuto: true}
	for _, g := range []*store.Group{l7, l4} {
		if err := db.SaveGroup(g); err != nil {
			t.Fatal(err)
		}
	}
	p := &Panel{DB: db}

	got, err := p.fallbackGroupFor()
	if err != nil || got.ID != l7.ID {
		t.Fatalf("no pick: got %+v, %v; want the L7 group", got, err)
	}

	d := config.LoadDNS(db)
	d.LearnL4Group = l4.ID
	if err := db.PutJSON(config.KeyDNS, d); err != nil {
		t.Fatal(err)
	}
	got, err = p.fallbackGroupFor()
	if err != nil || got.ID != l4.ID {
		t.Fatalf("picked: got %+v, %v; want the Layer 4 group", got, err)
	}
	if got.Layer != "L4" || len(got.Ports) != 1 {
		t.Fatalf("picked group has no ports: %+v", got)
	}
}
