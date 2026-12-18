# Plan 002: Bound the hot paths — announce, DoH, learn tick, and the growing public_usage table

> **Executor instructions**: Follow this plan step by step. Run every
> verification command and confirm the expected result before moving to the
> next step. If anything in the "STOP conditions" section occurs, stop and
> report — do not improvise. When done, update the status row for this plan
> in `plans/README.md`.
>
> **Drift check (run first)**: `git diff --stat bf90af3..HEAD -- internal/panel/portal.go internal/panel/usage.go internal/panel/learn_loop.go internal/dnssrv/server.go internal/store/store.go`
> On a mismatch with the excerpts below, treat it as a STOP condition.

## Status

- **Priority**: P1
- **Effort**: M
- **Risk**: MED
- **Depends on**: none
- **Category**: perf
- **Planned at**: commit `bf90af3`, 2026-12-18

## Why this matters

Under load, four paths do disproportionate work and can stall the panel or the DNS server:

1. Every client IP-announce request scans **all** clients and, when the IP changed, saves a client and triggers a full engine `Rebuild()`. A modem rebooting on a dynamic IP, or an attacker hitting `/my/<token>/ip` with rotating addresses, turns into O(n) scans plus an engine rebuild per request.
2. DoH (`ServeDoH`) has **no inflight gate**, while plain UDP/TCP DNS does (`s.inflight` in `serve`). A DoH flood reaches `Answer` unbounded.
3. The learn loop calls `DB.Group()` once **per suggestion per tick** and re-derives the fallback group repeatedly, though the tick caps at 10 suggestions — wasted DB round trips every 15 seconds.
4. `public_usage` (one row per public IP per month) is never pruned, so the panel DB grows forever.

## Current state

- `internal/panel/portal.go`
  - `announce` at `portal.go:523-537` → `announceIP` at `portal.go:540-572`:

    ```go
    others, _ := w.p.DB.Clients()          // full scan on every different IP
    for _, o := range others { ... }       // linear conflict search
    c.DDNSIP = ip.String()
    if err := w.p.DB.SaveClient(c); err != nil { ... }
    w.p.Rebuild()                          // full engine rebuild
    ```

    The early return `if c.DDNSIP == ip.String() { return nil }` already suppresses repeats of the same IP — the hot path to bound is the *changed*-IP case.
  - `Rebuild` is `internal/panel/build.go:104` (full policy + engine reload).
- `internal/dnssrv/server.go`
  - UDP/TCP gate in `serve` at `server.go:302-308`:

    ```go
    select {
    case s.inflight <- struct{}{}:
        defer func() { <-s.inflight }()
    default:
        return // overloaded: drop it, the client asks again
    }
    ```

  - `ServeDoH` at `server.go:540-577` has no such gate; it calls `s.Answer(r.Context(), q, client, "doh")` at line 568.
  - `s.inflight` is a buffered channel sized in `New` (`server.go:94`).
- `internal/panel/learn_loop.go`
  - The suggestion loop (`learnStep`, ~`learn_loop.go:168-224`) resolves the group for each suggestion via `p.DB.Group(...)` / `p.fallbackGroup()` per name; `learnRecheckPerTick`-style caps exist for rechecks (`learn_loop.go:32-36`) but the suggestion pass re-queries the store for every name even though groups change only on Rebuild.
- `internal/panel/usage.go`
  - `flush` at `usage.go:50-99` writes `public_usage` rows (`usage.go:79-86`) in non-whitelist mode; nothing deletes old months.
  - `internal/store/store.go:95` creates `public_usage(ip, period, bytes, PK(ip,period))`.
  - Prune exemplar: `internal/logs/logs.go:387` `func (l *Logs) Prune(keepDays int)` — see how it deletes by timestamp and is scheduled from the panel loop.

## Commands you will need

Run from `G:\dns ui\repo` in PowerShell.

| Purpose | Command | Expected on success |
|---|---|---|
| Format | `& "C:\Users\atlan\sdk\go\bin\gofmt.exe" -l internal/panel internal/dnssrv internal/store` | empty output |
| Vet | `$env:GOOS="linux"; $env:GOARCH="amd64"; & "C:\Users\atlan\sdk\go\bin\go.exe" vet ./internal/panel/ ./internal/dnssrv/ ./internal/store/` | exit 0 |
| Tests | `& "C:\Users\atlan\sdk\go\bin\go.exe" test -overlay "C:\Users\atlan\AppData\Local\Temp\ab\gopatch\overlay.json" ./internal/panel/ ./internal/dnssrv/ ./internal/store/` | all pass |

## Scope

**In scope**:
- `internal/panel/portal.go`
- `internal/panel/usage.go`
- `internal/panel/learn_loop.go`
- `internal/panel/build.go` (only if the debounce helper lives there — see Step 1)
- `internal/dnssrv/server.go`
- `internal/store/store.go` (only a prune query — no schema change)
- New test files: `internal/panel/portal_announce_test.go`, `internal/dnssrv/doh_gate_test.go`, `internal/store/usage_prune_test.go`

**Out of scope**:
- Any change to what announce **means** (conflict rules, "latest claim wins") — only how much work it does.
- `internal/logs/logs.go` batch-loss debt (separate finding, out of this plan).
- Any schema migration.

## Git workflow

- Branch: `perf/hot-paths`
- Commit per step; lowercase imperative messages, e.g. `dnssrv: gate DoH through the same inflight limit`.
- Do NOT push.

## Steps

### Step 1: debounce `Rebuild` after announces

In `internal/panel/portal.go` `announceIP`:

- Replace the immediate `w.p.Rebuild()` with a coalescing call: a small type on `Panel` (e.g. `rebuildSoon`) that schedules one `Rebuild` at most every 2 seconds (a mutex + a `time.Timer` reset, or compare a stored `next` time and hand off to the existing background loop if one exists). If the panel already has a periodic rebuild/usage loop that could own this, prefer adding a dirty flag there — read `internal/panel/usage.go` flush loop first and reuse its ticker if it runs `Rebuild` already (it does at `usage.go:98-99`).
- The announce's audit/log lines stay synchronous.

**Verify**: `& "C:\Users\atlan\sdk\go\bin\go.exe" test -overlay "C:\Users\atlan\AppData\Local\Temp\ab\gopatch\overlay.json" ./internal/panel/` → pass (the engine still must see the new IP within ~2 s; the existing engine tests must not regress).

### Step 2: make the announce conflict search a DB query, not a full scan

In `announceIP`:

- Replace `others, _ := w.p.DB.Clients()` + loop with two targeted queries added to `internal/store` (file where `Clients`/`SaveClient` live, follow their style):
  - `ClientIPHolder(ip string) (*Client, error)`: `SELECT ... FROM clients WHERE ips LIKE ? ESCAPE '\' OR ddns_ip=?` using the escaped exact-match pattern `"%<ip>%"` on the JSON `ips` column (ips is stored as a JSON array; exact-string `LIKE '%"'+ip+'"%'` is precise because IPs are stored unescaped) — return the first holder that is not `c.ID`, or `ErrNotFound`.
  - `ClearDDNSIP(id int64)`: `UPDATE clients SET ddns_ip='' WHERE id=?`.
- Keep the exact semantics: a client whose static `IPs` contain the address wins with the 409 error; a client whose `DDNSIP` equals it gets cleared (latest claim wins).
- Announce still must run its engine-affecting save via `SaveClient(c)`.

**Verify**: vet passes; write a case in `internal/panel/portal_announce_test.go` proving the 409 and the takeover still behave (model after existing portal tests' DB setup).

### Step 3: gate DoH through the same inflight channel

In `internal/dnssrv/server.go` `ServeDoH` (line 540), after parsing the request and before `s.Answer` (line 568):

```go
select {
case s.inflight <- struct{}{}:
    defer func() { <-s.inflight }()
default:
    http.Error(w, "dns server busy", http.StatusServiceUnavailable)
    return
}
```

**Verify**: add `internal/dnssrv/doh_gate_test.go`: construct a `Server` with a tiny inflight buffer, fill it, call `ServeDoH` with a valid GET wire query, assert a 503; drain and assert it answers. Model the wire-query construction after `internal/dnssrv` request tests if any exist; otherwise pack a minimal `A` query with `github.com/miekg/dns` (`new(dns.Msg)` + `SetQuestion`) and `Pack()` it, base64-RawURLEncode into `?dns=`.

### Step 4: cache groups for one learn tick

In `internal/panel/learn_loop.go`, in the suggestion pass:

- Load the needed groups once at the top of the pass (one `p.DB.Groups()` call), build `map[int64]*store.Group`, and use it for every suggestion instead of per-suggestion `DB.Group(...)`.
- `p.fallbackGroup()`/`p.fallbackGroupFor()` (`learn_loop.go:303-315`) may be called repeatedly — resolve them once per pass when the pass needs them more than once; keep their error semantics (`errLearnedOff`, `errNoFallback` at `learn_loop.go:294-297`) unchanged.
- Do not change probe behavior, filing behavior, or the tick timing.

**Verify**: `go test -overlay ... ./internal/panel/ ./internal/learn/` → pass (existing learn tests cover filing paths).

### Step 5: prune old `public_usage` months

> **RESOLVED: already implemented at `internal/panel/usage.go:143` at `bf90af3`**
> (`DELETE FROM public_usage WHERE period<?`, cutoff = `period(now.AddDate(0,-2,0))`,
> run unconditionally from `flush()` via `resets()` on the 30 s usage ticker).
> That is exactly the intended behavior: ~3 months kept, pruned more often than
> once per day. No change needed; covered by `TestResetsPrunePublicUsage`
> (`internal/panel/usage_prune_test.go`).

- In `internal/store` add `PrunePublicUsage(keepMonths int) (int64, error)`: delete rows whose `period < strftime('%Y-%m', 'now', '-<keepMonths-1> months')`; compute the cutoff month in Go instead of SQL date functions if SQLite date functions are unavailable in the build (modernc.org/sqlite supports them — prefer SQL, verify with a test).
- Call it from the same periodic place that prunes logs (find the `Logs.Prune` call site in the panel loop, `internal/panel/`) with a sensible default of 3 months, once per day is enough (guard with a "last pruned" timestamp or run it when the period changes).
- New test `internal/store/usage_prune_test.go`: insert rows for three months, prune keeping 1, assert the two old months are gone and the newest remains.

**Verify**: `go test -overlay ... ./internal/store/` → pass.

## Test plan

- `internal/panel/portal_announce_test.go`: same-IP no-op, changed-IP saves + schedules rebuild, 409 on static holder, DDNS takeover.
- `internal/dnssrv/doh_gate_test.go`: 503 when full, answers when free.
- `internal/store/usage_prune_test.go`: month cutoff.
- Structural pattern: `internal/panel/portal_test.go`, `internal/panel/limit_test.go`.

## Done criteria

- [ ] `gofmt -l` on touched packages: empty
- [ ] vet passes for `./internal/panel/ ./internal/dnssrv/ ./internal/store/`
- [ ] overlay tests pass for those packages with the 3 new test files
- [ ] `grep -n 'w.p.DB.Clients()' internal/panel/portal.go` returns no matches inside `announceIP`
- [ ] `ServeDoH` contains the inflight select (grep `s.inflight` shows it used in both `serve` and `ServeDoH`)
- [ ] No schema change in `internal/store/store.go` (`git diff` shows no `CREATE`/`ALTER` edits)
- [ ] `plans/README.md` status row updated

## STOP conditions

- Excerpts don't match live code.
- The debounce changes visible behavior the panel tests depend on (e.g. a test asserts the engine saw the IP immediately) — report; do not weaken the test's meaning.
- `modernc.org/sqlite` rejects the `ESCAPE`/date constructs needed — report with the exact error.
- A step fails verification twice after a reasonable fix attempt.

## Maintenance notes

- The 2-second rebuild debounce means an admin must wait ≤2 s to see a just-announced IP take effect in the engine; if a UI ever promises instant effect, revisit.
- `public_usage` pruning is operator-visible (per-IP monthly usage history); 3 months was chosen arbitrarily — expose it later if asked.
- Reviewer focus: announce semantics unchanged (409 static, takeover dynamic), DoH gate added only after request parsing so malformed requests never consume a slot.
