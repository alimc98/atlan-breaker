package panel

import (
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"path/filepath"
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

// TestRotateTokenInvalidatesOldLink rotates a client's token through the handler and
// checks that the old link stops resolving and the new one comes back.
func TestRotateTokenInvalidatesOldLink(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "rotate.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	if err := db.SaveClient(&store.Client{Name: "Office", DDNS: "A"}); err != nil {
		t.Fatal(err)
	}
	w := &webServer{p: &Panel{DB: db}}

	req := httptest.NewRequest(http.MethodPost, "/api/v1/clients/1/rotate-token", nil)
	req.SetPathValue("id", "1")
	rec := httptest.NewRecorder()
	w.rotateToken(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("status %d, want 200: %s", rec.Code, rec.Body.String())
	}

	if _, err := db.ClientByDDNS("A"); err == nil {
		t.Fatal("the old token still resolves")
	}
	c, err := db.Client(1)
	if err != nil {
		t.Fatal(err)
	}
	if c.DDNS == "" || len(c.DDNS) != 24 {
		t.Fatalf("new token %q, want a 24-character one", c.DDNS)
	}
	if got, err := db.ClientByDDNS(c.DDNS); err != nil || got.ID != 1 {
		t.Fatalf("the new token does not resolve to the client: err %v, id %d", err, got.ID)
	}

	var out clientOut
	if err := json.Unmarshal(rec.Body.Bytes(), &out); err != nil {
		t.Fatal(err)
	}
	if out.DDNSURL == "" || out.PortalURL == "" {
		t.Fatalf("answer without links: %s", rec.Body.String())
	}
}
