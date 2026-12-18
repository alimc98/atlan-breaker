package panel

import (
	"encoding/json"
	"strconv"
	"testing"
	"time"
)

// TestLearnBookRoundTrip: the probe bookkeeping saved by one panel comes back with a fresh panel
// over the same database, and a recheck entry older than learnHold is dropped at load.
func TestLearnBookRoundTrip(t *testing.T) {
	p, db, _ := seedLearnPanel(t)
	at := time.Now().Add(-time.Minute)
	p.setSeen("ai.example.com", probeGeo)
	p.probeFails("cdn.example.net")
	p.probeFails("cdn.example.net")
	p.probeMu.Lock()
	p.recheck = map[string]recheckState{
		"ai.example.com":    {at: at, opens: 1},
		"stale.example.com": {at: at.Add(-2 * learnHold), opens: 1},
	}
	p.probeMu.Unlock()
	p.saveLearnBook()

	// a quiet tick saves nothing: the saved blob is left alone when nothing changed
	p.DB.PutJSON(keyLearnBook, learnBook{Fails: map[string]int{"marker": 9}})
	p.saveLearnBook()
	var quiet learnBook
	if err := db.GetJSON(keyLearnBook, &quiet); err != nil {
		t.Fatal(err)
	}
	if quiet.Fails["marker"] != 9 {
		t.Errorf("a quiet tick must not rewrite the book: %+v", quiet)
	}
	// put the real book back: the skip check above overwrote it
	p.probeMu.Lock()
	p.bookDirty = true
	p.probeMu.Unlock()
	p.saveLearnBook()

	// a fresh panel over the same database reads the saved book back
	fresh := &Panel{DB: db, Geo: p.Geo, Log: testLogger(), learner: p.learner}
	fresh.loadLearnBook()
	fresh.probeMu.Lock()
	defer fresh.probeMu.Unlock()
	if got := fresh.probeSeen["ai.example.com"]; got != probeGeo {
		t.Errorf("probeSeen came back as %v, want probeGeo", got)
	}
	if got := fresh.probeCount["cdn.example.net"]; got != 2 {
		t.Errorf("probeCount came back as %d, want 2", got)
	}
	st, ok := fresh.recheck["ai.example.com"]
	if !ok || st.opens != 1 || st.at.Sub(at).Abs() > time.Second {
		t.Errorf("recheck came back as %+v (ok=%v), want opens=1 at %v", st, ok, at)
	}
	if _, ok := fresh.recheck["stale.example.com"]; ok {
		t.Error("a recheck entry older than learnHold must be dropped at load")
	}
}

// TestLearnBookBounded: a probeSeen map past the setSeen truncation limit still saves and loads,
// and the saved blob stays under 1 MB at that limit.
func TestLearnBookBounded(t *testing.T) {
	p, db, _ := seedLearnPanel(t)
	p.probeMu.Lock()
	p.probeSeen = make(map[string]probeResult, 12000)
	for i := 0; i < 12000; i++ {
		p.probeSeen["n"+strconv.Itoa(i)+".example.com"] = probeFilter
	}
	p.bookDirty = true
	p.probeMu.Unlock()
	p.saveLearnBook()

	fresh := &Panel{DB: db, Geo: p.Geo, Log: testLogger(), learner: p.learner}
	fresh.loadLearnBook()
	fresh.probeMu.Lock()
	n := len(fresh.probeSeen)
	fresh.probeMu.Unlock()
	if n != 12000 {
		t.Errorf("loaded %d seen entries, want 12000", n)
	}
	// rebuild the blob the save path would write and keep it within reach of 1 MB
	fresh.probeMu.Lock()
	book := learnBook{Seen: make(map[string]string, len(fresh.probeSeen))}
	for name, r := range fresh.probeSeen {
		book.Seen[name] = r.String()
	}
	fresh.probeMu.Unlock()
	blob, err := json.Marshal(book)
	if err != nil {
		t.Fatal(err)
	}
	if len(blob) > 1<<20 {
		t.Errorf("learn book blob is %d bytes, want under 1 MB", len(blob))
	}
}
