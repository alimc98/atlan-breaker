package panel

import (
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

// bearerReq makes one API request from a fixed public address.
func bearerReq(addr, token string) *http.Request {
	req := httptest.NewRequest(http.MethodGet, "/api/x", nil)
	req.RemoteAddr = addr
	if token != "" {
		req.Header.Set("Authorization", "Bearer "+token)
	}
	return req
}

func TestAuthedLimitsBearerAttempts(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "token.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	w := &webServer{p: &Panel{DB: db}}
	h := w.authed(func(rw http.ResponseWriter, r *http.Request) { rw.WriteHeader(http.StatusOK) })

	req := bearerReq("203.0.113.9:1234", "wrong")
	for i := 0; i < maxTries; i++ {
		rec := httptest.NewRecorder()
		h(rec, req)
		if rec.Code != http.StatusUnauthorized {
			t.Fatalf("attempt %d: status %d, want 401", i+1, rec.Code)
		}
	}
	rec := httptest.NewRecorder()
	h(rec, req)
	if rec.Code != http.StatusTooManyRequests {
		t.Fatalf("after %d failed attempts: status %d, want 429", maxTries, rec.Code)
	}
}

func TestAuthedClearsTriesOnTokenSuccess(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "token2.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err := db.SetAdmin("admin", "pw1234567890"); err != nil {
		t.Fatal(err)
	}
	_, secret, err := db.NewToken("test", 0)
	if err != nil {
		t.Fatal(err)
	}
	w := &webServer{p: &Panel{DB: db}}
	h := w.authed(func(rw http.ResponseWriter, r *http.Request) { rw.WriteHeader(http.StatusOK) })

	rec := httptest.NewRecorder()
	h(rec, bearerReq("203.0.113.10:1234", "wrong"))
	if rec.Code != http.StatusUnauthorized {
		t.Fatalf("wrong token: status %d, want 401", rec.Code)
	}
	rec = httptest.NewRecorder()
	h(rec, bearerReq("203.0.113.10:1234", secret))
	if rec.Code != http.StatusOK {
		t.Fatalf("valid token: status %d, want 200", rec.Code)
	}
	if _, ok := w.try(tryKey(clientIP(bearerReq("203.0.113.10:1234", "")))); !ok {
		t.Fatal("the address is still blocked after a successful token use")
	}
}
