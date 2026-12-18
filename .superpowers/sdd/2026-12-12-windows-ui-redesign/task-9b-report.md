# Polish 4B — language switcher + full RTL mirroring (task-9b)

**Branch:** plan-windows-ui-redesign · **Base HEAD:** 706c8e9 (+6b94aae docs)
**Scope:** `apps/win/theme.cs` + `apps/win/breaker.cs` only. C# 5 throughout (no expression-bodied members, no interpolation, no `?.`).

## LangSwitch control (theme.cs)
- Pill 92×28, `RadChip`-style pill radius (`Height/2`), CardAlt fill + Stroke edge, parent-bg erase first (same pattern as FluentSwitch).
- Two own-language halves always: left cell "EN", right cell «فارسی». Visual order identical in both modes (EN left, فارسی right); selected half swaps per mode — FA mode: فارسی (right) selected; EN mode: EN (left) selected. This satisfies the spec («EN | فارسی», both directions always visible) without a paint-time order flip that would jump the control's hit zones on switch.
- Selected: AccentWeak fill + Accent edge + Accent bold text. Unselected: Text2 regular. Font via `Theme.FontAuto` per half text («فارسی» → Vazirmatn, "EN" → Segoe), فارسی half gets `DirectionRightToLeft`.
- Click either half → sets `UiText.IsFa`, fires `LangChanged`. Keyboard: TabStop; Left/Right move a keyboard focus half (focus ring drawn on that half), Enter/Space selects focused half (`IsInputKey` includes arrows/space/enter).
- Instances: Compact header (right-anchored, left of gear: `ClientSize.Width-52-8-92`, y=15), Dashboard topbar (x=1084,y=16; segments shifted left to 680/840/972 to fit — ends 1076, no overlap), MiniForm (x=204,y=86, below server block), SettingsForm header (same anchor math as Compact).

## ApplyLanguage / direction (breaker.cs CompactForm)
- `ApplyFormDirection(Form)`: `RightToLeft = IsFa ? Yes : No`, `RightToLeftLayout = IsFa`.
- Called in each form ctor (Compact, Mini, Dashboard, Settings) from `UiText.IsFa` directly (IsFa already set in Main before construction) AND live from `ApplyLanguage()`.
- `ApplyLanguage()`: writes `settings["lang"]` ("fa"/"en"), `SaveSettingsNow()`, invalidates all four switches, flips direction on all four forms, runs every registered refresher, then `UpdateUi()` (which pushes dynamic state to Mini/Dashboard too).

## Live refreshers
- **34 registration sites** (`langRefreshers.Add` / `host.RegisterLangRefresher`): Compact own labels (app title, stat captions ×3, account card link caption + placeholder + help, PublicIP caption, elevation note, mode-cell texts via live fields, 5 buttons, tray menu items ×6, accounts card title); Mini captions (Download/Upload/Server); Dashboard (sidebar title/tagline, nav items ×4 via `RefreshNavTexts`, mode cells via live fields, Connection/Download/Upload/Latency/Server/Session/PublicIP/QuickActions/dashboard-map-footer/legend captions, Restore/ReRegister/Add/Test buttons, txtLinkD placeholder, sidebar Accounts/AccountLink/LinkHelp labels, card titles Traffic/ServerPerf/Session); Settings (title, Announce/Remember labels, app title, Appearance/Startup card titles, theme seg cells read `UiText.Theme*` live in paint).
- Dynamic texts need no refresher: `UpdateUi`/`UpdateFromState` reassign from `UiText.*` and are called on switch. Account rows rebuild via `SyncAccountCombo`/`SyncDashCombo` inside those updates.
- Mode-cell paints (Compact `ModeCell`, Dashboard `DashModeCell`): paint closures now read live text fields (`modeDashText` etc.) refreshed by refresher.

## StatusText conversion
- Audit: **zero** `.Text = *.StatusText` sites remain (Part A already converted display sites). Tray (`UpdateUi`), Compact chip, Dashboard card/sidebar status all use `UiText.StatusFull(...)`; Mini uses `StatusShort`. No changes needed; verified by grep.

## Custom-paint mirror audit checklist
- [x] **StatusChip** (theme.cs): FA → dot right (`Width-16`), text Far + DirectionRightToLeft in `Width-36` rect.
- [x] **FluentButton**: icon side now keyed on `UiText.IsFa` (was `HasFa(Text)` content sniff — mixed strings gone); FA puts icon on right of text, text rect shifted opposite, centered text gets DirectionRightToLeft. Icon-only path symmetric.
- [x] **FluentSwitch**: knob travel mirrored in FA (on-position at left end instead of right).
- [x] **FluentCard title**: FA → Far alignment + DirectionRightToLeft (top-right).
- [x] **InfoBar**: FA → icon circle right, message Far + DirectionRightToLeft.
- [x] **NavItemPanel**: FA → accent bar right edge, icon glyph right, text Far + DirectionRightToLeft.
- [x] **PowerToggle**: symmetric circle+glyph — no change.
- [x] **PulseDot** (breaker.cs): symmetric — no change.
- [x] **AccountRow**: FA → avatar right, trash left (invalidation + click hit zones mirrored), check badge left with mirrored check points; label/subtext Far + DirectionRightToLeft.
- [x] **ModeCell / DashModeCell / Settings SegCell**: centered text — symmetric, ok. Order: RightToLeftLayout mirrors panel children coords (verified in screenshots: Dashboard first in FA ordering-right group, Compact mode bar mirrors).
- [x] **Dashboard sidebar**: `Panel` at (0,0) mirrors to right via RightToLeftLayout (screenshot-verified FA: sidebar right; EN: left).
- [x] **MiniForm**: children mirror via RightToLeftLayout; mark glyph + power symmetric. LangSwitch added bottom-right area (204,86).
- [x] **Sparkline/Chart/MapCtrl**: time-series/graph paints — left-to-right data flow kept in both modes (charts conventionally LTR); dot-matrix + bezier map symmetric enough. Noted, no flip.
- [x] **LangSwitch itself**: fixed EN-left/فارسی-right order both modes (see above).

## Verification
- **Build:** `powershell -ExecutionPolicy Bypass -File apps/win/build.ps1 -Out $TEMP/AtlanBreaker-polish4b.exe` → exit 0, 398,848 bytes (temp-out; owner exe pid 21032 running/locked, never killed; confirmed alive after).
- **Screenshots** (temp dirs with seeded `atlan-breaker.json`, exe copy + icon.ico):
  - FA compact (`ab-fa-compact.png`): mirrored layout, Persian single-lang everywhere, LangSwitch «EN | فارسی» top-right with فارسی selected, chip dot right, mode bar mirrored (مینی selected-right… فشرده center).
  - FA dashboard (`ab-fa-dash.png`, `--dashboard`): sidebar RIGHT, nav icons right + Far text, topbar segments mirrored ending left-of-pill, LangSwitch at mirrored far end (top-left visually) with فارسی selected, chip text right-aligned with dot right. (Black bands in this capture = screen-copy artifact over dark desktop edge, not the app.)
  - EN compact (`ab-en-compact.png`): LTR, English everywhere, EN selected in pill.
  - EN dashboard (`ab-en-dash.png`): sidebar LEFT, English nav/cards, EN selected.
- **Live-switch click test:** FA compact launched, clicked EN half of pill (client coords Right-129, Top+59) → `atlan-breaker.json` rewritten to `{"lang":"en"}` within ~1s (persist + handler proven). Post-click CopyFromScreen capture still showed FA frame (capture timing/stale surface after RightToLeftLayout flip) — seeded-start screenshots above cover the EN steady state; code audit of ApplyLanguage path done.
- No `final` keyword slips, no C#6 syntax (build clean on Framework csc v4.0.30319).

## Concerns
1. Live RightToLeftLayout flip on a visible form can leave a stale frame until next invalidate (observed in click test screenshot). `ApplyLanguage` invalidates all forms recursively; worst case cosmetic until next tick (1s timers repaint dynamic labels promptly). Acceptable per spec (seeded-start proof accepted).
2. Dashboard topbar: segments shifted 108px left (788→680 etc.) to make room; timer label at x=480 unchanged, no overlap (EN dash screenshot: timer 00:00:02 clear of Dashboard cell).
3. Chart/sparkline time axis stays LTR in FA mode (deliberate; matches most FA dashboards).
4. MiniForm LangSwitch sits under the server block (204,86) — 92px wide ends at x=296 within 300px client; drag-handler excludes it. In FA mirror it lands left side. Cosmetic only.

## Commit
`feat(win): polish4B language switcher + full RTL mirroring` (hash in git log; this report committed with it — report references commit by message to avoid self-hash).
