package panel

import (
	"context"
	"crypto/tls"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"net/netip"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/dnssrv"
	"github.com/Sir-MmD/dns-ui/internal/logs"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

func testStatusPanel(t *testing.T) *webServer {
	t.Helper()
	db, err := store.Open(filepath.Join(t.TempDir(), "status.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { db.Close() })
	p := &Panel{DB: db, Log: slog.New(slog.NewTextHandler(io.Discard, nil))}
	return &webServer{p: p}
}

func TestStatusHTMLAccountState(t *testing.T) {
	w := testStatusPanel(t)
	today := time.Now().Format("2006-01-02")
	cases := []struct {
		name string
		c    store.Client
		want string
	}{
		{"disabled", store.Client{Name: "Ali", Enabled: false}, "اتصال حساب شما خاموش است"},
		{"expired", store.Client{Name: "Ali", Enabled: true, Expires: "2000-01-01"}, "حساب شما منقضی شده است"},
		{"expires only after its day", store.Client{Name: "Ali", Enabled: true, Expires: today, DDNSIP: "203.0.113.7"}, "سرور DNS موقتاً خاموش است"},
		{"traffic quota", store.Client{Name: "Ali", Enabled: true, LimitGB: 1, SpeedMbps: 0, UsedBytes: int64(2e9)}, "سهمیه این دوره تمام شده است"},
		{"request quota", store.Client{Name: "Ali", Enabled: true, DailyReq: 10, ReqDay: today, UsedReq: 10}, "سهمیه درخواست امروز تمام شده است"},
	}
	for _, tc := range cases {
		if got := w.statusHTML(&tc.c, netip.Addr{}); got != tc.want {
			t.Errorf("%s: got %q, want %q", tc.name, got, tc.want)
		}
	}
}

func TestStatusHTMLIPState(t *testing.T) {
	w := testStatusPanel(t)
	visitor := netip.MustParseAddr("203.0.113.9")
	cases := []struct {
		name string
		c    store.Client
		v    netip.Addr
		want string
	}{
		{"nothing announced", store.Client{Name: "Ali", Enabled: true}, netip.Addr{}, "هنوز IP اعلام نشده"},
		{"nothing announced, visitor known", store.Client{Name: "Ali", Enabled: true}, visitor, "هنوز IP اعلام نشده"},
		{"announced elsewhere", store.Client{Name: "Ali", Enabled: true, DDNSIP: "203.0.113.7"}, visitor, "IP اعلام‌شده با IP فعلی شما یکی نیست — دکمه اعلام را بزنید"},
	}
	for _, tc := range cases {
		if got := w.statusHTML(&tc.c, tc.v); got != tc.want {
			t.Errorf("%s: got %q, want %q", tc.name, got, tc.want)
		}
	}
}

func TestStatusHTMLServiceState(t *testing.T) {
	w := testStatusPanel(t)
	c := store.Client{Name: "Ali", Enabled: true, DDNSIP: "203.0.113.7"}
	// No DNS server attached: the panel's own flag says it is down.
	if got := w.statusHTML(&c, netip.Addr{}); got != "سرور DNS موقتاً خاموش است" {
		t.Errorf("no server: got %q", got)
	}
	if got := w.statusHTML(&c, netip.MustParseAddr("203.0.113.7")); got != "سرور DNS موقتاً خاموش است" {
		t.Errorf("no server, up-to-date IP: got %q", got)
	}
}

type noopMapper struct{}

func (noopMapper) MapL4(context.Context, int64, int64, netip.Addr, netip.Addr, string) error {
	return nil
}

// runningDNS starts a real DNS server on a throwaway loopback port, so the panel's
// running flag is true.
func runningDNS(t *testing.T) *dnssrv.Server {
	t.Helper()
	db, err := store.Open(filepath.Join(t.TempDir(), "status-dns.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { db.Close() })
	lg := logs.New(db, 10, slog.New(slog.NewTextHandler(io.Discard, nil)))
	s := dnssrv.New(slog.New(slog.NewTextHandler(io.Discard, nil)), lg,
		func(netip.Addr) string { return "" }, noopMapper{}, func() *tls.Certificate { return nil })
	cfg := config.DNS{Listeners: []config.Listener{{Proto: "udp", IP: "127.0.0.1", Port: 0, Enabled: true}}}
	if err := s.Start(cfg); err != nil {
		t.Fatalf("start test dns server: %v", err)
	}
	t.Cleanup(func() { s.Stop() })
	return s
}

func TestStatusHTMLAllGood(t *testing.T) {
	w := testStatusPanel(t)
	w.p.DNS = runningDNS(t)
	c := store.Client{Name: "Ali", Enabled: true, DDNSIP: "203.0.113.7"}
	if got := w.statusHTML(&c, netip.MustParseAddr("203.0.113.7")); got != "IP شما به‌روز است" {
		t.Errorf("up to date: got %q", got)
	}
	if got := w.statusHTML(&c, netip.Addr{}); got != "همه‌چیز درست به نظر می‌رسد." {
		t.Errorf("all good: got %q", got)
	}
}

func TestVisitorAddrIgnoresPrivateAndLoopback(t *testing.T) {
	req := httptest.NewRequest(http.MethodGet, "http://panel.local/my/tok", nil)
	req.RemoteAddr = "127.0.0.1:1234"
	if got := visitorAddr(req); got.IsValid() {
		t.Errorf("loopback visitor should be dropped: %v", got)
	}
	req.RemoteAddr = "203.0.113.9:1234"
	if got := visitorAddr(req); got.String() != "203.0.113.9" {
		t.Errorf("public visitor: got %v", got)
	}
}

func TestPortalPageHasStatusSection(t *testing.T) {
	w := testStatusPanel(t)
	w.p.DNS = runningDNS(t)
	db := w.p.DB
	c := &store.Client{Name: "Ali", Enabled: true, DDNS: "tok12345678", DDNSIP: "203.0.113.7"}
	if err := db.SaveClient(c); err != nil {
		t.Fatal(err)
	}
	req := httptest.NewRequest(http.MethodGet, "http://panel.local/my/tok12345678", nil)
	req.RemoteAddr = "203.0.113.7:1234"
	rw := httptest.NewRecorder()
	w.portal(rw, req, "tok12345678")
	body := rw.Body.String()
	if rw.Code != 200 {
		t.Fatalf("portal returned %d", rw.Code)
	}
	for _, want := range []string{`id="status"`, "وضعیت اتصال", "?recheck=1", "IP شما به‌روز است"} {
		if !strings.Contains(body, want) {
			t.Errorf("portal page is missing %q", want)
		}
	}
}
