package store

import (
	"path/filepath"
	"testing"
)

func TestAddClientRequestsCountsPerDay(t *testing.T) {
	db, err := Open(filepath.Join(t.TempDir(), "t.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.W.Close()
	defer db.R.Close()

	c := &Client{Name: "a", Enabled: true, DailyReq: 1000}
	if err := db.SaveClient(c); err != nil {
		t.Fatal(err)
	}
	if err := db.AddClientRequests("2026-12-09", map[int64]int64{c.ID: 600}); err != nil {
		t.Fatal(err)
	}
	if err := db.AddClientRequests("2026-12-09", map[int64]int64{c.ID: 300}); err != nil {
		t.Fatal(err)
	}
	got, _ := db.Client(c.ID)
	if got.UsedReq != 900 || got.ReqDay != "2026-12-09" {
		t.Fatalf("same day: used %d on %q, want 900 on 2026-12-09", got.UsedReq, got.ReqDay)
	}
	if err := db.AddClientRequests("2026-12-10", map[int64]int64{c.ID: 50}); err != nil {
		t.Fatal(err)
	}
	got, _ = db.Client(c.ID)
	if got.UsedReq != 50 || got.ReqDay != "2026-12-10" {
		t.Fatalf("next day: used %d on %q, want 50 on 2026-12-10", got.UsedReq, got.ReqDay)
	}
}

func TestDailyRequestsSurviveSave(t *testing.T) {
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
	c.DailyReq = 1000
	if err := db.SaveClient(c); err != nil {
		t.Fatal(err)
	}
	got, _ := db.Client(c.ID)
	if got.DailyReq != 1000 {
		t.Fatalf("daily cap %d after update, want 1000", got.DailyReq)
	}
}
