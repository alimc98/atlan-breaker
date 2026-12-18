package panel

import (
	"errors"
	"io"
	"log/slog"
	"net/netip"
	"path/filepath"
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

func testAnnouncePanel(t *testing.T) (*webServer, *store.DB) {
	t.Helper()
	db, err := store.Open(filepath.Join(t.TempDir(), "announce.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { db.Close() })
	p := &Panel{DB: db, Log: slog.New(slog.NewTextHandler(io.Discard, nil))}
	return &webServer{p: p}, db
}

// stopRebuildTimer keeps the scheduled rebuild from firing into a panel that
// has no engine attached; the tests below assert the schedule itself.
func stopRebuildTimer(p *Panel) {
	if p.rebuildTimer != nil {
		p.rebuildTimer.Stop()
	}
}

func TestAnnounceSameIPDoesNothing(t *testing.T) {
	w, db := testAnnouncePanel(t)
	c := &store.Client{Name: "Ali", Enabled: true, DDNS: "tok12345678", DDNSIP: "203.0.113.7"}
	if err := db.SaveClient(c); err != nil {
		t.Fatal(err)
	}
	if err := w.announceIP(c, netip.MustParseAddr("203.0.113.7")); err != nil {
		t.Fatalf("same-IP announce failed: %v", err)
	}
	if w.p.rebuildTimer != nil {
		t.Error("a repeat announce scheduled a rebuild")
	}
}

func TestAnnounceChangedIPSavesAndSchedulesRebuild(t *testing.T) {
	w, db := testAnnouncePanel(t)
	c := &store.Client{Name: "Ali", Enabled: true, DDNS: "tok12345678", DDNSIP: "203.0.113.7"}
	if err := db.SaveClient(c); err != nil {
		t.Fatal(err)
	}
	if err := w.announceIP(c, netip.MustParseAddr("203.0.113.9")); err != nil {
		t.Fatalf("announce failed: %v", err)
	}
	defer stopRebuildTimer(w.p)
	if w.p.rebuildTimer == nil {
		t.Fatal("a changed IP did not schedule a rebuild")
	}
	saved, err := db.Client(c.ID)
	if err != nil {
		t.Fatal(err)
	}
	if saved.DDNSIP != "203.0.113.9" {
		t.Fatalf("the announced IP was not saved: %q", saved.DDNSIP)
	}
}

func TestAnnounceStaticHolderConflicts409(t *testing.T) {
	w, db := testAnnouncePanel(t)
	c := &store.Client{Name: "Ali", Enabled: true, DDNS: "tok12345678"}
	if err := db.SaveClient(c); err != nil {
		t.Fatal(err)
	}
	static := &store.Client{Name: "Static", Enabled: true, IPs: []string{"203.0.113.9"}}
	if err := db.SaveClient(static); err != nil {
		t.Fatal(err)
	}
	err := w.announceIP(c, netip.MustParseAddr("203.0.113.9"))
	var ae announceError
	if !errors.As(err, &ae) || ae.code != 409 {
		t.Fatalf("static holder conflict is not a 409: %v", err)
	}
	saved, _ := db.Client(c.ID)
	if saved.DDNSIP != "" {
		t.Fatalf("a conflicted announce must not save the IP: %q", saved.DDNSIP)
	}
}

func TestAnnounceStaticWinsOverDynamicHolder(t *testing.T) {
	// exact old semantics: the static 409 fires before any dynamic claim is cleared
	w, db := testAnnouncePanel(t)
	c := &store.Client{Name: "Ali", Enabled: true, DDNS: "tok12345678"}
	if err := db.SaveClient(c); err != nil {
		t.Fatal(err)
	}
	dyn := &store.Client{Name: "Dyn", Enabled: true, DDNS: "tok87654321", DDNSIP: "203.0.113.9"}
	if err := db.SaveClient(dyn); err != nil {
		t.Fatal(err)
	}
	static := &store.Client{Name: "Static", Enabled: true, IPs: []string{"203.0.113.9"}}
	if err := db.SaveClient(static); err != nil {
		t.Fatal(err)
	}
	err := w.announceIP(c, netip.MustParseAddr("203.0.113.9"))
	var ae announceError
	if !errors.As(err, &ae) || ae.code != 409 {
		t.Fatalf("static holder conflict is not a 409: %v", err)
	}
	kept, _ := db.Client(dyn.ID)
	if kept.DDNSIP != "203.0.113.9" {
		t.Fatalf("the 409 cleared a dynamic holder's IP: %q", kept.DDNSIP)
	}
}

func TestAnnounceDDNSTakeover(t *testing.T) {
	w, db := testAnnouncePanel(t)
	c := &store.Client{Name: "Ali", Enabled: true, DDNS: "tok12345678"}
	if err := db.SaveClient(c); err != nil {
		t.Fatal(err)
	}
	dyn := &store.Client{Name: "Reza", Enabled: true, DDNS: "tok87654321", DDNSIP: "203.0.113.9"}
	if err := db.SaveClient(dyn); err != nil {
		t.Fatal(err)
	}
	if err := w.announceIP(c, netip.MustParseAddr("203.0.113.9")); err != nil {
		t.Fatalf("announce failed: %v", err)
	}
	defer stopRebuildTimer(w.p)
	moved, _ := db.Client(dyn.ID)
	if moved.DDNSIP != "" {
		t.Fatalf("the old holder keeps the dynamic IP: %q", moved.DDNSIP)
	}
	saved, _ := db.Client(c.ID)
	if saved.DDNSIP != "203.0.113.9" {
		t.Fatalf("the new claim was not saved: %q", saved.DDNSIP)
	}
}

// the store helpers behind the announce path, pinned directly
func TestClientIPHolderAndClear(t *testing.T) {
	_, db := testAnnouncePanel(t)
	dyn := &store.Client{Name: "Reza", Enabled: true, DDNS: "tok87654321", DDNSIP: "203.0.113.9"}
	if err := db.SaveClient(dyn); err != nil {
		t.Fatal(err)
	}
	static := &store.Client{Name: "Static", Enabled: true, IPs: []string{"203.0.113.11"}}
	if err := db.SaveClient(static); err != nil {
		t.Fatal(err)
	}
	o, err := db.ClientIPHolder("203.0.113.9", 0)
	if err != nil {
		t.Fatalf("holder lookup failed: %v", err)
	}
	if o.ID != dyn.ID {
		t.Fatalf("wrong holder: %d", o.ID)
	}
	if _, err := db.ClientIPHolder("203.0.113.9", dyn.ID); !errors.Is(err, store.ErrNotFound) {
		t.Error("the excluding id did not take effect")
	}
	if _, err := db.ClientIPHolder("203.0.113.12", 0); !errors.Is(err, store.ErrNotFound) {
		t.Fatalf("a free address is not ErrNotFound: %v", err)
	}
	if err := db.ClearDDNSIP(dyn.ID); err != nil {
		t.Fatal(err)
	}
	kept, _ := db.Client(dyn.ID)
	if kept.DDNSIP != "" || len(kept.IPs) != 0 {
		t.Fatalf("ClearDDNSIP touched more than ddns_ip: %q %v", kept.DDNSIP, kept.IPs)
	}
}
