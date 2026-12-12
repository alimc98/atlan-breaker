# Windows UI Fluent Redesign Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Reskin `apps/win/breaker.cs` (Compact/Dashboard/Mini) with Fluent design tokens, dark/light auto theme, bilingual Persian UI — zero behavior change.

**Architecture:** New `theme.cs` file holds the `Theme` token class (dark/light palettes resolved from Windows `AppsUseLightTheme`), `UiText` bilingual string mapping, and shared Fluent controls (`FluentButton`, `FluentCard`, `StatusChip`, `InfoBar`, `ProgressRing`, `PowerToggle`, `NavItemPanel`). `breaker.cs` forms are rewritten to consume tokens/controls; `AtlanCore`/`AppState`/`StateService` and all service logic stay byte-identical. Single-file build via `csc` listing both sources.

**Tech Stack:** C# WinForms (.NET Framework 4.x csc), custom GDI painting, Vazirmatn embedded font (existing), PowerShell build script.

**Spec:** docs/superpowers/specs/2026-12-12-windows-ui-redesign-design.md

## Global Constraints

- Presentation only: `AtlanCore` (breaker.cs line 58), `AppState` (line 518), `StateService` (line 554) and all logic in `CompactForm.TogglePower/RestoreDns/QueueRefresh` are NOT modified.
- Build: `csc.exe` from `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\`, references System, System.Drawing, System.Windows.Forms, System.Web (JavaScriptSerializer). Output single exe `AtlanBreaker.exe`.
- Font files: `Vazirmatn.ttf` embedded as resource `AtlanFont.ttf` (same pattern as gui.cs).
- Dark mode default; light when `HKCU\...\Themes\Personalize\AppsUseLightTheme == 0`... inverted: light theme value 1 = light. Read at startup; fallback dark.
- Bilingual: Persian heading + English technical term. `StateService` English strings unchanged; UI maps via `UiText`.
- Verify each task: compile clean + launch mode + owner screenshot check.

---

### Task 1: Theme tokens + build script

**Files:**
- Create: `apps/win/theme.cs` (~200 lines: `Theme` class with static `Colors` per mode, `IsDark`, `Load()` reading registry, `C(string)` hex helper, radius/spacing constants)
- Create: `apps/win/build.ps1`
- Modify: none in breaker.cs yet (theme.cs compiles standalone with a stub Main? No — compile together with breaker.cs after Task 2 wiring; Task 1 verifies theme.cs parses via csc /target:library)

**Interfaces:**
- Produces: `Theme.Bg, Theme.Card, Theme.CardAlt, Theme.Stroke, Theme.Text, Theme.Text2, Theme.Accent, Theme.AccentHover, Theme.OnAccent, Theme.Ok, Theme.OkWeak, Theme.Warn, Theme.WarnWeak, Theme.Err, Theme.ErrWeak, Theme.Info, Theme.Bar` (Color), `Theme.IsDark` (bool), `Theme.RadCard=8, Theme.RadBtn=4, Theme.RadInput=4`, `Theme.Font(float, FontStyle)` returning Segoe UI Variable→Segoe UI fallback chain, `Theme.FontFa(float, FontStyle)` Vazirmatn when loaded else same fallback.

- [ ] **Step 1: Write theme.cs** with both palettes:

Dark: Bg `#202020`, Layer `#2B2B2B` (Card), CardAlt `#323232`, Stroke `Color.FromArgb(23,255,255,255)`, Text `#FFFFFF`, Text2 `#A3A3A3`, Accent `#60A5FA`, AccentDeep(dark hover) `#3B82F6`, OnAccent `#0B2A4A`→ white text on accent: use `#FFFFFF` on `#2563EB`... Atlan accent in dark: fill `#2563EB`, hover `#1D4ED8`, text white. Ok `#6CCB5F`, OkWeak `rgba(108,203,95,.16)`, Warn `#F7B500`, WarnWeak tint, Err `#FF99A4`, ErrWeak `#44272A`, Info `#60A5FA`.

Light: Bg `#F3F3F3`, Card `#FFFFFF`, CardAlt `#F9F9F9`, Stroke `Color.FromArgb(20,0,0,0)`, Text `#1B1B1B`, Text2 `#5D5D5D`, Accent `#2563EB`, AccentHover `#1D4ED8`, OnAccent `#FFFFFF`, Ok `#107C10`, OkWeak `#E6F4EA`, Warn `#9D5D00`, WarnWeak `#FFF4CE`, Err `#C50F1F`, ErrWeak `#FDE7E9`.

- [ ] **Step 2: Registry read** — `Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")`, value `AppsUseLightTheme` (int: 1=light, 0=dark). Wrap try/catch → dark.
- [ ] **Step 3: Write build.ps1** — params `-Out` default `AtlanBreaker.exe`; finds csc at Framework64\v4.0.30319; embeds font: `/resource:Vazirmatn.ttf,AtlanFont.ttf`; compiles `breaker.cs theme.cs`; `/win32icon:icon.ico` when file exists; references as above. Prints output path + size.
- [ ] **Step 4: Verify** — `csc /target:library theme.cs` → no errors. `powershell -File apps/win/build.ps1` with breaker.cs still Ink-based → but breaker references Ink only, theme unused → compile all together must succeed (theme.cs standalone class, no conflicts).
- [ ] **Step 5: Commit** `feat(win): Fluent Theme tokens + build.ps1`

### Task 2: Shared Fluent controls in theme.cs

**Files:**
- Modify: `apps/win/theme.cs` (append controls)
- Modify: `apps/win/breaker.cs` — delete `Ink` class in favor of alias shims so untouched paint code compiles during migration: `static class Ink { public static Color Bg => Theme.Bg; ... }` mapping every used member (`Bg,Bg2,Card,Elev,Line,Blue,Cyan,Violet,Ok,Warn,Err,Tx,Tx2,OkWeak,AccentDeep,AccentLight,BgTop,Surface1,Surface2,Surface3,HiTop,HiEdge,GlowBlue,Shadow,WhiteBtn`). Map: Bg2→CardAlt, Elev→CardAlt2, Line→Stroke, Blue→Accent, Cyan→Ok? No: Cyan used for download line; map Cyan→Accent, Violet→Info purple `#9A6BF5`→ keep as Theme.Violet, Tx2→Text2, OkWeak→OkWeak, AccentDeep→Accent, AccentLight→Accent, BgTop→Bg, Surface1→Card, Surface2→CardAlt, Surface3→StrokeStrong, HiTop/HiEdge→Stroke, GlowBlue→Accent(60%), Shadow→black 20%, WhiteBtn→Card. This keeps app runnable mid-migration. Final task removes shims.

**Interfaces:**
- Produces controls used by Tasks 3-5:
  - `FluentButton : Button` — `Variant` enum (Accent/Standard/Subtle), radius 4, 1px stroke, hover/pressed/disabled tints from Theme, focus ring, optional `IconKind` (reuse DarkBtn kinds: add/link/test/restore).
  - `FluentCard : Panel` — paints Card fill + Stroke + radius 8; properties `Title` string drawn top-left; child Controls normal.
  - `StatusChip : Control` — `SetState(bool on, bool any, bool hasAdapters)`; paints pill (CardAlt fill, stroke), dot (Ok/Warn/Text2/Err), text from `UiText.StatusFull(on,any,has)`.
  - `InfoBar : Panel` — `ShowError(string)`, `ShowWarn(string)`, `ShowOk(string)`, `Clear()`; paints tinted bg by Theme.ErrWeak/WarnWeak/OkWeak; height 36 single line ellipsis; icon glyph `i`/`!` circle.
  - `ProgressRing : Control` — indeterminate arc rotating via timer (50ms), `Start()/Stop()`, diameter property.
  - `PowerToggle : Control` — replaces PowerBtn visuals: circle 120px, off=CardAlt+stroke+Text2 glyph, on=Accent fill+white glyph, busy=ring overlay, hover lift 1px. API same as PowerBtn: `IsOn, Busy, SetPulse(bool)`, click event via Control.Click.
  - `NavItemPanel : Panel` — `Text`, `Selected`; paints accent left bar 3px + CardAlt fill when selected.
  - `FluentTextBox : TextBox` — radius paint like LinkTextBox but Theme colors, placeholder support (reuse `RealText`).

- [ ] **Step 1:** Add controls to theme.cs (each ~40-80 lines paint code). All colors from Theme. No gradients except subtle button hover tint (flat fills per Fluent).
- [ ] **Step 2:** In breaker.cs replace `Ink` class body with shim (keep class name). Compile + launch compact: new palette visible everywhere (flat dark Fluent-ish), buttons still DarkBtn gradients (acceptable interim).
- [ ] **Step 3:** Screenshot compact dark. Owner quick check.
- [ ] **Step 4: Commit** `feat(win): Fluent shared controls + Ink shim migration`

### Task 3: Bilingual UiText + strings migration

**Files:**
- Modify: `apps/win/theme.cs` (add `UiText` static class)
- Modify: `apps/win/breaker.cs` — replace user-visible literals in forms only (Compact/Dashboard/Mini paint+labels); service strings untouched.

**Interfaces:**
- Produces:
  - `UiText.StatusFull(bool on,bool any,bool has)` → has=false: «آداپتر شبکه پیدا نشد · No adapter»; on: «متصل · Connected»; any: «بخشی فعال است · Partial»; else «قطع · Disconnected».
  - `UiText.StatusShort(...)` mini: on «متصل», any «جزئی», else «قطع».
  - Constants: `Connect = "اتصال DNS · Connect"`, `Disconnect = "قطع اتصال · Disconnect"`, `Restore = "بازگردانی DNS قبلی · Restore previous DNS"`, `ReRegister = "ثبت دوباره IP · Register IP again"`, `TestConn = "تست اتصال · Test connection"`, `AddAccount = "افزودن · Add"`, `Paste = "چسباندن · Paste"`, `AccountLink = "لینک حساب · Account link"`, `Accounts = "حساب‌ها · Accounts"`, `PublicIP = "آدرس عمومی این خط · Public IP"`, `Session = "ترافیک نشست · Session"`, `Download = "دانلود · Download"`, `Upload = "آپلود · Upload"`, `Latency = "تأخیر · Latency"`, `Server = "سرور · Server"`, `Connection = "اتصال · Connection"`, `QuickActions = "اقدام سریع · Quick actions"`, `TrafficOverview = "نمای ترافیک · Traffic"`, `ServerPerf = "عملکرد سرور · Server"`, `Dashboard/Compact/Mini` bilingual, `NoAccountYet`, `LinkHelp`, `ElevatedNote`, `NeedsAdmin`.
  - `UiText.MapServiceMessage(string)` — maps known StateService English messages (RegMsg/TestMsg/Error prefixes) to bilingual via prefix match; unknown → original.

- [ ] **Step 1:** Write UiText with full table in theme.cs.
- [ ] **Step 2:** Replace literals in CompactForm ctor + UpdateUi assignments, DashboardForm, MiniForm. Keep technical values (IP, host, Mbps) as-is.
- [ ] **Step 3:** Compile; launch all 3 modes; screenshot; check clipping (Persian in fixed-width labels — widen where needed, AutoSize labels preferred).
- [ ] **Step 4: Commit** `feat(win): bilingual Persian/English UI strings`

### Task 4: CompactForm reskin

**Files:**
- Modify: `apps/win/breaker.cs` CompactForm (ctor layout 1105-1275, ModeCell, StatCol, UpdateUi, SyncAccountCombo)

**Interfaces:**
- Consumes: Theme, FluentButton, FluentCard, StatusChip (replace chip Panel+PulseDot+lblStatus), InfoBar (replace lblErr), PowerToggle (replace PowerBtn), FluentTextBox (replace LinkTextBox), AccountRow restyled via Theme (shared class paint update).
- Produces: same public surface (`TogglePower, RestoreDns, QueueRefresh, ShowMini/ShowDashboard/FocusCompact, SwitchAccountFrom...`) unchanged.

- [ ] **Step 1:** Header → Fluent: mark square accent radius 8 (keep pulse glyph), Title «اتلس بریکر · Atlan Breaker» 14 semibold, subtitle `plus.atlanbr.ir` caption Text2. Header bottom stroke.
- [ ] **Step 2:** StatusChip instance replaces chip panel; UpdateUi calls `chip.SetState(...)` + timer label stays.
- [ ] **Step 3:** PowerToggle replaces PowerBtn (same Location/Size adjustments: 156→140 circle inside 156 box).
- [ ] **Step 4:** Stats panel → FluentCard radius 8, three StatCol with Theme colors (Download=Accent, Upload=Violet keep, Ping=Ok), dividers Stroke.
- [ ] **Step 5:** Account card → FluentCard; rows restyled (AccountRow paint: Card/Selected=AccentWeak bg + accent check circle); FluentTextBox+FluentButtons (Add=Accent, Paste/Test=Standard); lblNoteMsg → InfoBar (Ok/Err variants) under account card.
- [ ] **Step 6:** IP block + Restore button (Standard), Register (Standard); lblErr → InfoBar error (height reserved 0 when empty — collapse).
- [ ] **Step 7:** Mode segmented cells → NavItemPanel-style Fluent segmented (radius 4 group, selected=AccentWeak+Accent text).
- [ ] **Step 8:** BackColor=Theme.Bg flat (drop gradient Paint), header CardAlt.
- [ ] **Step 9:** Compile, launch compact dark+light, screenshots, owner check. Keyboard Ctrl+Enter still toggles.
- [ ] **Step 10: Commit** `feat(win): Compact mode Fluent reskin`

### Task 5: DashboardForm reskin

**Files:**
- Modify: `apps/win/breaker.cs` DashboardForm (1867-2040), SparkCtrl (1755), ChartCtrl (1786), MapCtrl (1825)

**Interfaces:**
- Consumes: Theme, FluentButton, FluentCard, StatusChip, InfoBar, NavItemPanel, FluentTextBox.
- Produces: same host-driven API (`UpdateFromState, ApplySavedPos`).

- [ ] **Step 1:** Sidebar → Theme.CardAlt bg + right stroke; brand block same mark; nav items → NavItemPanel (داشبورد selected, compact/mini click handlers preserved); accounts section restyled labels bilingual; status footer caption.
- [ ] **Step 2:** Topbar: StatusChip replaces chip panel; timer; segmented mode cells → Fluent segmented 3.
- [ ] **Step 3:** Metric cards → FluentCard radius 8; check icon accent circle; values 20 semibold Theme.Text; sparklines colors Theme.Accent/Violet/Info; captions Text2.
- [ ] **Step 4:** Middle row: Session FluentCard; Map card → FluentCard with MapCtrl colors from Theme (dots StrokeStrong, lines Accent/Violet, center Ok); tip box FluentCard mini; QuickActions FluentButtons (Connect=Accent dynamic text bilingual, Restore/Register=Standard).
- [ ] **Step 5:** Bottom row: Traffic FluentCard + ChartCtrl grid Theme.Stroke, series Accent/Violet, legend dots; ServerPerf FluentCard + progress track CardAlt, fill Ok/Err by ping; SessionTraffic FluentCard centered values.
- [ ] **Step 6:** lblErrD → InfoBar across content width; elevation note caption bottom-right.
- [ ] **Step 7:** Compile, launch dashboard dark+light, screenshots, keyboard Ctrl+1/D3 checks.
- [ ] **Step 8: Commit** `feat(win): Dashboard mode Fluent reskin`

### Task 6: MiniForm + painters polish, remove Ink shim

**Files:**
- Modify: `apps/win/breaker.cs` MiniForm (1601-1752), SparkCtrl/ChartCtrl/MapCtrl colors final, delete `Ink` shim class + any remaining `Ink.` references → Theme accessors; delete obsolete `DarkBtn`, `PowerBtn`, `LinkTextBox` if fully replaced (keep if referenced anywhere — grep first).

**Interfaces:**
- Consumes: Theme, PowerToggle mini variant (small circle button painted, reuse PowerToggle with Size 38).

- [ ] **Step 1:** MiniForm reskin: FluentCard-like paint (radius 12, Card fill Theme.Card, Stroke), mark accent 8, dot colors Theme, power = small PowerToggle, glyph buttons Subtle hover; labels bilingual short; stats colors Theme.
- [ ] **Step 2:** SparkCtrl/ChartCtrl/MapCtrl: remove hard-coded hex (`#1D3355`, `#0B1526`, `#27426B`) → Theme tokens; BackColor=Transparent.
- [ ] **Step 3:** Grep `Ink\.` → zero hits; remove shim; grep obsolete classes → delete unused.
- [ ] **Step 4:** Compile clean, launch all modes both themes, full regression pass (spec checklist): elevation prompt path (skip actual UAC on owner machine? owner verifies), toggle, restore, account add/switch/remove, test connection, tray menu, mode keys, last-mode restore, window pos save.
- [ ] **Step 5: Commit** `feat(win): Mini reskin + remove Ink shim`

### Task 7: Final verification + handoff

**Files:**
- Modify: none expected; fix-only commits if owner finds clipping.

- [ ] **Step 1:** Fresh build via build.ps1; exe size sanity.
- [ ] **Step 2:** Owner visual pass: 3 modes × dark/light screenshots. Fix clipping/padding in follow-up commits.
- [ ] **Step 3:** Regression checklist walk-through with owner (connect/disconnect on real adapter, account flows).
- [ ] **Step 4:** Update project memory (topology file note: windows UI phase done; next Android spec).
- [ ] **Step 5: Commit** fixes as needed `fix(win): ...`

---

## Self-review (author)

- Spec coverage: design system→T1/T2; controls→T2; bilingual→T3; Compact→T4; Dashboard→T5; Mini→T6; build script→T1; verification→T7 + per-task. DWM rounding: add in T6 Step 0? Spec says best-effort — insert small helper in theme.cs Task 2 (DwmSetWindowAttribute 33, try/catch) applied in each form Shown. (Add during T2.)
- No placeholders: all steps concrete with files/lines.
- Type consistency: control APIs defined once in T2, consumed T4-T6.
