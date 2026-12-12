# Task 7d report — Polish 2 Part B: icon proportion, text fit, motion

HEAD before: `7e5002a`. Files: `apps/win/theme.cs`, `apps/win/breaker.cs` only. No logic changes.

## Icon tokens (theme.cs)

- `IconSm=14f`, `IconMd=16f`, `IconLg=20f` (pt for `IconFont`); `IconBoxMd=24` (fixed glyph box px), `IconTile=32`.
- `Theme.Tint(Color,int)` — alpha-derived tint, no new hex. Violet/O k/Info tints at alpha 38; download uses `AccentWeak`.

Placements:
- `FluentButton` paint: glyph `IconMd` centered in 24px box, +1px optical nudge, box vertically centered vs body. Text measured with painting font (`FontAuto(Text,…)`) kept from A (shrink-fit already correct); icon+text group kept centered (RTL/LTR split kept, clamp kept).
- `NavItemPanel`: `IconMd` in 24px box at x=14, text x = 14+24+4.
- Dashboard metric cards (`CardGlyph`): `IconLg` glyph centered in 32px tinted rounded tile (r=8) at (16,12); caption right of tile (9pt, 112px wide, ellipsis), value full-width below tile (18pt bold, 136px), spark below. Download=`AccentWeak` bg/`Accent` glyph; upload=`Tint(Violet,38)`/`Violet`; latency=`Tint(Ok,38)`/`Ok`; server=`Tint(Info,38)`/`Info`. Server card value "Atlan DNS" 13pt beside tile, sub below.
- Compact `StatCol`: 3-col row too narrow for 32px tile + beside caption (verified by screenshot: caption ellipsis). Compact variant: 24px tile top-left (`IconSm+2` glyph), caption+value stacked below full column width (108px). Tradeoff noted: dashboard cards get full IconLg/32px per spec; compact gets stacked layout to fit bilingual caption without ellipsis.
- Mini power: unchanged glyph-only (<60 rule intact).

## Text fit sweep (breaker.cs)

All fixed-size labels now `AutoEllipsis=true`; Persian line heights raised to ≥ font×1.35:

| Label | Fix |
|---|---|
| `lblIP` (compact) | 168×24 → 180×28 |
| `lblDetail` (compact) | 380×18 → 380×22 + ellipsis at creation |
| `lblServer` (compact) | + ellipsis |
| `lblAccount` | + ellipsis (AutoSize label; safe) |
| Compact `StatCol` cap/val | fixed 108px boxes, 8.5pt/14pt, ellipsis |
| `lblCardSub` | 150×48 + ellipsis |
| `lblSrvSub` | 136×32 at y68 (below tile row) + ellipsis (kept) |
| `lblIPD` | 168×24; `lblRegD` 168×52 y148 |
| `lblSrvState`/`lblDetailD` | 20/36px heights + ellipsis at creation |
| `lblSessBig2`/`lblSessSince`/`lblDurD` | 30/20/20px + ellipsis |
| `lblMapSub` | AutoSize → fixed 420×20 + ellipsis |
| `lblAccD` | 176×34 → **176×44**; `accListD` y292→302, height 100→90 (fits: 302+90=392 < capLink y398 ✓) |
| sidebar help/`lblTestD` | + ellipsis |
| Mini `lblServer` | + ellipsis |

Remaining visible ellipsis (true overflow, accepted): dashboard session sub (`Download · Upload · HH:mm` > 168px card) and session-card title in cUse (`ترافیک نشست · Ses…` — FluentCard title paint, pre-existing). Both ellipsize long live text, not static labels.

## Motion (theme.cs helpers + breaker.cs wiring, 16ms ticks)

- `Theme.ReducedMotion()`: `SPI_GETANIMATION` (0x48) via P/Invoke `SystemParametersInfo` with `ANIMATIONINFO` struct; try/catch → animate. Cached once. (Note: `SystemInformation.MenuAnimation` does not exist in .NET Framework WinForms — first build failed CS0117; replaced with SPI call.)
- `Theme.FadeIn(Form)`: Opacity 0→1, 12 steps × 16ms (~200ms). Guarded by ReducedMotion. Timer disposed on finish and on form Disposed. Wired on Shown for Compact + Dashboard + Mini.
- `FluentButton` press: existing down +1px body shift kept; added state-layer tint overlay lerped 0→3 steps (16ms) on MouseDown/Up/Leave. Accent variant darkens toward `AccentHover` (alpha step 8/step), others black wash (10/step). Reduced-motion → instant step. Timer created in ctor, disposed in `Dispose(bool)`.
- Segmented mode cells (Compact `ModeCell`, Dashboard `DashModeCell`): **color fade 3 steps chosen over thumb slide** — cells are separate Panels at fixed x/w with exclusive selection owned by form-switching (clicking another cell hides this form), so a sliding thumb would need shared parent paint + cross-form state for little gain. Implemented: fill `Transparent→AccentWeak`, edge `Stroke→Accent`, text `Text2→Accent` lerped 0→3 over 48ms via per-cell timer (disposed on Disposed). Note: fade only visibly plays on the cell already selected at paint time (fade starts at 3); unselected→selected transition happens across forms, so practical effect is subtle. Honest tradeoff: cheap, no behavior change.
- `PowerToggle` toggle pulse: existing pulse timer reused. On `IsOn` change (and not reduced-motion), `pulseStep` 0→12 (~200ms at 50ms tick): overshoot ring +6px decaying, alpha `(90*(1-t)^2)`. Timer kept alive during pulse via `UpdateTimerState`. Mini (<60) clamped inside bounds. No new timers/loops.

No infinite decorative loops added (existing PulseDot/PowerToggle halo/progress ring only).

## Build + screenshots

- `build.ps1` exit 0. Size 377,856 bytes. Warnings: 2 pre-existing CS0414 (`syncingAccounts`/`syncingD`).
- Isolated exe `%LOCALAPPDATA%\Temp\ab7d`, screenshots via window-rect capture:
  - `task7d-compact.png` (426×1033) — tiles aligned top row; captions full ("دانلود · Download", "آپلود · Upload", "تأخیر · Latency") no ellipsis; values below; buttons IconMd glyphs proportional (Add +, Paste link, Test check, Restore, Re-register all inside body); power ON filled blue.
  - `task7d-dashboard.png` (1206×829) — metric tiles 32px tinted, glyphs centered; captions fit; values not clipped (second row moved below tile); server sub fits; nav glyphs IconMd aligned; sidebar `lblAccD` two lines visible, accList below fits.
  - `task7d-mini.png` (300×112) — glyph-only power intact; labels fit.
- Smoke: all three modes launched alive (compact plain, `--dashboard`, `--mini`).

Iteration notes: first screenshots showed compact tile+caption horizontal overlap ellipsis and dashboard value-under-tile crowding; fixed by stacked compact layout + value-below-tile dashboard layout (above), re-verified.

Commit: see git log (`feat(win): polish2 proportion — icon tokens, text fit, motion`).

## Polish 2 review fixes (M1/M2/L2-L4 + lblIP)

- M1 DELETE dead mode fade: Compact `ModeCell` (`sel[]` never mutated, `ft` never Started) + Dashboard `DashModeCell` (same). Removed timers, `fade[]`, lerp paint; instant endpoint paint kept (selected: AccentWeak fill/Accent edge/Accent bold text; unselected: Transparent/Stroke/Text2 regular). Removed `LerpColor`+`LerpColorPub` (grep: zero callers), empty `p.Click` handler. Destination form `FadeIn` (Shown) covers transition.
- M2 textbox corners: `FluentTextBox.CornerEraseColor()` walks parents — `FluentCard` -> `Theme.Card` (card face; FluentCard BackColor=Transparent would erase transparent), else first opaque BackColor, fallback `Theme.Card`. Erase brush uses it. Screenshot-verified: txtLink corners now Card white, no square CardAlt corner pixels.
- L2 dead code removed (grep-verified zero callers): `Theme.RadSeg` (theme.cs), `CardGlyph(...,out,out,out)` overload (only delegating overload; 4 callers use 3-arg), `icKind()` identity (inline `Theme.IconGlyph(iconKind)`), `LerpColorPub` (M1).
- L3 literal radius `8` -> `Theme.RadBtn` at 5 RoundRect sites (compact header mark, compact StatCol tile, mini mark, dashboard sidebar mark, dashboard CardGlyph tile). Grep: no `RoundRect(..., 8)` literals remain.
- L4 comment fix only: PowerToggle pulse comment ~200ms -> ~600ms (13 ticks x 50ms timer; pulseStep 0..12). Pulse feel unchanged (owner-judged).
- L1 dashboard caption box overhang: left as-is (invisible box, no visual defect) per brief.
- lblIP truncation "not fo...": chose 15pt->14pt + box 180->188px (btnRecheck untouched at x208; box right edge 208 meets button edge, no overlap — screenshot-checked). Note: UpdateUi re-derives font via `FontAuto(text, lblIP.Font.Size,...)` so 14pt sticks; remaining ellipsis on "not found" is the bilingual string at 14pt in 188px (dark extent 30..197px, ~7px wider than old 180px@15pt) — real IPs (shorter) fit comfortably now.

Verify: `build.ps1` exit 0 (376,832 bytes; 2 pre-existing CS0414). Screenshots: `fix7d-compact.png` (+txtlink/ip crops), `fix7d-dashboard.png`, `fix7d-mini.png` — dash mode cells instant endpoint paint correct (Dashboard selected Accent), compact segment selected correct, mini intact. Smoke: all 3 modes launched alive.
