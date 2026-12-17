package panel

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"math/big"
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

// testCert makes a throwaway certificate for the given DNS names.
func testCert(t *testing.T, names ...string) *tls.Certificate {
	t.Helper()
	key, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	tmpl := &x509.Certificate{
		SerialNumber: big.NewInt(1),
		Subject:      pkix.Name{CommonName: names[0]},
		NotBefore:    time.Now().Add(-time.Hour),
		NotAfter:     time.Now().Add(time.Hour),
		DNSNames:     names,
		KeyUsage:     x509.KeyUsageDigitalSignature,
		ExtKeyUsage:  []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth},
	}
	der, err := x509.CreateCertificate(rand.Reader, tmpl, tmpl, &key.PublicKey, key)
	if err != nil {
		t.Fatal(err)
	}
	return &tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key}
}

func TestPortalBase(t *testing.T) {
	gen := config.DefaultGeneral()
	gen.PortalBase = "https://my.atlanbr.ir/"
	req := httptest.NewRequest(http.MethodGet, "http://panel.local/my/tok", nil)
	if got := portalBase(req, gen); got != "https://my.atlanbr.ir" {
		t.Errorf("configured base: got %q", got)
	}

	gen.PortalBase = ""
	req.Host = "my.atlanbr.ir"
	if got := portalBase(req, gen); got != "http://my.atlanbr.ir" {
		t.Errorf("request base: got %q", got)
	}
	req.Header.Set("X-Forwarded-Proto", "https")
	if got := portalBase(req, gen); got != "https://my.atlanbr.ir" {
		t.Errorf("forwarded https: got %q", got)
	}
	req.Header.Del("X-Forwarded-Proto")
	req.TLS = &tls.ConnectionState{}
	if got := portalBase(req, gen); got != "https://my.atlanbr.ir" {
		t.Errorf("tls base: got %q", got)
	}
	if got := portalBase(nil, gen); got != "" {
		t.Errorf("nil request: got %q", got)
	}
}

func TestCopyValEscapes(t *testing.T) {
	got := copyVal("mono", `a"b<c`)
	if strings.Contains(got, `"b<c`) {
		t.Errorf("value is not escaped: %s", got)
	}
	if !strings.Contains(got, "&#34;") || !strings.Contains(got, "&lt;c") {
		t.Errorf("missing escaped characters: %s", got)
	}
}

func TestAppsSection(t *testing.T) {
	got := appsSection("https://my.atlanbr.ir", "tok12345678")
	for _, want := range []string{
		appWindowsURL, appAndroidURL,
		`href="` + appWindowsURL + `"`,
		`href="` + appAndroidURL + `"`,
		`rel="noreferrer"`,
		"https://my.atlanbr.ir/my/tok12345678",
		"Atlan Breaker",
		"دانلود برنامه Atlan Breaker",
		"#guide",
	} {
		if !strings.Contains(got, want) {
			t.Errorf("apps section is missing %q", want)
		}
	}
	if !strings.Contains(appWindowsURL, appReleasesURL+"/download/") || !strings.Contains(appAndroidURL, appReleasesURL+"/download/") {
		t.Errorf("download links must use the latest release alias: %q, %q", appWindowsURL, appAndroidURL)
	}
}

func TestConnectionGuideManual(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "guide.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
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

	cert := testCert(t, "plus.atlanbr.ir")
	got := connectionGuide(db, "94.184.37.126", cert, "tok12345678")
	for _, want := range []string{
		"94.184.37.126",
		"تست و ثبت IP فعلی",
		"ویندوز ۱۰ و ۱۱",
		"<h4>اندروید — DNS خصوصی</h4>",
		"plus.atlanbr.ir",
		"<h4>مودم و روتر — همه دستگاه‌های شبکه</h4>",
		"Use the following DNS servers",
		"<h4>آیفون و iPad</h4>",
		"https://plus.atlanbr.ir:2053/dns-query",
		"YogaDNS",
	} {
		if !strings.Contains(got, want) {
			t.Errorf("guide is missing %q", want)
		}
	}

	// Without a certificate Private DNS and DoH cannot work, so they are not offered.
	plain := connectionGuide(db, "94.184.37.126", nil, "tok12345678")
	if strings.Contains(plain, "<h4>اندروید — DNS خصوصی</h4>") {
		t.Error("Private DNS offered without a certificate")
	}
	if strings.Contains(plain, "https://plus.atlanbr.ir") {
		t.Error("DoH URL offered without a certificate")
	}
	if !strings.Contains(plain, "<h4>مودم و روتر") {
		t.Error("manual router guide missing without a certificate")
	}

	if empty := connectionGuide(db, "", cert, "tok12345678"); strings.Contains(empty, "<h4>") {
		t.Error("guide steps shown without a DNS address")
	}
}

func TestPortalPageShowsAppsAndManualGuide(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "portal.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	gen := config.DefaultGeneral()
	gen.Domain = "my.atlanbr.ir"
	gen.PortalBase = "https://my.atlanbr.ir"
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
	w := &webServer{p: p}
	req := httptest.NewRequest(http.MethodGet, "https://my.atlanbr.ir/my/"+token, nil)
	req.Host = "my.atlanbr.ir"
	req.TLS = &tls.ConnectionState{}
	rec := httptest.NewRecorder()
	w.portal(rec, req, token)
	if rec.Code != http.StatusOK {
		t.Fatalf("portal status %d", rec.Code)
	}
	body := rec.Body.String()
	for _, want := range []string{
		"ATLAN BREAKER",
		`id="apps"`,
		`href="#apps"`,
		appWindowsURL,
		appAndroidURL,
		"https://my.atlanbr.ir/my/" + token,
		"https://my.atlanbr.ir/ddns/" + token,
		"<h4>ویندوز ۱۰ و ۱۱</h4>",
		"<h4>اندروید — DNS خصوصی</h4>",
		"<h4>مودم و روتر — همه دستگاه‌های شبکه</h4>",
		"<h4>آیفون و iPad</h4>",
	} {
		if !strings.Contains(body, want) {
			t.Errorf("portal page is missing %q", want)
		}
	}
	if csp := rec.Header().Get("Content-Security-Policy"); !strings.HasPrefix(csp, "default-src 'none'") {
		t.Errorf("unexpected CSP: %q", csp)
	}
}
