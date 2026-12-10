package panel

import (
	"net/http"
	"strings"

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
