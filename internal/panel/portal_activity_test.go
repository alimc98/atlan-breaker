package panel

import (
	"path/filepath"
	"strings"
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

// The names here are chosen so an unescaped LIKE pattern would bleed across
// clients: a_b matches "aab", 50%off matches "150 ... offline".
func TestRecentActivityEscapesClientName(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "acts.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	for _, e := range []store.AuditEntry{
		{Event: "ali-event", Details: "client Ali logged in, 150 notes offline"},
		{Event: "ab-event", Details: "client a_b logged in"},
		{Event: "pct-event", Details: "client 50%off logged in"},
	} {
		db.Audit(e)
	}

	for _, tc := range []struct {
		name    string
		want    string
		notWant []string
	}{
		{"Ali", "ali-event", []string{"ab-event", "pct-event"}},
		{"a_b", "ab-event", []string{"ali-event", "pct-event"}},
		{"50%off", "pct-event", []string{"ali-event", "ab-event"}},
	} {
		got := recentActivity(db, &store.Client{Name: tc.name})
		if !strings.Contains(got, tc.want) {
			t.Errorf("%s: own activity missing: %s", tc.name, got)
		}
		for _, n := range tc.notWant {
			if strings.Contains(got, n) {
				t.Errorf("%s: sees another client's event %q: %s", tc.name, n, got)
			}
		}
	}
}
