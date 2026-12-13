# Polish 4C — light halo fix + accounts relocation + dark contrast (task-9c)

**Branch:** plan-windows-ui-redesign · **Base HEAD:** ec8c759
**Scope:** `apps/win/theme.cs` + `apps/win/breaker.cs` only. C# 5 throughout. No logic changes (account handlers identical, relocated).

## 1. Light halo fix (theme.cs)
- `DrawCardShadow` rewritten asymmetric: layers (side/bottom/yoff/alpha) = (2,6,3,18), (3,10,7,12), (4,14,12,8); top expansion 0; radius grows by side exp. Rect: `X-side, Y+yoff, W+2*side, H+bottom-yoff`.
- `ShadowPadBottom` 10 → 16 (bottom exp 14 must fit inside control bounds or it clips as a hard line at the face bottom).
- `CardEdgeLight` alpha 20 → 12 (spec: rgba(15,23,42,.05)-ish).
- `FluentCard.Padding` already derives from the pad constants — bottom padding grows automatically; all card children are absolute-coord (no padding-laid children found), so only the face inset changed. Dashboard middle-row cards h 218 → 224 and bottom row 196 → 200 so footer labels stay inside the face with the +6 bottom pad (see screenshots).

## 2. Accounts relocation + compact sizing
### Compact
- Rows 52h → **44h**, pitch 58 → **50** (`SyncAccountCombo` site).
- `accList` 352×116 → 352×100 (2 rows visible). Card 380×320 → **380×288** (−32).
- Inner Y reflow (preserve gaps): lblAccount 48→44, accList (14,62), capLink 166, field row y184 h34 (txt/paste/add), help 220, test button (16,236,348,30).
- Following controls shifted −32: noteBar `y+324` → `y+292`; IP block base `y+360` → `y+328` (capIP/lblIP/lblReg/btnRecheck/lblSession/btnRestore/lblDetail/errBar all absolute from that base).
- `AccountRow` paint is height-adaptive (`compact = Height <= 46`): avatar 32 → **28** centered, label y+7/h19 → **y+4/h18** (10.5pt), sub y+28/h15 → **y+23/h14** (8.5pt), trash 32 → 28, ident/textX adjusted. 52h path unchanged.

### Dashboard
- Bottom row reflowed (form 1200, content 228..1180):
  - Traffic: (228,416,412,196) → **(228,416,356,200)**; chart 380×120 → 324×120; `cChartWidth()` 412 → 356 (lblChartMax right-anchor follows).
  - ServerPerf: (652,416,320,196) → **(596,416,288,200)**; track/barFill/state/detail widths 288 → 256; lblDetailD y148/h36 → y146/h34.
  - **Accounts card (new)**: (896,416,284,200), title `UiText.Accounts`, ends 1180 ✓ gap 12 after Perf (596+288=884+12=896 ✓).
- Moved controls (from sidebar → Accounts card, handlers unchanged):
  - `lblAccD` → (16,34,252,14) 8.5pt, BackColor Card; text now single-line (`Replace("  ·  ","  ·\n")` dropped in `UpdateFromState`, ellipsis on).
  - `accListD` → (16,50,252,48) Card bg; `SyncDashCombo` retargeted (rows 244×44, pitch 50; none-label bg SideBg → Card).
  - `txtLinkD` → (16,102,150,32), Enter → AddDashLink (same).
  - Add button `bAddD` → (172,102,100,32) Accent; Click → AddDashLink (same).
  - `lblTestD` → (16,136,252,12) 8.5pt under field row.
  - Test button `bTestD` → (16,150,252,30); Click → `host.RunTestFromDashboard()` (same).
  - `BuildSidebarAccounts(Panel)` replaced by `BuildAccountsCard(FluentCard)`; sidebar call removed. Sidebar now: mark + title/tagline + 4 nav items + `lblSideStatus` footer only.
  - Lang refreshers for placeholder/buttons carried over; card title refreshed in the existing big refresher (`cAccCard.Title = UiText.Accounts`).
- **SessionTraffic card deleted**: `FluentCard cUse` creation, `cUseCard` field, `lblSessBig2`/`lblSessSince`/`lblDurD` declarations + creations, `uiT.Tick` lblDurD assignment, `UpdateFromState` assignments, refresher title line. Grep after: **0 refs** to `cUse|lSessBig2|lblSessSince|lblDurD` (only the explanatory comment mentions "SessionTraffic").
- FA mirror: card defined at right (896) in LTR coords; RightToLeftLayout mirrors it to bottom-left in FA (screenshot-verified).

## 3. Dark contrast + grays
Tokens (theme.cs `Apply`):
- Light `Bg` #EEF1F6 → **#E9ECF1**.
- Dark `Bg` #202020 → **#17191D**.
- Dark `Text2` #A3A3A3 → **#B5B5B5** (pair on CardAlt2 was 4.44 < 4.5).
- New token `AccentText`: dark **#7DB3FF**, light **#1D4ED8** — used wherever Accent is drawn as *text* on Card/AccentWeak surfaces.

WCAG ratios (computed, sRGB luminance; dark AccentWeak is alpha .15 over surface):

| Pair | Before | After | Verdict |
|---|---|---|---|
| Text2 dark on Bg #17191D | 6.46 (@#202020) | 8.58 (#B5) | ✓ |
| Text2 dark on Card #2B2B2B | 5.61 | 6.91 | ✓ |
| Text2 dark on CardAlt #323232 | 5.08 | 6.25 | ✓ |
| Text2 dark on CardAlt2 #3B3B3B | **4.44 ✗** | 5.46 | ✓ (raise was needed) |
| Text #FFF on CardAlt / Card | 12.82 / 14.16 | same | ✓ |
| Accent #2563EB text on AccentWeak-over-Card (#2A3348) | **2.44 ✗** | **5.86** (AccentText #7DB3FF) | ✓ |
| AccentText on AccentWeak-over-Bg (#19243C) | — | 7.19 | ✓ |
| AccentText on AccentWeak-over-CardAlt (#30394E) | — | 5.36 | ✓ |
| OnAccent #FFF on Accent #2563EB | 5.17 | same | ✓ |
| Accent as legend text on Card (dark) | **2.74 ✗** | 6.58 (AccentText) | ✓ |
| Ok/Info/Err/Warn dark on Card | 6.98 / 5.57 / 6.97 / 7.80 | same | ✓ |
| Accent light on AccentWeak #D9E4FC | **4.05 ✗** | **5.25** (AccentText #1D4ED8) | ✓ |
| Text2 light #5D5D5D on Bg #E9ECF1 / Card | 5.56 / 6.58 | same | ✓ |
| Text light #1B1B1B on Bg #E9ECF1 | 14.54 | same | ✓ |

Sites switched `Theme.Accent` → `Theme.AccentText` for text: Compact `ModeCell`, Dashboard `DashModeCell`, Settings `SegCell`, `LangSwitch.PaintCell` (theme.cs), chart legend `legDown`, download stat values (`StatCol` Compact + `MiniStat`).
Remaining `Theme.Accent` uses are fills/strokes/icons/sparklines (non-text), unchanged.
Hard-coded colors in breaker.cs paints: grep `FromHtml` → **none** (only `PulseDot` alpha fade over the token `Dot` color). `C("#…")` hex lives only in theme.cs palettes. Nothing to tokenize.

## 4. Verification
- **Build:** `powershell -ExecutionPolicy Bypass -File apps/win/build.ps1 -Out $TEMP/AtlanBreaker-polish4c.exe` → exit 0, 398,336 bytes (only pre-existing CS0414 `LangSwitch.hover`). Owner exe (pid 21032) never killed; confirmed still alive after.
- **Screenshots** (temp dirs, seeded `atlan-breaker.json` lang/theme, exe + icon.ico copied):
  - `ab4c-fa-light-compact.png` — cards: soft bottom shadow only, **no top/side dark halo**; account rows 44h compact (check/avatar/badges aligned), card ~32px shorter, no overlap/clip; selected row blue-check + pale fill readable.
  - `ab4c-fa-light-dashboard.png` — sidebar clean (nav + status only); Accounts card bottom-**left** (FA mirror) with list/field/Add/Test fitting inside face; Traffic 356 + Perf 288 + Accounts 284 row ends 1180.
  - `ab4c-en-light-dashboard.png` — EN: sidebar left, Accounts card bottom-right, everything inside faces.
  - `ab4c-fa-dark-dashboard.png` — dark #17191D bg visibly deeper; selected Dashboard segment text now pale blue (AccentText) on AccentWeak tint, readable; AccountRow selected fill/edge fine; Text2 side text brightened.
- Black bands in FA dashboard captures are the known screen-copy artifact over the desktop edge (same as 9B), not the app.

## 5. Concerns
1. Dashboard account list shows **one row** (48px viewport, 44px rows) — scrolls via wheel (FlatScrollPanel); second row peek removed for the tighter card. Compact shows 2 rows as specced.
2. Accounts card contents are tight to the new 16px bottom pad (test button ends y180 of 200 → face bottom 181); verified no overlap in all 4 captures.
3. Middle-row cards grew 218 → 224 and bottom row 196 → 200 (not 196) purely to keep footer labels inside the face after the bottom-pad increase; bottom row still ends at y616, errBar at 628.
4. `lblAccD` in Dashboard card is single-line ellipsis now (was 2-line in sidebar); full label still visible in Compact card (2-line there unchanged).

## Commit
See git log: `feat(win): polish4C halo fix, accounts card relocation, dark contrast` (this report committed with it).

## Fix round — Polish 4 review findings (2026-12-13)

**Scope:** `apps/win/theme.cs` + `apps/win/breaker.cs` only. C# 5 throughout. Temp-out build only; owner exe (pid 21032) never killed, confirmed alive after.

### 1. HIGH — LangSwitch mouse inverted in EN mode (theme.cs)
- Root cause: `FaOnRight = UiText.IsFa`; click handler mapped right cell → `SetFa(FaOnRight)`. In EN mode right cell returned `SetFa(false)` — clicking فارسی did nothing (already EN). Paint was correct (left=EN, right=فارسی, selected follows `UiText.IsFa`).
- Fix: removed `FaOnRight`; click mapping now absolute — left cell `SetFa(false)`, right cell `SetFa(true)` in both modes. Paint selected logic unchanged (verified in FA/EN screenshots: فارسی selected right in FA, EN selected left in EN).
- Live proof: EN-seeded Compact, synthetic click (mouse_event/SetCursorPos) on right half → `atlan-breaker.json` rewritten `lang:"en"` → `lang:"fa"`; post-click screenshot shows full FA UI with فارسی selected. Harness reliable this round.

### 2. MED — Compact Accounts card title never refreshed (breaker.cs)
- `accCard.Title` set once at construction; `accCardRef` stored, never read.
- Fix: refresher added at card creation (`accCard.Title = UiText.Accounts; accCard.Invalidate();`); `accCardRef` field deleted (now unused). Dashboard `cAccCard` title already had a refresher (kept).

### 3. MED — Container-level mirroring (breaker.cs `ApplyFormDirection`)
- Extended: `ApplyContainerDirection` walks each form's control tree (Compact host calls it for itself/mini/dash/settings via existing `ApplyFormDirection` sites) and sets `RightToLeftLayout` on descendant containers when FA.
- **Framework limit found by probe:** `RightToLeftLayout` exists only on `Form` in .NET Framework — `ScrollableControl`/`Panel` expose `RightToLeft` only (reflection-verified). Direct assignment does not compile (CS1061). Walk therefore uses reflection `TrySetRtlLayout`: sets the property where present (Form subclasses / future runtimes), no-op on plain Panels. Practical effect on this csc target: nested Panels keep LTR child coords, form-level flip still mirrors each container as a whole (the pre-existing behavior). No double-mirror artifacts possible on Framework; screenshots confirm FA sidebar/content layout unchanged and clean. If the app is ever retargeted to a runtime exposing Panel `RightToLeftLayout`, the walk activates automatically — skips below then matter.
- Skips (for that future activation + safety): `FlatScrollPanel` (scroll viewport), `AccountRow` (own paint mirrors), `LangSwitch` (fixed order), `TextBoxBase`/`FluentTextBox`, and the Perf-card `track`/`barFill` pair (named `track`/`barFill` this round) whose fill must stay anchored to the track edge. Hand-painted children (glyphs/charts/marks) have no child controls — flip is a no-op for paint, verified in screenshots (header mark, stat dividers, sidebar, accounts card all render correctly in FA).
- Child forms are separate Forms — each walked separately via existing `ApplyFormDirection(this/mini/dash/settingsForm)` calls.

### 4. LOW — Dashboard accounts viewport 1 row (breaker.cs)
- Chosen option: card 200h → **216h**, list 48px → **96px** (2 rows of 44h @ pitch 50), errBarD + lblElevD shifted +16 (628 → 644; bottom margin to 800 client still fine).
- Internals: lblAccD y34/14, list y50/96, field+Add y150/32, feedback y184/12, test button y196 — at full 30px it straddled the face bottom (screenshot-verified clip in FA+EN), so **test button squeezed to 19px** (ends y215, fully on-face). Trade-off: shorter test button; if owner wants full height, grow card to ~240 instead (noted in code comment). All controls kept; `RunTestFromDashboard` handler unchanged.

### 5. LOW — Violet dark contrast ~3.9:1 (theme.cs)
- Dark `Violet #9A6BF5` → **`#B394FF`**: 5.80:1 on dark Card `#2B2B2B`, 7.20:1 on Bg `#17191D`, 4.59:1 on CardAlt2 (computed, sRGB luminance).
- Light pair checked: `#9A6BF5` on white Card was only 3.62:1 → light `Violet` → **`#7C4DDB`**: 5.33:1 on white. Upload stat values/legend/sparkline use the token, so both modes now pass ≥4.5:1 for text use.

### 6. LOW — dead code
- `accCardRef` deleted (see #2). `cSessCard` nil-check comment branch (old line ~2067) removed. `cSessCard` field itself kept (still assigned; harmless, flagged for owner if they want it dropped too).

### Verification
- **Build:** `powershell -ExecutionPolicy Bypass -File apps/win/build.ps1 -Out $TEMP/AtlanBreaker-polish4fix.exe` → exit 0, 399,360 bytes (only pre-existing CS0414 `LangSwitch.hover`). Owner exe pid 21032 alive after.
- **Screenshots** (temp dirs, seeded `atlan-breaker.json`, exe + icon.ico copied):
  - `ab4fix-fa-dash2.png` — FA dark dashboard: sidebar right, nav/icons right, LangSwitch top-left «EN | فارسی» فارسی selected, accounts card bottom-left with row + field/Add + test button on-face.
  - `ab4fix-en-dash2.png` — EN dark dashboard: sidebar left, EN selected in pill, accounts card bottom-right, everything inside faces.
  - `ab4fix-fa-compact.png` — FA dark compact: mirrored, single-lang Persian, فارسی selected; accounts title «حساب‌ها» present.
  - `ab4fix-en-light-compact.png` — EN light compact: **halo unchanged** (soft bottom shadow only, no top/side dark halo); EN selected; violet upload value darker for contrast.
  - `ab4fix-after-click.png` — post-click FA frame from the live EN→FA click test (see #1).
- No `final` keyword slips; C# 5 only (reflection helper uses classic syntax).

### Concerns
1. Container mirroring is a **no-op for nested Panels on .NET Framework** (property is Form-only) — walk + skips are in place and activate automatically if retargeted; today the form-level flip carries FA mirroring, as before. Owner may want true nested RTL (e.g. sidebar-internal flip) via manual coordinate mirroring later — larger change, out of this fix scope.
2. Dashboard test button is 19px tall to fit the 216h card with a 96px list; full-height option is card 240h (one-line change, noted in code).
3. `LangSwitch.hover` CS0414 warning pre-existing, untouched.

---

## Fix round 2 — dashboard bottom row 240h alignment + test button inside face (2026-12-13)

**Scope:** `apps/win/breaker.cs` only. C# 5. Temp-out build only; owner exe (pid 21032) never killed, confirmed alive after.

### Defect (reviewer finding)
Accounts card 216h vs Traffic/Perf 200h → ragged bottom row; test button y196 h19 ends 215, hanging 16px past face bottom (216-17=199). Straddle.

### Fix
- All three bottom-row cards → **240h** (Traffic `Card(228,416,356,240)`, ServerPerf `Card(596,416,288,240)`, Accounts `Card(896,416,284,240)`); bottoms align at y656.
- `errBarD`/`lblElevD` 644 → **668** (= 416+240+12) at both init and `UpdateFromState` right-anchor assignment (anchor `1180-Width` kept); sidebar `lblSideStatus` y742 unchanged.
- Accounts internals reflowed for face bottom 223: `lblAccD` (16,40,252,18); `accListD` (16,62,252,96) ends 158; field row y166 h36 ends 202 — txtLinkD 112 + Add 84 + test icon-button 40 (gaps 6/8), right edge 264 = inner margin; `lblTestD` (16,198,252,16) ends 214, 9px above face bottom. Full-width test row (lbl 18 + list 94-96 + field 36 + test 32 + gaps 8 = 204) exceeds available 187, so test became icon-only three-across.
- Icon-only paint verified, no theme.cs change needed: `FluentButton` empty-Text branch (theme.cs ~793-812) already draws `IconKind` glyph centered; `"test"` → `\uE73E` (`IconGlyph` ~407). `bTestD.Text=""`, `IconKind="test"`, `AccessibleName=UiText.TestConn`, ToolTip set + refreshed on lang switch.
- Reviewer nit: write-only `cSessCard` field + assignment deleted (grep verified zero reads before removal).

### Verification
- **Build:** `powershell -ExecutionPolicy Bypass -File apps/win/build.ps1 -Out $TEMP/AtlanBreaker-polish4fix2.exe` → exit 0, 399,360 bytes (only pre-existing CS0414 `LangSwitch.hover`). Owner exe pid 21032 alive after.
- **Screenshots** (temp dirs, seeded `atlan-breaker.json`, exe + icon.ico copied):
  - `ab4fix2-fa-dash.png` — FA dark: bottom row aligned, Accounts bottom-left (mirrored) with field/Add/test icon-button inside face, check glyph visible.
  - `ab4fix2-en-dash.png` — EN dark: Traffic/Perf/Accounts aligned at same bottom, Paste/Add/test row inside Accounts face.
  - `ab4fix2-fa-dashlt.png` — FA light: same alignment + icon button legible; black bands = known screen-copy artifact over desktop edge, not app.

### Concerns
1. Test action is now icon-only (plus tooltip/accessible name) to fit three-across; full-text label lost in Dashboard (Compact keeps full button).
2. `lblTestD` ends 214 vs face bottom 223 — 9px margin, tightest element in card.
3. Traffic and Perf cards gain 40px dead space at bottom (chart height unchanged 120).
