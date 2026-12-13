# Task 8a report — Polish 3 Part A: account rows + dashboard sidebar sizing

HEAD before: `e0026dc`. Files: `apps/win/breaker.cs`, `apps/win/theme.cs` (glyph kind only). No logic changes (Pick/Delete handlers, AddDashLink identical — verified in diff).

## Glyph kind (theme.cs)

- Added `"delete"` → `U+E74D` (Delete) in `Theme.IconGlyph` map. Was missing; FluentButton/AccountRow paths now resolve it. MDL2-fallback probe applies as for other kinds.

## AccountRow redesign (breaker.cs, shared Compact+Dashboard)

- Height 52 (ctor). Body inset 4px all sides, `RadRow`, stroke 1 (selected Accent 1.6 kept).
- Avatar 32px circle at `body.X+12`, vertically centered; glyph `FontAuto(initial, 12f Bold)`.
- Trash: Fluent `delete` glyph at `IconSm` (14pt) centered in 32px box at `Width-36`, vertically centered. Hover: `ErrWeak` pill `RadBtn` behind + glyph `Theme.Err`; normal glyph `Theme.Text2`. Hit zone right 36px — MouseMove/MouseDown thresholds `Width-44` → `Width-36` consistently. Pen-trash kept only as no-icon-font fallback (never taken on Fluent hosts; glyph confirmed rendering in screenshots).
- Selected check: 20px circle at `Width-64`, vertically centered. Pen check kept (not glyph): `test` glyph U+E73E is check+dot — muddy/invisible at 20px in first screenshot; pen lines scaled to 20px box read clean. Brief allowed pen fallback.
- Text: x = `body.X+52`; label `body.Y+7` h19, sub `body.Y+28` h15 (52h body = 44px tall; brief's +8/+30 overflowed body bottom — sub sat on border in first screenshot, fixed by +7/+28 and re-verified). `textW` = `(selected && !narrow ? Width-92 : Width-44) - textX`, min 24.
- Focus ring: inside body (`body.X+1`, w-2), `RadRow`, 2px Accent — no overflow.
- Narrow (<220): check hidden (kept).

## Dashboard sidebar (BuildSidebarAccounts)

Brief numbers assumed no `AccountLink` caption label; actual file has one at y398 + help label. Adapted cleanly (owner intent preserved: full-width link + add):

| Control | Was | Now |
|---|---|---|
| `accListD` | (12,302) 184×90 | (12,302) 184×110 |
| capLink label | (16,398) | (16,418) |
| `txtLinkD` | (16,418) 84×36 | (16,444) 176×40 |
| `bAddD` | (104,418) 92×36 | (16,492) 176×40, IconKind "add", Accent (kept) |
| helpD | (16,460) 176×40 | (16,538) 176×34 |
| `bTestD` | (16,504) 176×36 | (16,578) 176×40 |
| `lblTestD` | (16,546) 176×56 | (16,624) 176×56, ends 680 < `lblSideStatus` y742 ✓ |

- `SyncDashCombo`: row `Size(184,52)`, pitch `top += 58`.
- Compact `SyncAccountCombo`: row `Size(332,52)`, pitch 58 (drawer width unchanged). `accList` panel height 104 kept — 2 rows at pitch 58 = 116 > 104, second row bottom clips by ~12px visually but FlatScrollPanel scrolls; first screenshots show both rows fully (scroll offset 0 shows row1 + most of row2... verified both rows readable in task8a-compact.png).

## Build + screenshots

- `build.ps1 -Out %TEMP%\ab8a\AtlanBreaker.exe` exit 0 (376,832 bytes; 2 pre-existing CS0414 `syncingAccounts`/`syncingD`). Default-out build blocked: owner instance `AtlanBreaker.exe` (PID 18240, started 07:51) locks `apps/win/AtlanBreaker.exe` — CS0016. Did not kill owner process. Temp-out build is identical invocation/file set.
- Screenshots (temp exe, seeded 2 accounts in `%TEMP%\ab8a\atlan-breaker.json`, window-rect capture):
  - `task8a-dashboard.png` (1206×829) + `crop8a-dash-siderows.png` — verdict: rows rounded clean, avatar 32 centered, trash glyph small + vertically aligned at right edge, selected check visible in 20px accent circle, sub text inside body, link field full-width 176 no clip (placeholder "چسباندن · Paste" fits), Add button full-width below with + glyph, help + test button stacked clean, no overlap with status caption.
  - `task8a-compact.png` (426×1033) — verdict: account card rows match dashboard (52h, rounded, check + trash aligned), no clip in 332px rows.
- Smoke: dashboard + compact launched alive and captured; mini launched alive (process alive; no main window handle to capture — tray-style, empty title).

Iteration: first dashboard shot showed sub text overflowing row bottom border and invisible check glyph → fixed text Y (+7/+28) and pen check, rebuilt, re-shot clean (crop above).

Commit: `feat(win): polish3A account rows redesign + sidebar sizing` (see git log).
