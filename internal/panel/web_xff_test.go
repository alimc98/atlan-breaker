package panel

import (
	"net/http"
	"net/http/httptest"
	"net/netip"
	"testing"
)

// xffRequest makes a loopback request as if it came through nginx on the panel host.
func xffRequest() *http.Request {
	req := httptest.NewRequest(http.MethodGet, "/", nil)
	req.RemoteAddr = "127.0.0.1:1234"
	return req
}

func TestClientIPTakesLastXFFHop(t *testing.T) {
	req := xffRequest()
	// nginx appends the real client last; the first hop is client-chosen and worthless
	req.Header.Set("X-Forwarded-For", "1.2.3.4, 5.6.7.8")
	if got := clientIP(req); got != netip.MustParseAddr("5.6.7.8") {
		t.Fatalf("got %s, want the last hop 5.6.7.8", got)
	}
}

func TestClientIPPrefersXRealIP(t *testing.T) {
	req := xffRequest()
	req.Header.Set("X-Real-IP", "9.9.9.9")
	req.Header.Set("X-Forwarded-For", "1.2.3.4, 5.6.7.8")
	if got := clientIP(req); got != netip.MustParseAddr("9.9.9.9") {
		t.Fatalf("got %s, want X-Real-IP 9.9.9.9", got)
	}
}

func TestClientIPFallsBackOnPrivateLastHop(t *testing.T) {
	req := xffRequest()
	req.Header.Set("X-Forwarded-For", "1.2.3.4, 192.168.1.7")
	// a private last hop is not a client address: keep the connection address
	if got := clientIP(req); got != netip.MustParseAddr("127.0.0.1") {
		t.Fatalf("got %s, want the loopback fallback", got)
	}
}
