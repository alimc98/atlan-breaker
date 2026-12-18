package dnssrv

import (
	"bytes"
	"encoding/base64"
	"net/http"
	"net/http/httptest"
	"net/netip"
	"testing"

	"github.com/miekg/dns"
)

// dohQuery packs one A query for example.com as a DoH body.
func dohQuery(t *testing.T) []byte {
	t.Helper()
	q := new(dns.Msg)
	q.SetQuestion("example.com.", dns.TypeA)
	b, err := q.Pack()
	if err != nil {
		t.Fatal(err)
	}
	return b
}

// dohServer returns a server whose DoH gate is open and whose upstream is offline
// (a closed loopback port).
func dohServer(t *testing.T) *Server {
	s := deadServer(t)
	s.mu.Lock()
	s.running = true
	s.mu.Unlock()
	return s
}

func TestDoHPost(t *testing.T) {
	s := dohServer(t)
	req := httptest.NewRequest(http.MethodPost, "/dns-query", bytes.NewReader(dohQuery(t)))
	rw := httptest.NewRecorder()
	s.ServeDoH(rw, req, netip.MustParseAddr("198.51.100.7"))
	if rw.Code != http.StatusOK {
		t.Fatalf("status %d, want 200", rw.Code)
	}
	if got := rw.Header().Get("Content-Type"); got != "application/dns-message" {
		t.Fatalf("content type %q, want application/dns-message", got)
	}
	m := new(dns.Msg)
	if err := m.Unpack(rw.Body.Bytes()); err != nil {
		t.Fatalf("reply does not unpack: %v", err)
	}
	if !m.Response || m.Rcode != dns.RcodeServerFailure {
		t.Fatalf("reply %+v, want a SERVFAIL response (the loopback upstream is down)", m)
	}
}

func TestDoHGet(t *testing.T) {
	s := dohServer(t)
	req := httptest.NewRequest(http.MethodGet, "/dns-query?dns="+base64URL(t, dohQuery(t)), nil)
	rw := httptest.NewRecorder()
	s.ServeDoH(rw, req, netip.MustParseAddr("198.51.100.7"))
	if rw.Code != http.StatusOK {
		t.Fatalf("status %d, want 200", rw.Code)
	}
	m := new(dns.Msg)
	if err := m.Unpack(rw.Body.Bytes()); err != nil {
		t.Fatalf("reply does not unpack: %v", err)
	}
}

// base64URL encodes a DoH body as the RFC 8484 dns= parameter.
func base64URL(t *testing.T, b []byte) string {
	t.Helper()
	return base64.RawURLEncoding.EncodeToString(b)
}

func TestDoHBadRequests(t *testing.T) {
	s := dohServer(t)
	cases := []struct {
		name string
		req  *http.Request
		want int
	}{
		{"bad base64", httptest.NewRequest(http.MethodGet, "/dns-query?dns=!!", nil), 400},
		{"no dns param", httptest.NewRequest(http.MethodGet, "/dns-query", nil), 400},
		{"empty body", httptest.NewRequest(http.MethodPost, "/dns-query", bytes.NewReader(nil)), 400},
		{"garbage body", httptest.NewRequest(http.MethodPost, "/dns-query", bytes.NewReader([]byte("hello"))), 400},
		{"wrong method", httptest.NewRequest(http.MethodPut, "/dns-query", nil), 405},
	}
	for _, c := range cases {
		rw := httptest.NewRecorder()
		s.ServeDoH(rw, c.req, netip.MustParseAddr("198.51.100.7"))
		if rw.Code != c.want {
			t.Errorf("%s: status %d, want %d", c.name, rw.Code, c.want)
		}
	}
}

func TestDoHStopped(t *testing.T) {
	s := New(nil, nil, nil, nil, nil) // never started
	req := httptest.NewRequest(http.MethodPost, "/dns-query", bytes.NewReader(dohQuery(t)))
	rw := httptest.NewRecorder()
	s.ServeDoH(rw, req, netip.MustParseAddr("198.51.100.7"))
	if rw.Code != http.StatusServiceUnavailable {
		t.Fatalf("status %d, want 503 while stopped", rw.Code)
	}
}

func TestDoHOversizedBody(t *testing.T) {
	s := dohServer(t)
	// a valid 65536-byte message: 4090 A records and one long TXT. The LimitReader cuts
	// it at 65535, so the last record never arrives and the message cannot unpack.
	var body bytes.Buffer
	body.WriteString("\x00\x00\x81\x00\x00\x01\x0f\xfb\x00\x00\x00\x00") // header: 4091 answer records
	body.WriteString("\x01a\x07example\x03com\x00\x00\x01\x00\x01")      // question
	for range 4090 {
		body.WriteString("\xc0\x0c\x00\x01\x00\x01\x00\x00\x00\x78\x00\x04\x01\x02\x03\x04")
	}
	body.WriteString("\xc0\x0c\x00\x10\x00\x01\x00\x00\x00\x78\x00\x35") // TXT, rdlength 53
	body.WriteString("\x34" + string(make([]byte, 52)))                  // one 52-byte string
	if body.Len() != 65536 {
		t.Fatalf("body is %d bytes, want 65536", body.Len())
	}
	req := httptest.NewRequest(http.MethodPost, "/dns-query", &body)
	rw := httptest.NewRecorder()
	s.ServeDoH(rw, req, netip.MustParseAddr("198.51.100.7"))
	if rw.Code != http.StatusBadRequest {
		t.Fatalf("status %d, want 400 for a body cut at the 65535 limit", rw.Code)
	}
}
