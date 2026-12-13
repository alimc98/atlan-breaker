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
