package learn

import (
	"fmt"
	"testing"
	"time"
)

var t0 = time.Date(2026, 12, 9, 12, 0, 0, 0, time.UTC)

// hitAndSee simulates clients that asked a group name and then the other name, one second later.
func hitAndSee(l *Learner, name string, clients ...string) {
	for _, c := range clients {
		l.NoteGroupHit(c, 7, t0)
		l.ObserveOther(name, c, t0.Add(time.Second))
	}
}

func TestProposesAfterEnoughClients(t *testing.T) {
	l := New(10*time.Second, 3)
	hitAndSee(l, "cdn.example.net", "a", "b", "c")
	got := l.Suggestions()
	if len(got) != 1 || got[0].Name != "cdn.example.net" || got[0].GroupID != 7 || got[0].Clients != 3 {
		t.Fatalf("suggestions = %+v, want one cdn.example.net for group 7 seen by 3 clients", got)
	}
}

func TestTooFewClientsProposesNothing(t *testing.T) {
	l := New(10*time.Second, 3)
	hitAndSee(l, "cdn.example.net", "a", "b")
	if got := l.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want none with 2 of 3 clients", got)
	}
}

func TestGroupHitMarksSuggestion(t *testing.T) {
	l := New(10*time.Second, 3)
	hitAndSee(l, "cdn.example.net", "a", "b", "c")
	got := l.Suggestions()
	if len(got) != 1 || !got[0].ViaGroup || got[0].Asks != 3 {
		t.Fatalf("suggestions = %+v, want a group suggestion with 3 asks", got)
	}
}

func TestRepeatedNameIsProposedWithoutGroupHit(t *testing.T) {
	// the blocked-site case: several clients ask the same name with no group name before it
	l := New(10*time.Second, 3)
	for _, c := range []string{"a", "b", "c"} {
		l.ObserveOther("blocked.example.net", c, t0)
	}
	got := l.Suggestions()
	if len(got) != 1 || got[0].Name != "blocked.example.net" || got[0].ViaGroup || got[0].GroupID != 0 {
		t.Fatalf("suggestions = %+v, want one repeated name with no group", got)
	}
}

func TestOneVisitIsProposedFromOneClient(t *testing.T) {
	// a page load asks its name twice from one device; that alone must reach the probe
	l := New(10*time.Second, 3)
	l.ObserveOther("blocked.example.net", "a", t0)
	l.ObserveOther("blocked.example.net", "a", t0.Add(time.Second))
	got := l.Suggestions()
	if len(got) != 1 || got[0].GroupID != 0 || got[0].ViaGroup {
		t.Fatalf("suggestions = %+v, want one repeated name from one client", got)
	}
}

func TestSingleAskIsNotEnough(t *testing.T) {
	l := New(10*time.Second, 3)
	l.ObserveOther("once.example.net", "a", t0)
	if got := l.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want none from a single ask", got)
	}
}

func TestGroupPathStillNeedsClients(t *testing.T) {
	// one client asking a name after a group name, over and over, is not a group need
	l := New(10*time.Second, 3)
	for i := 0; i < 50; i++ {
		at := t0.Add(time.Duration(i) * time.Second)
		l.NoteGroupHit("a", 7, at)
		l.ObserveOther("one.example.net", "a", at)
	}
	if got := l.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want none from one client after a group name", got)
	}
}

func TestWindowExpires(t *testing.T) {
	// a hit that old no longer says the request was triggered by the group's site
	l := New(10*time.Second, 2)
	for _, c := range []string{"a", "b"} {
		l.NoteGroupHit(c, 7, t0)
		l.ObserveOther("x.example.net", c, t0.Add(11*time.Second))
	}
	got := l.Suggestions()
	if len(got) != 1 || got[0].GroupID != 0 || got[0].ViaGroup {
		t.Fatalf("suggestions = %+v, want a repeated proposal with no group after the window", got)
	}
}

func TestGroupNamesAreNotCandidates(t *testing.T) {
	// the caller only passes names outside every group to ObserveOther, so a group hit alone
	// must not create a suggestion
	l := New(10*time.Second, 2)
	l.NoteGroupHit("a", 7, t0)
	l.NoteGroupHit("b", 7, t0)
	if got := l.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want none from group hits alone", got)
	}
}

// TestGroupHitLaterPutsNameInGroup: a name first seen alone, then asked right after a group
// name, becomes that group's proposal.
func TestGroupHitLaterPutsNameInGroup(t *testing.T) {
	l := New(10*time.Second, 2)
	l.ObserveOther("x.example.net", "a", t0)
	l.NoteGroupHit("a", 7, t0.Add(time.Second))
	l.ObserveOther("x.example.net", "a", t0.Add(2*time.Second))
	l.ObserveOther("x.example.net", "b", t0.Add(2*time.Second))
	got := l.Suggestions()
	if len(got) != 1 || got[0].GroupID != 7 || !got[0].ViaGroup {
		t.Fatalf("suggestions = %+v, want x.example.net for group 7", got)
	}
}

func TestRejectStopsProposal(t *testing.T) {
	l := New(10*time.Second, 2)
	hitAndSee(l, "cdn.example.net", "a", "b")
	if len(l.Suggestions()) != 1 {
		t.Fatal("expected a suggestion before reject")
	}
	l.Reject("cdn.example.net")
	if got := l.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want none after reject", got)
	}
	hitAndSee(l, "cdn.example.net", "c", "d", "e")
	if got := l.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want rejected name never proposed again", got)
	}
}

func TestRejectedSurvivesReload(t *testing.T) {
	l := New(10*time.Second, 2)
	hitAndSee(l, "cdn.example.net", "a", "b")
	l.Reject("cdn.example.net")
	saved := l.Rejected()

	fresh := New(10*time.Second, 2)
	fresh.LoadRejected(saved)
	hitAndSee(fresh, "cdn.example.net", "c", "d", "e")
	if got := fresh.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want a rejected name kept out after reload", got)
	}
	if r := fresh.Rejected(); len(r) != 1 || r[0] != "cdn.example.net" {
		t.Fatalf("rejected = %v, want [cdn.example.net]", r)
	}
}

func TestAcceptRemovesSuggestion(t *testing.T) {
	l := New(10*time.Second, 2)
	hitAndSee(l, "cdn.example.net", "a", "b")
	l.Accept("CDN.example.net.")
	if got := l.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want none after accept", got)
	}
}

func TestHoldKeepsNameOutThenLetsItBack(t *testing.T) {
	// the probe checked the name and it opened: it is held, then looked at again later
	l := New(10*time.Second, 3)
	l.ObserveOther("h.example.net", "a", t0)
	l.ObserveOther("h.example.net", "a", t0.Add(time.Second))
	if len(l.Suggestions()) != 1 {
		t.Fatal("expected a suggestion before hold")
	}
	l.Hold("h.example.net", t0.Add(time.Second), time.Hour)
	if got := l.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want none while held", got)
	}
	l.ObserveOther("h.example.net", "a", t0.Add(30*time.Minute))
	if got := l.Suggestions(); len(got) != 0 {
		t.Fatalf("suggestions = %+v, want none asked during the hold", got)
	}
	later := t0.Add(2 * time.Hour)
	l.ObserveOther("h.example.net", "a", later)
	l.ObserveOther("h.example.net", "a", later.Add(time.Second))
	if got := l.Suggestions(); len(got) != 1 {
		t.Fatalf("suggestions = %+v, want the name back after the hold", got)
	}
}

func TestSuggestionsAreCapped(t *testing.T) {
	l := New(10*time.Second, 3)
	for i := 0; i < maxSuggest+10; i++ {
		name := fmt.Sprintf("n%d.example.net", i)
		l.ObserveOther(name, "a", t0)
		l.ObserveOther(name, "a", t0)
	}
	if got := len(l.Suggestions()); got != maxSuggest {
		t.Fatalf("suggestions = %d, want the cap of %d", got, maxSuggest)
	}
}

func TestPlausible(t *testing.T) {
	if !plausible("cdn.example.net") {
		t.Fatal("a normal host name was rejected")
	}
	for _, bad := range []string{"", "localhost", "1.2.3.4", "2001:db8::1", "a..b", "x.arpa", "has space.example.net", "a/b.example.net"} {
		if plausible(bad) {
			t.Errorf("%q accepted, want rejected", bad)
		}
	}
}

func TestConfigureClamps(t *testing.T) {
	l := New(0, 0)
	if l.window != 10*time.Second || l.minClients != 2 {
		t.Fatalf("defaults = %v/%d, want 10s/2", l.window, l.minClients)
	}
	l.Configure(time.Hour, 1000)
	if l.window != 2*time.Minute || l.minClients != maxClients {
		t.Fatalf("clamped = %v/%d, want 2m/%d", l.window, l.minClients, maxClients)
	}
}
