package logs

import (
	"context"
	"io"
	"log/slog"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/store"
	"github.com/miekg/dns"
)

func testLogger() *slog.Logger { return slog.New(slog.NewTextHandler(io.Discard, nil)) }

// testLogs returns a Logs writing into a fresh database, plus a flush that stops the
// writer: cancel drains and writes every pending row before the test reads the database.
func testLogs(t *testing.T) (*Logs, *store.DB, func()) {
	t.Helper()
	db, err := store.Open(filepath.Join(t.TempDir(), "logs.db"))
	if err != nil {
		t.Fatal(err)
	}
	l := New(db, 16, testLogger())
	ctx, cancel := context.WithCancel(context.Background())
	var wg sync.WaitGroup
	wg.Add(1)
	go func() {
		defer wg.Done()
		l.Run(ctx)
	}()
	flush := func() {
		cancel()
		wg.Wait()
	}
	t.Cleanup(func() {
		flush()
		db.Close()
	})
	return l, db, flush
}

// seed adds one query on the day N days ago.
func seed(l *Logs, daysAgo int, client, name string, groupID, layer, rcode int, proto string) {
	ms := time.Now().UTC().AddDate(0, 0, -daysAgo).UnixMilli()
	l.AddQuery(Query{TS: ms, Client: client, CC: "DE", Name: name, Type: dns.TypeA,
		GroupID: int64(groupID), Layer: layer, Rcode: rcode, Proto: proto, Answer: "1.2.3.4", MS: 5})
}

func TestLikeEsc(t *testing.T) {
	got := likeEsc(`50%_x\y`)
	if got != `%50\%\_x\\y%` {
		t.Fatalf("likeEsc = %q", got)
	}
}

func TestWhereFieldFilters(t *testing.T) {
	cases := []struct {
		kind kind
		c    Cond
		sql  string
		args []any
	}{
		{dnsKind, Cond{K: "mode", Vals: []string{"L7"}}, "t.layer IN (?)", []any{L7}},
		{dnsKind, Cond{K: "mode", Vals: []string{"L4", "DIRECT"}}, "t.layer IN (?,?)", []any{L4, 0}},
		{dnsKind, Cond{K: "node", Vals: []string{"4"}}, "t.node_id IN (?)", []any{int64(4)}},
		{dnsKind, Cond{K: "group", Vals: []string{"2"}}, "t.group_id IN (?)", []any{int64(2)}},
		{dnsKind, Cond{K: "proto", Vals: []string{"UDP"}}, "t.proto IN (?)", []any{"udp"}},
		{dnsKind, Cond{K: "rcode", Vals: []string{"NXDOMAIN"}}, "t.rcode IN (?)", []any{dns.RcodeNameError}},
		{dnsKind, Cond{K: "type", Vals: []string{"A"}}, "t.qtype IN (?)", []any{int(dns.TypeA)}},
		{dnsKind, Cond{K: "cache", Vals: []string{"hit"}}, "t.cache IN (?)", []any{1}},
		{connKind, Cond{K: "result", Vals: []string{"CLOSED"}}, "t.result IN (?)", []any{"closed"}},
		{connKind, Cond{K: "layer", Vals: []string{"L4"}}, "t.layer IN (?)", []any{L4}},
	}
	for _, c := range cases {
		sql, args, err := c.kind.where(Filter{F: []Cond{c.c}}, "")
		if err != nil {
			t.Fatalf("%s: %v", c.c.K, err)
		}
		if sql != c.sql {
			t.Errorf("%s: sql %q, want %q", c.c.K, sql, c.sql)
		}
		if len(args) != len(c.args) {
			t.Fatalf("%s: args %v, want %v", c.c.K, args, c.args)
		}
		for i := range args {
			if args[i] != c.args[i] {
				t.Errorf("%s: arg %d = %v (%T), want %v (%T)", c.c.K, i, args[i], args[i], c.args[i], c.args[i])
			}
		}
	}
	// NOT inverts the expression
	sql, _, err := dnsKind.where(Filter{F: []Cond{{K: "group", Vals: []string{"2"}, Not: true}}}, "")
	if err != nil || sql != "NOT (t.group_id IN (?))" {
		t.Fatalf("not filter: sql %q err %v", sql, err)
	}
	// a value that cannot convert matches nothing
	sql, args, _ := dnsKind.where(Filter{F: []Cond{{K: "mode", Vals: []string{"nope"}}}}, "")
	if sql != "0" || args != nil {
		t.Fatalf("unconvertible value: sql %q args %v", sql, args)
	}
	// an unknown field is an error, never silent
	if _, _, err := dnsKind.where(Filter{F: []Cond{{K: "nope", Vals: []string{"1"}}}}, ""); err == nil {
		t.Fatal("an unknown filter field did not error")
	}
}

func TestWhereText(t *testing.T) {
	// a dictionary field looks the name up in its dict table with the escape clause
	sql, args, err := dnsKind.where(Filter{F: []Cond{{K: "qname", Text: "Example.COM"}}}, "")
	if err != nil {
		t.Fatal(err)
	}
	if sql != `t.domain_id IN (SELECT id FROM dict_domain WHERE name LIKE ? ESCAPE '\')` {
		t.Fatalf("sql %q", sql)
	}
	if len(args) != 1 || args[0] != "%example.com%" {
		t.Fatalf("args %v, want the lowered text wrapped in %%", args)
	}
	// a plain column gets the same LIKE with ESCAPE
	sql, args, _ = connKind.where(Filter{F: []Cond{{K: "dest", Text: "10.0.0.1"}}}, "")
	if sql != `t.dest LIKE ? ESCAPE '\'` || args[0] != "%10.0.0.1%" {
		t.Fatalf("sql %q args %v", sql, args)
	}
	// wildcards in the text are escaped, never wild
	_, args, _ = dnsKind.where(Filter{F: []Cond{{K: "qname", Text: `a%b_c\d`}}}, "")
	if args[0] != `%a\%b\_c\\d%` {
		t.Fatalf("escaped arg %v", args[0])
	}
}

func TestWhereTimeAndFreeText(t *testing.T) {
	// From/To are unix ms; day table ids are unix ms * 1000
	sql, args, err := dnsKind.where(Filter{From: 1000, To: 2000}, "")
	if err != nil {
		t.Fatal(err)
	}
	if sql != "t.id>=? AND t.id<?" {
		t.Fatalf("sql %q", sql)
	}
	if args[0] != int64(1000000) || args[1] != int64(2000000) {
		t.Fatalf("args %v, want second bounds", args)
	}
	// free text searches the name and the client, and a two-letter text also matches the country
	sql, args, _ = dnsKind.where(Filter{Text: "de"}, "")
	if !strings.Contains(sql, `d.name LIKE ? ESCAPE '\'`) || !strings.Contains(sql, `c.ip LIKE ? ESCAPE '\'`) {
		t.Fatalf("sql %q", sql)
	}
	if !strings.Contains(sql, "OR") || args[len(args)-1] != "DE" {
		t.Fatalf("two-letter text did not add the country match: sql %q args %v", sql, args)
	}
	if len(args) != 3 {
		t.Fatalf("args %v, want two LIKE args and the country", args)
	}
}

func TestWhereSkip(t *testing.T) {
	f := Filter{F: []Cond{{K: "group", Vals: []string{"1"}}, {K: "node", Vals: []string{"2"}}}}
	sql, args, err := dnsKind.where(f, "node")
	if err != nil {
		t.Fatal(err)
	}
	if strings.Contains(sql, "node_id") {
		t.Fatalf("skipped field is still in the sql: %q", sql)
	}
	if sql != "t.group_id IN (?)" || len(args) != 1 {
		t.Fatalf("sql %q args %v", sql, args)
	}
}

func TestWhereInjectionStaysAnArgument(t *testing.T) {
	evil := `x'; DROP TABLE dns_20260101; --`
	sql, args, err := dnsKind.where(Filter{F: []Cond{{K: "qname", Text: evil}}}, "")
	if err != nil {
		t.Fatal(err)
	}
	if strings.Contains(sql, "DROP") || strings.Contains(sql, "20260101") {
		t.Fatalf("input leaked into the sql: %q", sql)
	}
	// the whole text travels as one argument, wildcards escaped
	if len(args) != 1 || args[0] != `%x'; drop table dns\_20260101; --%` {
		t.Fatalf("arg %v", args)
	}
}

func TestListDNSFilters(t *testing.T) {
	l, _, flush := testLogs(t)
	// the oldest first: NextID never hands out an id older than a previous one, so a
	// "yesterday" row seeded after a "today" row would land in today's table
	seed(l, 1, "198.51.100.7", "old.example.com", 1, L7, dns.RcodeSuccess, "udp")
	seed(l, 0, "198.51.100.7", "a.example.com", 1, L7, dns.RcodeSuccess, "udp")
	seed(l, 0, "198.51.100.9", "b.example.org", 2, L4, dns.RcodeSuccess, "tcp")
	flush()

	qs, next, err := l.ListDNS(Filter{}, 0, 0, 50)
	if err != nil || len(qs) != 3 || next != 0 {
		t.Fatalf("list: %d rows next %d err %v", len(qs), next, err)
	}
	// day tables come newest first, rows inside one by id descending
	want := []string{"b.example.org", "a.example.com", "old.example.com"}
	for i, name := range want {
		if qs[i].Name != name {
			t.Fatalf("row %d is %s, want %s", i, qs[i].Name, name)
		}
	}

	qs, next, err = l.ListDNS(Filter{F: []Cond{{K: "group", Vals: []string{"2"}}}}, 0, 0, 50)
	if err != nil || len(qs) != 1 || qs[0].Name != "b.example.org" || next != 0 {
		t.Fatalf("group filter: %d rows next %d err %v", len(qs), next, err)
	}
	if qs[0].Client != "198.51.100.9" || qs[0].Proto != "tcp" {
		t.Fatalf("row %+v", qs[0])
	}

	// paging: a limit of 1 leaves a cursor, the page after it holds the rest
	qs, next, err = l.ListDNS(Filter{}, 0, 0, 1)
	if err != nil || len(qs) != 1 || next == 0 {
		t.Fatalf("first page: %d rows next %d err %v", len(qs), next, err)
	}
	qs, next, err = l.ListDNS(Filter{}, next, 0, 50)
	if err != nil || len(qs) != 2 || next != 0 {
		t.Fatalf("second page: %d rows next %d err %v", len(qs), next, err)
	}

	qs, _, _ = l.ListDNS(Filter{F: []Cond{{K: "proto", Vals: []string{"doh"}}}}, 0, 0, 50)
	if len(qs) != 0 {
		t.Fatalf("no rows expected, got %d", len(qs))
	}

	// a time range in seconds keeps rows inside it
	now := time.Now().UnixMilli()
	qs, _, _ = l.ListDNS(Filter{From: now - 3600_000}, 0, 0, 50)
	if len(qs) != 2 {
		t.Fatalf("time range kept %d rows, want the 2 of today", len(qs))
	}
}

func TestPrune(t *testing.T) {
	l, db, flush := testLogs(t)
	seed(l, 3, "198.51.100.7", "old.example.com", 1, L7, 0, "udp")
	seed(l, 0, "198.51.100.7", "new.example.com", 1, L7, 0, "udp")
	flush()

	n, err := l.Prune(2)
	if err != nil {
		t.Fatal(err)
	}
	if n != 1 {
		t.Fatalf("pruned %d tables, want the one old day", n)
	}
	oldDay := "dns_" + Day(time.Now().UTC().AddDate(0, 0, -3).UnixMilli())
	for _, tbl := range l.Tables("dns") {
		if tbl == oldDay {
			t.Fatalf("old table %s still exists", oldDay)
		}
	}
	qs, next, err := l.ListDNS(Filter{}, 0, 0, 50)
	if err != nil || len(qs) != 1 || qs[0].Name != "new.example.com" {
		t.Fatalf("after prune: %d rows next %d err %v", len(qs), next, err)
	}
	// dict rows are kept after a prune (they are reused when the name shows up again)
	var names int
	if err := db.R.QueryRow(`SELECT count(*) FROM dict_domain`).Scan(&names); err != nil {
		t.Fatal(err)
	}
	if names != 2 {
		t.Fatalf("%d names in the dict, want the old and the surviving one", names)
	}
	// the surviving row still joins its dict entries
	qs, _, _ = l.ListDNS(Filter{}, 0, 0, 50)
	if qs[0].Client != "198.51.100.7" || qs[0].Name != "new.example.com" {
		t.Fatalf("row after prune: %+v", qs[0])
	}
	if n, _ := l.Prune(2); n != 0 {
		t.Fatalf("second prune dropped %d tables", n)
	}
}

func TestPruneDisabled(t *testing.T) {
	l, _, flush := testLogs(t)
	seed(l, 10, "198.51.100.7", "old.example.com", 1, L7, 0, "udp")
	flush()
	if n, err := l.Prune(0); n != 0 || err != nil {
		t.Fatalf("keepDays 0 pruned %d rows err %v, want nothing", n, err)
	}
}
