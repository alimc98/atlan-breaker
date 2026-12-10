// Package learn finds names that need a relay. Two ways earn a proposal:
//
//  1. A group client asked for a name outside every group just after a group name. A site often
//     loads its CDN, API or image hosts from other names; when only the main name is in a group,
//     the page opens half-way. Several clients must ask it this way.
//  2. A name outside every group, with no group name before it, asked twice. A site that is
//     blocked from here looks exactly like this: a page load asks its name again and again, and
//     one visit is enough. One device cannot tell a blocked site from a slow one, so the panel's
//     probe decides: it files a name that fails from here, and takes a filed name back out once it
//     opens again.
//
// A proposal is only a proposal. Nothing joins a group until the admin accepts it, or the probe
// in the panel files it.
//
// It keeps only counts and recent client keys, in memory. It never writes to disk and a
// suggestion does not say which client asked for it.
package learn

import (
	"net"
	"sort"
	"strings"
	"sync"
	"time"
)

const (
	maxCandidates = 20000
	maxHits       = 50000
	maxSuggest    = 5000 // proposals waiting for the probe; more are dropped until some are probed
	maxHolds      = 20000
	candidateTTL  = 7 * 24 * time.Hour
	maxNameLen    = 253
	maxClients    = 100
)

// repeatAsks is how often a name outside every group must be asked, with no group name before it,
// to be proposed. A page load asks its name twice (IPv4 and IPv6), so one visit is enough.
const repeatAsks = 2

// Suggestion is a name proposed for a group. GroupID is 0 when the name was proposed by
// repetition alone, with no group to attach to.
type Suggestion struct {
	Name    string `json:"name"`
	GroupID int64  `json:"group_id"`
	Clients int    `json:"clients"`
	Since   int64  `json:"since"` // unix ms of the first sighting
	// ViaGroup is true when a group client asked the name right after a group name. False means
	// the name came from repetition: it was asked again and again, with no group name before it.
	ViaGroup bool `json:"via_group"`
	Asks     int  `json:"asks,omitempty"` // queries of this name seen, for a repeated proposal
}

type hit struct {
	gid int64
	at  time.Time
}

type candidate struct {
	gid     int64     // a group to propose for, 0 for none; a later group hit gives it one
	first   time.Time // when it was first seen
	last    time.Time
	queries int                  // every query of this name, with or without a group hit
	clients map[string]time.Time // when each client last asked it
}

// Learner collects candidates. It is safe for concurrent use.
type Learner struct {
	mu         sync.Mutex
	window     time.Duration
	minClients int
	lastPrune  time.Time      // when hits were last pruned, so a full map is not scanned per query
	lastCand   time.Time      // same for candidates
	hits       map[string]hit // client -> its last group hit
	cands      map[string]*candidate
	suggest    map[string]Suggestion
	rejected   map[string]bool
	holds      map[string]time.Time // names the probe checked lately: not proposed before the time
}

// New returns a learner. A name is proposed once minClients different clients asked for it
// within the window after a group name, or it was asked repeatedly with no group name before it.
func New(window time.Duration, minClients int) *Learner {
	l := &Learner{
		hits:     map[string]hit{},
		cands:    map[string]*candidate{},
		suggest:  map[string]Suggestion{},
		rejected: map[string]bool{},
		holds:    map[string]time.Time{},
	}
	l.Configure(window, minClients)
	return l
}

// Configure sets the window and the number of clients. Out-of-range values are clamped.
func (l *Learner) Configure(window time.Duration, minClients int) {
	if window < time.Second {
		window = 10 * time.Second
	}
	if window > 2*time.Minute {
		window = 2 * time.Minute
	}
	if minClients < 2 {
		minClients = 2
	}
	if minClients > maxClients {
		minClients = maxClients
	}
	l.mu.Lock()
	defer l.mu.Unlock()
	l.window = window
	l.minClients = minClients
}

// NoteGroupHit records that a client just asked for a name that belongs to group gid.
func (l *Learner) NoteGroupHit(client string, gid int64, now time.Time) {
	if gid == 0 || client == "" {
		return
	}
	l.mu.Lock()
	defer l.mu.Unlock()
	if len(l.hits) >= maxHits {
		if now.Sub(l.lastPrune) >= time.Second {
			l.pruneHits(now)
			l.lastPrune = now
		}
		if len(l.hits) >= maxHits {
			return // full of fresh clients: drop this hit rather than grow without bound
		}
	}
	l.hits[client] = hit{gid: gid, at: now}
}

// ObserveOther records a name outside every group that a client asked for. The name is a
// candidate either because the same client asked a group name within the window before it, or
// because it was asked again and again, or because enough different clients asked it.
func (l *Learner) ObserveOther(name, client string, now time.Time) {
	name = normalize(name)
	if client == "" || !plausible(name) {
		return
	}
	l.mu.Lock()
	defer l.mu.Unlock()
	if l.rejected[name] {
		return
	}
	if until, ok := l.holds[name]; ok && now.Before(until) {
		return
	}
	if _, ok := l.suggest[name]; ok {
		return
	}
	// the group to propose for, when the client asked a group name just before: a hit that old
	// says the request was triggered by the group's site, and puts the name where that site's
	// traffic goes
	var gid int64
	if h, ok := l.hits[client]; ok && now.Sub(h.at) <= l.window {
		gid = h.gid
	}
	c := l.cands[name]
	if c == nil {
		if len(l.cands) >= maxCandidates {
			if now.Sub(l.lastCand) >= time.Second {
				l.pruneCands(now)
				l.lastCand = now
			}
			if len(l.cands) >= maxCandidates {
				return
			}
		}
		c = &candidate{gid: gid, first: now, clients: map[string]time.Time{}}
		l.cands[name] = c
	}
	if c.gid == 0 && gid != 0 {
		c.gid = gid
	}
	c.last = now
	c.queries++
	c.clients[client] = now
	repeated := c.gid == 0 && c.queries >= repeatAsks
	if (len(c.clients) >= l.minClients || repeated) && len(l.suggest) < maxSuggest {
		l.suggest[name] = Suggestion{Name: name, GroupID: c.gid, Clients: len(c.clients),
			Since: c.first.UnixMilli(), ViaGroup: c.gid != 0, Asks: c.queries}
		delete(l.cands, name)
	}
}

// Suggestions returns the current suggestions, most asked first.
func (l *Learner) Suggestions() []Suggestion {
	l.mu.Lock()
	defer l.mu.Unlock()
	out := make([]Suggestion, 0, len(l.suggest))
	for _, s := range l.suggest {
		out = append(out, s)
	}
	sort.Slice(out, func(i, j int) bool {
		if out[i].Asks != out[j].Asks {
			return out[i].Asks > out[j].Asks
		}
		if out[i].Clients != out[j].Clients {
			return out[i].Clients > out[j].Clients
		}
		return out[i].Name < out[j].Name
	})
	return out
}

// Rejected returns the names dropped for good, sorted, so the caller can keep them across restarts.
func (l *Learner) Rejected() []string {
	l.mu.Lock()
	defer l.mu.Unlock()
	out := make([]string, 0, len(l.rejected))
	for n := range l.rejected {
		out = append(out, n)
	}
	sort.Strings(out)
	return out
}

// LoadRejected marks names as rejected again, after a restart.
func (l *Learner) LoadRejected(names []string) {
	l.mu.Lock()
	defer l.mu.Unlock()
	for _, n := range names {
		if n = normalize(n); n != "" {
			l.rejected[n] = true
		}
	}
}

// Accept drops a suggestion once the admin (or the auto-add) put it in its group.
func (l *Learner) Accept(name string) {
	name = normalize(name)
	l.mu.Lock()
	defer l.mu.Unlock()
	delete(l.suggest, name)
	delete(l.cands, name)
}

// Reject drops a name for good: it is not proposed again.
func (l *Learner) Reject(name string) {
	name = normalize(name)
	l.mu.Lock()
	defer l.mu.Unlock()
	delete(l.suggest, name)
	delete(l.cands, name)
	l.rejected[name] = true
}

// Hold keeps a name out of the suggestions until now+d. The panel's probe uses it once it has
// checked the name: a name that opens from here, or does not resolve, is looked at again later.
// Held names live in memory only, so a restart looks at them again.
func (l *Learner) Hold(name string, now time.Time, d time.Duration) {
	name = normalize(name)
	l.mu.Lock()
	defer l.mu.Unlock()
	delete(l.suggest, name)
	delete(l.cands, name)
	if len(l.holds) >= maxHolds {
		for n, until := range l.holds {
			if !now.Before(until) {
				delete(l.holds, n)
			}
		}
	}
	if len(l.holds) < maxHolds {
		l.holds[name] = now.Add(d)
	}
}

func (l *Learner) pruneHits(now time.Time) {
	for c, h := range l.hits {
		if now.Sub(h.at) > l.window {
			delete(l.hits, c)
		}
	}
}

func (l *Learner) pruneCands(now time.Time) {
	for name, c := range l.cands {
		if now.Sub(c.last) > candidateTTL {
			delete(l.cands, name)
		}
	}
}

func normalize(name string) string {
	return strings.ToLower(strings.TrimSuffix(strings.TrimSpace(name), "."))
}

// plausible rejects names that are not a host a site would load: IP literals, single labels,
// empty labels, reverse-lookup names and anything with spaces or URL characters.
func plausible(name string) bool {
	if name == "" || len(name) > maxNameLen || !strings.Contains(name, ".") {
		return false
	}
	if net.ParseIP(name) != nil || strings.HasSuffix(name, ".arpa") || strings.ContainsAny(name, " /\\@:") {
		return false
	}
	for _, label := range strings.Split(name, ".") {
		if label == "" || len(label) > 63 {
			return false
		}
	}
	return true
}
