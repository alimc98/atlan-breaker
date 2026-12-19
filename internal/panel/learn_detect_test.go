package panel

import (
	"io"
	"log/slog"
	"net/http"
	"path/filepath"
	"testing"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/geo"
	"github.com/Sir-MmD/dns-ui/internal/learn"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

func testLogger() *slog.Logger { return slog.New(slog.NewTextHandler(io.Discard, nil)) }

// headerOf builds a minimal header for a classify403 case: the keys botCheck reads.
func headerOf(key, value string) http.Header {
	h := http.Header{}
	h.Set(key, value)
	return h
}

// TestSinkholedIPv6: the filter answers AAAA 2001:4188:2:600:10:10:34:xx beside the IPv4 10.10.34.x
// sinkhole, so a name with both answers is sinkholed; a real address beside them is not.
func TestSinkholedIPv6(t *testing.T) {
	if !sinkholed([]string{"10.10.34.34", "2001:4188:2:600:10:10:34:34"}) {
		t.Error("IPv4 and IPv6 sinkhole answers together must be sinkholed")
	}
	if !sinkholed([]string{"10.10.34.35", "2001:4188:2:600:10:10:34:35"}) {
		t.Error("10.10.34.35 with its AAAA twin must be sinkholed")
	}
	if sinkholed([]string{"10.10.34.35", "2606:2800:220:1:248:1893:25c8:1946"}) {
		t.Error("a real IPv6 address beside a sinkhole must not be sinkholed")
	}
	if sinkholed([]string{"10.10.34.35", "2001:4188:2:600:10:10:34:35", "93.184.215.14"}) {
		t.Error("a real IPv4 address beside sinkhole answers must not be sinkholed")
	}
	if sinkholed(nil) {
		t.Error("no addresses is not a sinkhole answer")
	}
}

// TestClassify403: a 403 is filed only when it is a real answer from the site's own server — a
// sanction notice proves the refusal is legal, and a plain refusal with no bot-check markers is
// a real site answer too. A challenge or a WAF refusal stays out, whatever the status code says.
func TestClassify403(t *testing.T) {
	lemma := headerOf("server", "awselb/2.0")
	cases := []struct {
		name string
		body string
		want probeResult
	}{
		// sanction notice: proof on its own, filed
		{"sanction page", `<title>Attention Required! | Cloudflare</title> Please enable cookies. Sorry, you have been blocked You are unable to access okx.com`, probeGeo},
		// bot challenge: not a country refusal, stays out
		{"just a moment", `<title>Just a moment...</title> Enable JavaScript and cookies to continue`, probeBot},
		{"attention required", `<title>Attention Required! | Cloudflare</title> Please enable cookies.`, probeBot},
		{"cf-ray body", `cf-ray: 8a3b4c5d6e7f8a9b-FRA Please enable cookies`, probeBot},
		// a plain refusal from the site's own server: a real answer, filed
		{"plain AWS refusal", `<html><head><title>403 Forbidden</title></head><body><h1>403 Forbidden</h1></body></html>`, probeGeo},
		{"plain Varnish refusal", `403 Forbidden Error 403 Forbidden Forbidden Error 54113 Details: cache-fra-eddf8230109-FRA Varnish cache server`, probeGeo},
		{"empty body", ``, probeGeo},
	}
	for _, c := range cases {
		if got := classify403([]byte(c.body), lemma); got != c.want {
			t.Errorf("classify403(%q) = %v, want %v", c.name, got, c.want)
		}
	}
	// headers: a cf-ray header or a Cloudflare server line is a challenge; an AWS server line is not
	if got := classify403([]byte(`<html><body>Forbidden</body></html>`), headerOf("cf-ray", "abc-FRA")); got != probeBot {
		t.Errorf("cf-ray header: classify403 = %v, want probeBot", got)
	}
	if got := classify403([]byte(`<html><body>Forbidden</body></html>`), headerOf("server", "cloudflare")); got != probeBot {
		t.Errorf("cloudflare server: classify403 = %v, want probeBot", got)
	}
	if got := classify403([]byte(`<html><body>Forbidden</body></html>`), headerOf("server", "awselb/2.0")); got != probeGeo {
		t.Errorf("awselb server: classify403 = %v, want probeGeo", got)
	}
}

// TestSanctionNoticeRealPages: pages the large CDNs and platforms serve to a refused country
// count as sanction notices; bot challenges and plain cookie pages do not.
func TestSanctionNoticeRealPages(t *testing.T) {
	yes := []string{
		`<title>Attention Required! | Cloudflare</title> Please enable cookies. Sorry, you have been blocked You are unable to access okx.com`,
		`<title>kraken.com | 403 Forbidden</title> error code: 1009`,
		`ERROR: The request could not be satisfied 403 ERROR The Amazon CloudFront distribution is configured to block access from your country.`,
		`{"error":{"code":"unsupported_country_region_territory","message":"Country, region, or territory not supported","param":null,"type":"request_forbidden"}}`,
	}
	for _, body := range yes {
		if !sanctionNotice([]byte(body)) {
			t.Errorf("sanction notice not recognized: %s", body)
		}
	}
	no := []string{
		`<title>Just a moment...</title> Enable JavaScript and cookies to continue`,
		`<title>Attention Required! | Cloudflare</title> Please enable cookies.`,
		`403 Forbidden Error 403 Forbidden Forbidden Error 54113 Details: cache-fra-eddf8230109-FRA Varnish cache server`,
		`<html><body>Welcome to example.com</body></html>`,
	}
	for _, body := range no {
		if sanctionNotice([]byte(body)) {
			t.Errorf("bot page or normal page treated as a sanction notice: %s", body)
		}
	}
}

// seedLearnPanel builds a panel backed by a fresh database with a local node, two exit nodes, an
// L7 relay group ("Ai", the fallback) and an L4 group ("Games", one pool IP).
func seedLearnPanel(t *testing.T) (*Panel, *store.DB, *store.Group) {
	t.Helper()
	db, err := store.Open(filepath.Join(t.TempDir(), "learn.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { db.Close() })
	local := &store.Node{Name: "This server", Local: true, Enabled: true, L7: true, Addr: "94.184.37.126", OutMode: "vless"}
	usa := &store.Node{Name: "usa", Enabled: true, L7: true, Addr: "192.227.211.124"}
	ro := &store.Node{Name: "romania", Enabled: true, L7: true, L4: true, Addr: "45.13.38.166", Pool: []string{"45.13.38.166"}}
	for _, n := range []*store.Node{local, usa, ro} {
		if err := db.SaveNode(n); err != nil {
			t.Fatal(err)
		}
	}
	relay := &store.Group{Name: "Ai", Enabled: true, Layer: "L7", Position: 4, NodeID: local.ID,
		ExitIDs: []int64{usa.ID, ro.ID}, ExitMode: "rr", Domains: []string{"ai.example.com"}}
	if err := db.SaveGroup(relay); err != nil {
		t.Fatal(err)
	}
	games := &store.Group{Name: "Games", Enabled: true, Layer: "L4", Position: 0, NodeID: ro.ID,
		PoolAuto: false, PoolIP: "45.13.38.166", Domains: []string{"game.example.com"},
		Ports: []store.Port{{Proto: "both", From: 27000, To: 27100}}}
	if err := db.SaveGroup(games); err != nil {
		t.Fatal(err)
	}
	gs, err := geo.Open(t.TempDir(), true)
	if err != nil {
		t.Skip("geo data not available: " + err.Error())
	}
	p := &Panel{DB: db, Geo: gs, Log: testLogger(), learner: learn.New(10*time.Second, 3)}
	return p, db, relay
}

// TestFileLearnedCreatesRelayGroup: a repeated website name filed through an L7 relay gets a
// learned group copying that relay's node and exits; a known sanctioned name goes out this
// server's own outbound instead of the exits.
func TestFileLearnedCreatesRelayGroup(t *testing.T) {
	p, db, relay := seedLearnPanel(t)
	l := p.learner
	t0 := time.Now()
	// A name that is not on the sanction list: it keeps the relay's exits.
	l.ObserveOther("cdn.example.net", "c1", t0)
	l.ObserveOther("cdn.example.net", "c1", t0.Add(time.Second))
	if len(l.Suggestions()) != 1 {
		t.Fatalf("suggestion missing: %+v", l.Suggestions())
	}
	g, err := p.fileLearned(relay, "cdn.example.net")
	if err != nil {
		t.Fatalf("fileLearned: %v", err)
	}
	if g.Name != learnedGroupPrefix+"Ai" {
		t.Errorf("group name = %q", g.Name)
	}
	if g.Layer != "L7" || g.NodeID != relay.NodeID {
		t.Errorf("learned group should keep the relay node: %+v", g)
	}
	if len(g.ExitIDs) != 2 || g.ExitIDs[0] != 2 || g.ExitIDs[1] != 3 {
		t.Errorf("learned group should keep the relay exits: %+v", g.ExitIDs)
	}
	if len(g.Domains) != 1 || g.Domains[0] != "cdn.example.net" {
		t.Errorf("learned domains = %v", g.Domains)
	}
	if len(l.Suggestions()) != 0 {
		t.Error("accepted suggestion was not dropped")
	}
	// Filing again keeps one domain in the same group.
	g2, err := p.fileLearned(relay, "cdn.example.net")
	if err != nil || g2.ID != g.ID || len(g2.Domains) != 1 {
		t.Errorf("second file: %+v, %v", g2, err)
	}
	saved, err := db.Group(g.ID)
	if err != nil || len(saved.Domains) != 1 || saved.Domains[0] != "cdn.example.net" {
		t.Errorf("learned group not saved: %+v, %v", saved, err)
	}

	// A known sanctioned service: the relay exits are refused too, so the learned group uses the
	// local node's managed outbound.
	shecanak := &store.Group{Name: "Shecanak", Enabled: true, Layer: "L7", Position: 2, NodeID: relay.NodeID,
		ExitIDs: []int64{2, 3}, ExitMode: "failover", Domains: []string{"example.com"}}
	if err := db.SaveGroup(shecanak); err != nil {
		t.Fatal(err)
	}
	bs, err := p.fileLearned(shecanak, "binance.com")
	if err != nil {
		t.Fatalf("fileLearned known sanction: %v", err)
	}
	local, err := db.LocalNode()
	if err != nil {
		t.Fatal(err)
	}
	if bs.Name != learnedGroupPrefix+"Shecanak" {
		t.Errorf("known sanction group name = %q", bs.Name)
	}
	if bs.NodeID != local.ID || len(bs.ExitIDs) != 0 {
		t.Errorf("known sanction group should use the local outbound: node=%d exits=%v", bs.NodeID, bs.ExitIDs)
	}
	if len(bs.Domains) != 1 || bs.Domains[0] != "binance.com" {
		t.Errorf("known sanction domains = %v", bs.Domains)
	}
}

// TestLearnStepRepeatedNames: repeated names with a Layer 4 group selected still probe the
// website path first; a sanction page files them through the Layer 7 relay and never asks the
// Layer 4 ports. A bare filter sinkhole is not a sanction: it is filed only for a known
// sanctioned service, whether or not a Layer 4 group is picked. Names that are not website
// blocks keep using the Layer 4 ports, as before.
func TestLearnStepRepeatedNames(t *testing.T) {
	p, db, _ := seedLearnPanel(t)
	games, err := p.DB.Group(mustGroupID(t, db, "Games"))
	if err != nil {
		t.Fatal(err)
	}
	d := config.LoadDNS(db)
	d.LearnL4Group = games.ID
	d.AutoOff = true // keep the step from filing and rebuilding; we only look at the probes
	if err := db.PutJSON(config.KeyDNS, d); err != nil {
		t.Fatal(err)
	}

	oldDirect, oldL4, oldOnline := learnProbeDirect, learnProbeL4, learnOnline
	defer func() { learnProbeDirect, learnProbeL4, learnOnline = oldDirect, oldL4, oldOnline }()
	learnOnline = func() bool { return true }
	l4called := false
	directProbe, l4Probe := probeGeo, probeFilter
	learnProbeDirect = func(string) probeResult { return directProbe }
	learnProbeL4 = func(string, []store.Port) probeResult { l4called = true; return l4Probe }

	t0 := time.Now()
	// A sanctioned website: HTTPS says geo-blocked; the Layer 4 ports are never asked.
	p.learner.ObserveOther("www.okx.com", "c1", t0)
	p.learner.ObserveOther("www.okx.com", "c1", t0.Add(time.Second))
	p.learnStep()
	if l4called {
		t.Error("website was probed on the Layer 4 ports")
	}
	if res, ok := p.lastProbe("www.okx.com"); !ok || res != probeGeo {
		t.Errorf("last probe = %v (%v), want probeGeo", res, ok)
	}
	if len(p.learner.Suggestions()) != 1 {
		t.Errorf("blocked website should stay listed: %+v", p.learner.Suggestions())
	}

	// Not a website block: the Layer 4 ports are asked and their cut is what counts.
	l4called = false
	directProbe, l4Probe = probeOpen, probeFilter
	p.learner.ObserveOther("game.example.org", "c2", t0)
	p.learner.ObserveOther("game.example.org", "c2", t0.Add(time.Second))
	p.learnStep()
	if !l4called {
		t.Error("Layer 4 ports were not asked for a non-website name")
	}
	if res, ok := p.lastProbe("game.example.org"); !ok || res != probeFilter {
		t.Errorf("last probe = %v (%v), want probeFilter", res, ok)
	}

	// No Layer 4 group picked: a repeated name that is only filtered here (not sanctioned, not
	// sinkholed) is held out of the suggestions, as before.
	d = config.LoadDNS(db)
	d.LearnL4Group = 0
	if err := db.PutJSON(config.KeyDNS, d); err != nil {
		t.Fatal(err)
	}
	l4called = false
	directProbe = probeFilter
	p.learner.ObserveOther("plain-filtered.example.org", "c3", t0)
	p.learner.ObserveOther("plain-filtered.example.org", "c3", t0.Add(time.Second))
	p.learnStep()
	if l4called {
		t.Error("Layer 4 ports asked with no Layer 4 group picked")
	}
	for _, s := range p.learner.Suggestions() {
		if s.Name == "plain-filtered.example.org" {
			t.Error("filter-only name should be held, not listed")
		}
	}

	// A bare filter sinkhole (10.10.34.x) is how Iran cuts ordinary filtered sites too, so a
	// name outside the sanction list is held out of the suggestions, not filed or listed.
	directProbe = probeSinkhole
	p.learner.ObserveOther("www.youtube.com", "c4", t0)
	p.learner.ObserveOther("www.youtube.com", "c4", t0.Add(time.Second))
	p.learnStep()
	if res, ok := p.lastProbe("www.youtube.com"); !ok || res != probeSinkhole {
		t.Errorf("last probe = %v (%v), want probeSinkhole", res, ok)
	}
	for _, s := range p.learner.Suggestions() {
		if s.Name == "www.youtube.com" {
			t.Error("sinkholed filtered name should be held, not listed")
		}
	}

	// The same sinkhole answer on a known sanctioned service stays listed for the probe.
	p.learner.ObserveOther("binance.com", "c5", t0)
	p.learner.ObserveOther("binance.com", "c5", t0.Add(time.Second))
	p.learnStep()
	kept := false
	for _, s := range p.learner.Suggestions() {
		kept = kept || s.Name == "binance.com"
	}
	if !kept {
		t.Error("sinkholed known sanctioned name should stay listed")
	}
}

func mustGroupID(t *testing.T, db *store.DB, name string) int64 {
	t.Helper()
	groups, err := db.Groups()
	if err != nil {
		t.Fatal(err)
	}
	for _, g := range groups {
		if g.Name == name {
			return g.ID
		}
	}
	t.Fatalf("group %q not found", name)
	return 0
}
