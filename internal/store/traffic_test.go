package store

import (
	"path/filepath"
	"testing"
)

func TestAddClientUsageSplitsDirections(t *testing.T) {
	db, err := Open(filepath.Join(t.TempDir(), "t.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.W.Close()
	defer db.R.Close()

	c := &Client{Name: "a", Enabled: true}
	if err := db.SaveClient(c); err != nil {
		t.Fatal(err)
	}
	if err := db.AddClientUsage(map[int64]ClientBytes{c.ID: {Up: 100, Down: 900}}); err != nil {
		t.Fatal(err)
	}
	if err := db.AddClientUsage(map[int64]ClientBytes{c.ID: {Up: 20, Down: 80}}); err != nil {
		t.Fatal(err)
	}
	if err := db.AddClientRequests("2026-12-09", map[int64]int64{c.ID: 900}); err != nil {
		t.Fatal(err)
	}
	got, _ := db.Client(c.ID)
	if got.UpBytes != 120 || got.DownBytes != 980 || got.UsedBytes != 1100 {
		t.Fatalf("up %d down %d total %d, want 120 980 1100", got.UpBytes, got.DownBytes, got.UsedBytes)
	}
	if err := db.ResetClientUsage(c.ID); err != nil {
		t.Fatal(err)
	}
	got, _ = db.Client(c.ID)
	if got.UpBytes != 0 || got.DownBytes != 0 || got.UsedBytes != 0 || got.UsedReq != 0 {
		t.Fatalf("after reset up %d down %d total %d requests %d, want all zero", got.UpBytes, got.DownBytes, got.UsedBytes, got.UsedReq)
	}
}
