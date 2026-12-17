package panel

import (
	"path/filepath"
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

// TestFilesHereSinkhole: a name that resolves to the Iran filter's sinkhole (10.10.34.x) is how
// Iran cuts ordinary filtered sites too (social networks and the like), so a sinkhole alone is
// not proof of a sanction: it is filed only for a known sanctioned service, exactly like a plain
// reset or TLS mismatch on a Layer 7 group. A sanction page is proof on its own, and a Layer 4
// filter cut still files on its own.
func TestFilesHereSinkhole(t *testing.T) {
	db, err := store.Open(filepath.Join(t.TempDir(), "dns-ui.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	p := &Panel{DB: db}

	cases := []struct {
		res   probeResult
		layer string
		name  string
		want  bool
	}{
		{probeSinkhole, "L7", "www.youtube.com", false},
		{probeSinkhole, "L7", "instagram.com", false},
		{probeSinkhole, "L7", "binance.com", true},
		{probeSinkhole, "L7", "www.binance.com", true},
		{probeSinkhole, "L4", "some-game.example.net", false},
		{probeSinkhole, "L4", "binance.com", true},
		{probeGeo, "L7", "example.com", true},
		{probeFilter, "L7", "www.youtube.com", false},
		{probeFilter, "L7", "binance.com", true},
		{probeFilter, "L4", "some-game.example.net", true},
		{probeProtocol, "L7", "www.youtube.com", false},
		{probeProtocol, "L4", "some-game.example.net", false},
		{probeOpen, "L7", "example.com", false},
		{probeOpen, "L4", "some-game.example.net", false},
		{probeNoName, "L7", "gone.example.com", false},
		{probeBot, "L7", "example.com", false},
	}
	for _, c := range cases {
		if got := p.filesHere(c.res, c.layer, c.name); got != c.want {
			t.Errorf("filesHere(%v, %q, %q) = %v, want %v", c.res, c.layer, c.name, got, c.want)
		}
	}
	if !blockedFromHere(probeSinkhole) {
		t.Error("probeSinkhole must count as blocked from here")
	}
	if got := probeSinkhole.String(); got == "" {
		t.Error("probeSinkhole needs a list label")
	}
}

// TestSinkholedInProbeReplies: the filter's own answers are recognized, and a mix of a real
// address with a sinkhole address is not treated as sinkholed (the real one can still answer).
func TestSinkholedInProbeReplies(t *testing.T) {
	if !sinkholed([]string{"10.10.34.35"}) {
		t.Error("10.10.34.35 must be a sinkhole answer")
	}
	if !sinkholed([]string{"10.10.34.43", "10.10.34.36"}) {
		t.Error("all-sinkhole answers must be sinkholed")
	}
	if sinkholed([]string{"93.184.215.14"}) {
		t.Error("a real address must not be sinkholed")
	}
	if sinkholed([]string{"10.10.34.35", "93.184.215.14"}) {
		t.Error("a real address beside a sinkhole must not be sinkholed")
	}
	// A name that resolves to the filter's IPv4 and IPv6 sinkhole answers together is sinkholed
	// too (see TestSinkholedIPv6 in learn_detect_test.go).
	if sinkholed(nil) {
		t.Error("an empty answer is not a sinkhole")
	}
}
