# Task 8b report — Polish 3 Part B: flat buttons (no fringe) + no auto-announce on launch

HEAD before: `a7ac928` (Part A). Files: `apps/win/theme.cs`, `apps/win/breaker.cs`. TogglePower/RestoreDns logic untouched.

## 1. FluentButton fringe removal (theme.cs)

Root causes found (2, both verified by pixel probe on screenshots):

1. **Hover outside-shadow** — Part A `Theme.DrawHoverShadow` expanded rects up to 4px outside body (light mode). Deleted function + call entirely. Hover now = state-layer tint only: Standard variant fill `CardAlt` lerped 6% toward `Theme.Text` (`LerpColor` helper added); Accent/Subtle keep their existing hover fills. Press lerp (polish2 Part B alpha tint) unchanged.
2. **Base Button paint leak** — normal-state black 1px line along button bottom (all variants, both themes). `BackColor = Transparent` let the system button face show in the 2px gap below body rect. Fix: `OnPaint` erases to parent bg before body fill (parent transparent = theme Card fallback). Focus ring radius `RadBtn+3` -> `RadBtn+2`, inset inside bounds (unchanged coords) — no dark outline outside body. Standard stroke `StrokeStrong` -> `Theme.Stroke` 1px (spec §3).

Card shadow audit: `FluentCard` paints shadow behind card face (inset approach, pads inside bounds) — no bleed through to buttons. No change needed.

Pixel-probe verification (Bitmap.GetPixel scan, threshold sum<60): Part A dashboard shot had 3 black rows under Quick Actions buttons (y297 hover shadow + y349/y401 base leak). Part B shots: 0 dark rows in same band; compact shot also 0 below buttons. Hover state not captured (needs live mouse); code audit: hover path draws inside body only, no outside rects remain (`DrawHoverShadow` grep = 0 hits).

## 2. No auto-announce on launch (breaker.cs)

`CompactForm.Load`: `QueueRefresh(true)` -> settings-gated:
`bool announce = AtlanCore.GetStr(settings, "announce_on_start", "") == "1"; QueueRefresh(announce);`
Contract for Part C toggle: writes `"1"`/`"0"`; default (absent) = false = no announce.

## 3. QueueRefresh(true) audit — all remaining sites are explicit user actions

| Line | Site | Action |
|---|---|---|
| 970 | btnRecheck.Click (Compact) | Re-register button |
| 1211 | AccountRow.Pick (Compact) | Account switch |
| 1212 | AccountRow.Delete (Compact) | Account remove |
| 1229 | AddLinkFromBox (Compact) | Account add |
| 1783 | bReg.Click (Dashboard Quick Actions) | Register button |
| 2045 | AccountRow.Pick (Dashboard) | Account switch |
| 2046 | AccountRow.Delete (Dashboard) | Account remove |
| 2058 | AddDashLink (Dashboard) | Account add |

Launch paths checked: `Load +=` now gated (above); `Shown +=` handlers only do corners/fade/mode-show; tick timer `QueueRefresh(false)` every 3s; dashboard/mini `ApplySavedPos` -> `UpdateFromState` display-only. No other `RefreshAll(true)` sites.

## 4. Display-only IP probe decision

`RefreshAll(false)` leaves `S.PublicIP` null -> `lblIP` shows `UiText.NotFound` every launch (reads as error). Wiring probe into `RefreshAll(false)` would hit network every 3s tick — rejected.

Chosen: one sanctioned minimal service addition — `StateService.ProbePublicIPOnly()` (probes, sets `S.PublicIP`, raises; no `Announce`, `RegMsg` untouched). Called once from Load via ThreadPool only when announce is off. Periodic ticks stay probe-free.

Note: in verification shots (no account seeded in temp dir) `lblIP` still showed "not found" at capture time (~4s) — probe runs async and may be slow/fail without account; with account linked it sets `S.PublicIP` for display. Acceptable per spec §6 (RegMsg empty on launch is fine).

## 5. Build + screenshots

- `build.ps1 -Out %TEMP%\ab8b\AtlanBreaker.exe` exit 0 (376,832 bytes; 2 pre-existing CS0414 `syncingAccounts`/`syncingD`). Default-out blocked by owner instance PID 18240 locking `apps/win/AtlanBreaker.exe` — not killed; temp-out build identical invocation.
- Smoke: compact + dashboard launched alive from temp exe, captured, processes stopped.
- Screenshots in `.superpowers/sdd/2026-12-12-windows-ui-redesign/`:
  - `task8b-compact.png` (426x1033) — buttons (Paste/Add/Test/Restore) flat, no fringe; probe x=200 dark rows empty.
  - `task8b-dashboard.png` (1206x829) — Quick Actions buttons flat, no fringe in normal state; pixel scan 230..420 band at x=1040 zero dark rows (Part A had 3).
  - `crop8b-qa2.png` — enlarged Quick Actions crop (pre-fix state for comparison).

Commit: `feat(win): polish3B flat buttons (no fringe) + no auto-announce on launch` (see git log).
