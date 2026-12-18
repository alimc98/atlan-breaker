package logs

import (
	"io"
	"log/slog"
	"path/filepath"
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

func TestNextIDDistinctIncreasing(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "nextid.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { db.Close() })
	l := New(db, 10, slog.New(slog.NewTextHandler(io.Discard, nil)))

	const ms = int64(1700000000000)
	seen := make(map[int64]bool, 1200)
	prev := int64(-1)
	for i := 0; i < 1200; i++ {
		id := l.NextID(ms)
		if id <= prev {
			t.Fatalf("id %d after %d is not strictly increasing", id, prev)
		}
		if seen[id] {
			t.Fatalf("id %d was issued twice", id)
		}
		seen[id] = true
		prev = id
	}
	// a clock that went backwards must not hand out older ids
	if id := l.NextID(ms - 5000); id <= prev {
		t.Fatalf("id %d after %d is not strictly increasing", id, prev)
	}
}
