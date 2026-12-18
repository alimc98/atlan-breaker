package panel

import (
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"testing"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

// authDB opens a fresh database with one admin and, when asked, the API enabled.
func authDB(t *testing.T, api bool) *store.DB {
	t.Helper()
	db, err := store.Open(filepath.Join(t.TempDir(), "auth.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { db.Close() })
	if err := db.SetAdmin("admin", "pw1234567890"); err != nil {
		t.Fatal(err)
	}
	if api {
		if err := db.PutJSON(config.KeyAPI, config.API{Enabled: true}); err != nil {
			t.Fatal(err)
		}
	}
	return db
}

// okHandler answers 200 and records the admin id it saw.
func okHandler(got *int64) http.HandlerFunc {
	return func(rw http.ResponseWriter, r *http.Request) {
		id := adminID(r)
		if got != nil {
			*got = id
		}
		rw.WriteHeader(http.StatusOK)
	}
}

// sessionCookieReq sends one request with the session cookie set.
func sessionCookieReq(token, method string) *http.Request {
	req := httptest.NewRequest(method, "/api/x", nil)
	if token != "" {
		req.AddCookie(&http.Cookie{Name: sessionCookie, Value: token})
	}
	return req
}

func TestAuthedNeedsACredential(t *testing.T) {
	db := authDB(t, false)
	w := &webServer{p: &Panel{DB: db}}
	rec := httptest.NewRecorder()
	w.authed(okHandler(nil))(rec, httptest.NewRequest(http.MethodGet, "/api/x", nil))
	if rec.Code != http.StatusUnauthorized {
		t.Fatalf("status %d, want 401 without a session", rec.Code)
	}
}

func TestAuthedSessionCookie(t *testing.T) {
	db := authDB(t, false)
	a, err := db.FirstAdmin()
	if err != nil {
		t.Fatal(err)
	}
	tok, err := db.NewSession(a.ID, "198.51.100.7", 3600)
	if err != nil {
		t.Fatal(err)
	}
	w := &webServer{p: &Panel{DB: db}}
	var got int64
	rec := httptest.NewRecorder()
	w.authed(okHandler(&got))(rec, sessionCookieReq(tok, http.MethodGet))
	if rec.Code != http.StatusOK {
		t.Fatalf("status %d, want 200 with a valid session", rec.Code)
	}
	if got != a.ID {
		t.Fatalf("adminID %d, want %d", got, a.ID)
	}
	// an unknown token is signed out
	rec = httptest.NewRecorder()
	w.authed(okHandler(nil))(rec, sessionCookieReq("nope", http.MethodGet))
	if rec.Code != http.StatusUnauthorized {
		t.Fatalf("status %d, want 401 for an unknown session", rec.Code)
	}
}

func TestAuthedSessionCSRF(t *testing.T) {
	db := authDB(t, false)
	a, _ := db.FirstAdmin()
	tok, err := db.NewSession(a.ID, "198.51.100.7", 3600)
	if err != nil {
		t.Fatal(err)
	}
	w := &webServer{p: &Panel{DB: db}}
	// a change without the header is refused
	rec := httptest.NewRecorder()
	w.authed(okHandler(nil))(rec, sessionCookieReq(tok, http.MethodPost))
	if rec.Code != http.StatusForbidden {
		t.Fatalf("status %d, want 403 without the header", rec.Code)
	}
	// with the header the change goes through
	req := sessionCookieReq(tok, http.MethodPost)
	req.Header.Set("X-DNS-UI", "1")
	rec = httptest.NewRecorder()
	w.authed(okHandler(nil))(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("status %d, want 200 with the header", rec.Code)
	}
	// GET is read-only: no header needed
	rec = httptest.NewRecorder()
	w.authed(okHandler(nil))(rec, sessionCookieReq(tok, http.MethodGet))
	if rec.Code != http.StatusOK {
		t.Fatalf("status %d, want 200 for a GET", rec.Code)
	}
}

func TestAuthedBearerDisabled(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "apioff.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err := db.SetAdmin("admin", "pw1234567890"); err != nil {
		t.Fatal(err)
	}
	// the API is on by default; this store turns it off
	if err := db.PutJSON(config.KeyAPI, config.API{Enabled: false}); err != nil {
		t.Fatal(err)
	}
	w := &webServer{p: &Panel{DB: db}}
	rec := httptest.NewRecorder()
	w.authed(okHandler(nil))(rec, bearerReq("203.0.113.9:1234", "wrong"))
	if rec.Code != http.StatusForbidden {
		t.Fatalf("status %d, want 403 with the API off", rec.Code)
	}
}

func TestAuthedBearerValid(t *testing.T) {
	db := authDB(t, true)
	_, secret, err := db.NewToken("ci", 0)
	if err != nil {
		t.Fatal(err)
	}
	w := &webServer{p: &Panel{DB: db}}
	var got int64
	rec := httptest.NewRecorder()
	w.authed(okHandler(&got))(rec, bearerReq("203.0.113.9:1234", secret))
	if rec.Code != http.StatusOK {
		t.Fatalf("status %d, want 200 with a valid token", rec.Code)
	}
	a, _ := db.FirstAdmin()
	if got != a.ID {
		t.Fatalf("adminID %d, want %d", got, a.ID)
	}
}

func TestAuthedBearerExpired(t *testing.T) {
	db := authDB(t, true)
	_, secret, err := db.NewToken("gone", time.Now().Unix()-60)
	if err != nil {
		t.Fatal(err)
	}
	w := &webServer{p: &Panel{DB: db}}
	rec := httptest.NewRecorder()
	w.authed(okHandler(nil))(rec, bearerReq("203.0.113.9:1234", secret))
	if rec.Code != http.StatusUnauthorized {
		t.Fatalf("status %d, want 401 for an expired token", rec.Code)
	}
}

func TestAuthedBearerWrongPrefix(t *testing.T) {
	db := authDB(t, true)
	// a token whose hash is in the table but which lacks the prefix is refused
	_, secret, err := db.NewToken("t", 0)
	if err != nil {
		t.Fatal(err)
	}
	withoutPrefix := secret[len(store.TokenPrefix):]
	w := &webServer{p: &Panel{DB: db}}
	rec := httptest.NewRecorder()
	w.authed(okHandler(nil))(rec, bearerReq("203.0.113.9:1234", withoutPrefix))
	if rec.Code != http.StatusUnauthorized {
		t.Fatalf("status %d, want 401 without the prefix", rec.Code)
	}
}

func TestAuthedBearerNoAdmin(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "noadmin.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err := db.PutJSON(config.KeyAPI, config.API{Enabled: true}); err != nil {
		t.Fatal(err)
	}
	_, secret, err := db.NewToken("t", 0)
	if err != nil {
		t.Fatal(err)
	}
	w := &webServer{p: &Panel{DB: db}}
	rec := httptest.NewRecorder()
	w.authed(okHandler(nil))(rec, bearerReq("203.0.113.9:1234", secret))
	if rec.Code != http.StatusInternalServerError {
		t.Fatalf("status %d, want 500 with no admin row", rec.Code)
	}
}

// TestAuthedBearerLimited is covered by TestAuthedLimitsBearerAttempts in
// api_token_limit_test.go: maxTries failed tokens from one address get 429.
