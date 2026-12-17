package panel

import (
	"context"
	"net"
	"net/http"
	"strings"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/learn"
)

// learnedItem is one proposal with what the probe last saw for it ("sanction (403/451)",
// "cut from here (TLS mismatch)", ...), empty when the name has not been probed yet.
type learnedItem struct {
	learn.Suggestion
	Probe string `json:"probe"`
}

// learnedList answers the domains the passive learner proposes. Nothing is added to a group
// until the admin accepts one.
func (w *webServer) learnedList(rw http.ResponseWriter, r *http.Request) {
	if w.p.learner == nil {
		writeJSON(rw, []any{})
		return
	}
	sugs := w.p.learner.Suggestions()
	out := make([]learnedItem, 0, len(sugs))
	for _, s := range sugs {
		out = append(out, learnedItem{Suggestion: s, Probe: w.p.probeLabel(s.Name)})
	}
	writeJSON(rw, out)
}

type learnedReq struct {
	Name string `json:"name"`
}

// learnedAccept adds a proposed domain to the group it was learned for.
func (w *webServer) learnedAccept(rw http.ResponseWriter, r *http.Request) {
	var req learnedReq
	if err := readJSON(r, &req); err != nil {
		writeErr(rw, 400, err.Error())
		return
	}
	name := strings.ToLower(strings.TrimSpace(req.Name))
	if w.p.learner == nil || name == "" {
		writeErr(rw, 404, "no such suggestion")
		return
	}
	var gid int64
	found := false
	for _, s := range w.p.learner.Suggestions() {
		if s.Name == name {
			gid, found = s.GroupID, true
			break
		}
	}
	if !found {
		writeErr(rw, 404, "no such suggestion")
		return
	}
	if gid == 0 {
		// a repeated name with no group before it: file it the way the probe would, into the
		// learned group of the fallback relay (or the Layer 4 group the admin picked)
		src, err := w.p.fallbackGroupFor()
		if err != nil {
			writeErr(rw, 400, err.Error())
			return
		}
		g, err := w.p.fileLearned(src, name)
		if err != nil {
			writeErr(rw, 400, err.Error())
			return
		}
		w.p.Rebuild()
		w.audit(r, "change", "DNS learned domain added", name+" to "+g.Name, "saved")
		writeJSON(rw, g)
		return
	}
	g, err := w.p.DB.Group(gid)
	if err != nil {
		writeErr(rw, 404, "the group of this suggestion no longer exists")
		return
	}
	already := false
	for _, d := range g.Domains {
		if strings.EqualFold(strings.TrimSpace(d), name) {
			already = true
			break
		}
	}
	if !already {
		g.Domains = append(g.Domains, name)
	}
	if err := w.p.validateGroup(g); err != nil {
		writeErr(rw, 400, err.Error())
		return
	}
	if err := w.p.DB.SaveGroup(g); err != nil {
		writeErr(rw, 500, err.Error())
		return
	}
	w.p.learner.Accept(name)
	w.p.Rebuild()
	w.audit(r, "change", "DNS learned domain added", name+" to "+g.Name, "saved")
	writeJSON(rw, g)
}

// nameTest is the answer to GET /dns/test: what each step of the path sees for one name.
type nameTest struct {
	Name   string   `json:"name"`
	DNS    []string `json:"dns"`             // the panel's own resolver, the answer a client gets here
	DoH    string   `json:"doh"`             // the real address, read through the outbound
	Direct string   `json:"direct"`          // the probe from this server, as the list shows it
	Relay  string   `json:"relay"`           // ok, or what failed on the way through the relay
	Group  string   `json:"group,omitempty"` // the group that covers the name
}

// learnTest reaches a name from this server step by step: plain DNS, DNS over HTTPS through the
// outbound, the sanction probe, and a TLS handshake through the outbound as a relayed client
// does. It shows why a name on the list does or does not open.
func (w *webServer) learnTest(rw http.ResponseWriter, r *http.Request) {
	name := strings.ToLower(strings.TrimSpace(r.URL.Query().Get("name")))
	if name == "" || len(name) > 253 || strings.ContainsAny(name, " /\\@:") || !strings.Contains(name, ".") {
		writeErr(rw, 400, "enter a domain, like www.example.com")
		return
	}
	out := nameTest{Name: name, DNS: []string{}}
	ctx, cancel := context.WithTimeout(r.Context(), 10*time.Second)
	if addrs, err := net.DefaultResolver.LookupHost(ctx, name); err == nil {
		out.DNS = addrs
	}
	cancel()
	if groups, err := w.p.DB.Groups(); err == nil {
		for _, g := range groups {
			for _, d := range g.Domains {
				d = strings.ToLower(strings.TrimSpace(d))
				if d == name || (strings.HasPrefix(d, "*.") && strings.HasSuffix(name, d[1:])) {
					out.Group = g.Name
					break
				}
			}
			if out.Group != "" {
				break
			}
		}
	}
	dial := w.p.egressDial()
	if ips, err := dohLookupThrough(dial, name); err == nil && len(ips) > 0 {
		out.DoH = ips[0].String()
	} else if err != nil {
		out.DoH = "failed: " + err.Error()
	}
	// the probe takes up to 12 seconds on its own; the relay check runs beside it
	tctx, tcancel := context.WithTimeout(r.Context(), 25*time.Second)
	defer tcancel()
	errCh := make(chan error, 1)
	go func() { errCh <- reachThrough(tctx, dial, name) }()
	out.Direct = probeDirect(name).String()
	if err := <-errCh; err != nil {
		out.Relay = err.Error()
	} else {
		out.Relay = "ok"
	}
	writeJSON(rw, out)
}

// learnedReject drops a proposed domain for good.
func (w *webServer) learnedReject(rw http.ResponseWriter, r *http.Request) {
	var req learnedReq
	if err := readJSON(r, &req); err != nil {
		writeErr(rw, 400, err.Error())
		return
	}
	name := strings.ToLower(strings.TrimSpace(req.Name))
	if w.p.learner == nil || name == "" {
		writeErr(rw, 404, "no such suggestion")
		return
	}
	w.p.rejectName(name)
	w.audit(r, "change", "DNS learned domain rejected", name, "saved")
	writeJSON(rw, map[string]bool{"ok": true})
}
