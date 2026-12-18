package dnssrv

import (
	"net/http"
	"net/http/httptest"
	"net/netip"
	"testing"
)

// TestDoHGateFull: when the inflight limit is used up, DoH answers 503 like the
// UDP/TCP path drops, and a freed slot lets the next query through.
func TestDoHGateFull(t *testing.T) {
	s := dohServer(t)
	s.inflight = make(chan struct{}, 1)
	s.inflight <- struct{}{}
	req := httptest.NewRequest(http.MethodGet, "/dns-query?dns="+base64URL(t, dohQuery(t)), nil)
	rw := httptest.NewRecorder()
	s.ServeDoH(rw, req, netip.MustParseAddr("198.51.100.7"))
	if rw.Code != http.StatusServiceUnavailable {
		t.Fatalf("status %d, want 503 while the gate is full", rw.Code)
	}
	<-s.inflight
	rw = httptest.NewRecorder()
	s.ServeDoH(rw, req, netip.MustParseAddr("198.51.100.7"))
	if rw.Code != http.StatusOK {
		t.Fatalf("status %d, want 200 once a slot is free", rw.Code)
	}
}

// TestDoHGateRelease: the slot is returned after the reply, so a follow-up
// query is not refused.
func TestDoHGateRelease(t *testing.T) {
	s := dohServer(t)
	s.inflight = make(chan struct{}, 1)
	req := httptest.NewRequest(http.MethodGet, "/dns-query?dns="+base64URL(t, dohQuery(t)), nil)
	for i := range 2 {
		rw := httptest.NewRecorder()
		s.ServeDoH(rw, req, netip.MustParseAddr("198.51.100.7"))
		if rw.Code != http.StatusOK {
			t.Fatalf("query %d: status %d, want 200", i+1, rw.Code)
		}
	}
	select {
	case s.inflight <- struct{}{}:
	default:
		t.Fatal("the DoH reply did not release its inflight slot")
	}
}
