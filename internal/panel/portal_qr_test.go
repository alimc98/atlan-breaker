package panel

import (
	"encoding/xml"
	"io"
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"strings"
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

func TestQRSVG(t *testing.T) {
	got := qrSVG("https://my.atlanbr.ir/my/tok12345678")
	if !strings.HasPrefix(got, "<") {
		t.Errorf("output does not start with markup: %s", got)
	}
	if !strings.Contains(got, "<svg") {
		t.Errorf("output has no svg: %s", got)
	}
	long := qrSVG("https://my.atlanbr.ir/my/" + strings.Repeat("tok12345678", 6))
	if long == "" {
		t.Error("long URL did not encode")
	}
	if !strings.Contains(long, "<svg") {
		t.Errorf("long URL output has no svg")
	}
}

// profileTestServer opens a store with one client, a local node and DoH enabled,
// the same setup the portal page test uses.
func profileTestServer(t *testing.T) (*webServer, string) {
	t.Helper()
	db, err := store.Open(filepath.Join(t.TempDir(), "profile.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { db.Close() })
	gen := config.DefaultGeneral()
	gen.Domain = "my.atlanbr.ir"
	if err := db.PutJSON(config.KeyGeneral, gen); err != nil {
		t.Fatal(err)
	}
	dnsCfg := config.DefaultDNS()
	for i := range dnsCfg.Listeners {
		if dnsCfg.Listeners[i].Proto == "dot" || dnsCfg.Listeners[i].Proto == "doh" {
			dnsCfg.Listeners[i].Enabled = true
		}
	}
	if err := db.PutJSON(config.KeyDNS, dnsCfg); err != nil {
		t.Fatal(err)
	}
	if err := db.SaveNode(&store.Node{Name: "local", Local: true, Enabled: true, Addr: "94.184.37.126"}); err != nil {
		t.Fatal(err)
	}
	const token = "tok12345678"
	if err := db.SaveClient(&store.Client{Name: "Ali", Enabled: true, AllGroups: true, DDNS: token}); err != nil {
		t.Fatal(err)
	}
	p := &Panel{DB: db}
	p.cert = testCert(t, "plus.atlanbr.ir")
	return &webServer{p: p}, token
}

func TestIOSProfileXML(t *testing.T) {
	w, _ := profileTestServer(t)
	b := w.iosProfile("https://plus.atlanbr.ir:2053/dns-query", []string{"94.184.37.126"})
	if len(b) == 0 {
		t.Fatal("empty profile")
	}
	if !strings.Contains(string(b), "com.apple.dnsSettings.managed") {
		t.Error("profile has no dnsSettings payload")
	}
	if !strings.Contains(string(b), "DNSProtocol") || !strings.Contains(string(b), "<string>HTTPS</string>") {
		t.Error("profile does not set DNSProtocol HTTPS")
	}
	dec := xml.NewDecoder(strings.NewReader(string(b)))
	for {
		err := dec.Decode(new(any))
		if err == io.EOF {
			break
		}
		if err != nil {
			t.Fatalf("profile is not well-formed XML: %v", err)
		}
	}
	if u := w.iosProfile("https://plus.atlanbr.ir:2053/dns-query", nil); len(u) == 0 {
		t.Error("profile without addresses is empty")
	}
}

func TestPortalMobileConfigMux(t *testing.T) {
	w, token := profileTestServer(t)
	mux := w.app()

	req := httptest.NewRequest(http.MethodGet, "/my/"+token+"/ios.mobileconfig", nil)
	rec := httptest.NewRecorder()
	mux.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("profile status %d, body: %s", rec.Code, rec.Body.String())
	}
	if ct := rec.Header().Get("Content-Type"); ct != "application/x-apple-aspen-config" {
		t.Errorf("content type %q", ct)
	}
	if cd := rec.Header().Get("Content-Disposition"); !strings.Contains(cd, "AtlanBreaker.mobileconfig") {
		t.Errorf("content disposition %q", cd)
	}
	if !strings.Contains(rec.Body.String(), "com.apple.dnsSettings.managed") {
		t.Error("served profile has no dnsSettings payload")
	}

	bad := httptest.NewRequest(http.MethodGet, "/my/badtoken0/ios.mobileconfig", nil)
	rec = httptest.NewRecorder()
	mux.ServeHTTP(rec, bad)
	if rec.Code != http.StatusNotFound {
		t.Errorf("bad token status %d, want 404", rec.Code)
	}

	// A portal page link must be in the guide so the user can find the profile.
	req = httptest.NewRequest(http.MethodGet, "/my/"+token, nil)
	rec = httptest.NewRecorder()
	mux.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("portal status %d", rec.Code)
	}
	if !strings.Contains(rec.Body.String(), "/my/"+token+"/ios.mobileconfig") {
		t.Error("the guide does not link to the iOS profile")
	}
}
