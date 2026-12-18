package panel

import (
	"fmt"
	"io"
	"log/slog"
	"path/filepath"
	"testing"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

// TestResetsPrunePublicUsage pins the prune that already lives in resets()
// (usage.go): rows older than the month two months back are deleted, so the
// table keeps roughly the current and the two previous months.
func TestResetsPrunePublicUsage(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "prune.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	p := &Panel{DB: db, Log: slog.New(slog.NewTextHandler(io.Discard, nil))}
	now := time.Now()
	for k := 4; k >= 0; k-- { // four months back .. current month
		ip := fmt.Sprintf("203.0.113.%d", k+1)
		if _, err := db.W.Exec(`INSERT INTO public_usage(ip,period,bytes) VALUES(?,?,?)`, ip, period(now.AddDate(0, -k, 0)), 1); err != nil {
			t.Fatal(err)
		}
	}
	newUsageTracker(p).resets()
	rows, err := db.R.Query(`SELECT DISTINCT period FROM public_usage`)
	if err != nil {
		t.Fatal(err)
	}
	defer rows.Close()
	kept := map[string]bool{}
	for rows.Next() {
		var m string
		if err := rows.Scan(&m); err != nil {
			t.Fatal(err)
		}
		kept[m] = true
	}
	if err := rows.Err(); err != nil {
		t.Fatal(err)
	}
	for k := 0; k <= 2; k++ {
		if !kept[period(now.AddDate(0, -k, 0))] {
			t.Errorf("month -%d was pruned, want it kept", k)
		}
	}
	for k := 3; k <= 4; k++ {
		if kept[period(now.AddDate(0, -k, 0))] {
			t.Errorf("month -%d survived the prune, want it deleted", k)
		}
	}
	if len(kept) != 3 {
		t.Errorf("%d months left, want exactly 3", len(kept))
	}
}
