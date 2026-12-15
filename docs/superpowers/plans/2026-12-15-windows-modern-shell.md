# Windows Modern Shell Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rebuild the Windows app UI as a modern single shell (1080×672 sidebar + Dashboard/Settings pages) with Vazirmatn-only typography, a code-drawn vector icon set, a first-run onboarding gate that verifies the account link with the panel, a quick sun/moon theme toggle, cleaned-up single-language copy, and an actionable admin hint.

**Architecture:** Presentation rewrite inside the existing single-exe WinForms pipeline (`breaker.cs` + `theme.cs`, compiled by `csc` v4.0.30319). `CompactForm` stays the logic host (StateService, tray, timers, settings, language/theme plumbing, host-owned notice state); `DashboardForm` becomes the main shell with two pages; `OnboardingForm` gates first launch before the host is created; `MiniForm` and `AddAccountDialog` are restyled; `SettingsForm` and `MapCtrl` are removed. The only service change is a bug fix in `AtlanCore.LoadAccounts`.

**Tech Stack:** C# 5 (no newer syntax), .NET Framework 4 WinForms, GDI+ custom painting, embedded Vazirmatn (all weights already inside `apps/win/Vazirmatn.ttf`), PowerShell build/test scripts, `csc` only — no NuGet, no new resources.

**Spec:** `docs/superpowers/specs/2026-12-15-windows-modern-shell-design.md`

## Global Constraints

- C# 5 syntax only (`csc` v4.0.30319): no string interpolation, no `?.`, no expression-bodied members, no `nameof`, no auto-property initializers.
- Build during tasks: `powershell -NoProfile -ExecutionPolicy Bypass -File G:\dns ui\repo\apps\win\build.ps1 -Out "$env:TEMP\ab\build\AtlanBreaker.exe"` → exit 0, **0 warnings**. Final task builds the real `apps/win/AtlanBreaker.exe`.
- Working dir for git: `G:\dns ui\repo`, git exe `C:\Users\atlan\sdk\mingit\cmd\git.exe`. Commit by explicit path list. Branch: `plan-windows-ui-redesign` (tracks `breaker/plan-windows-ui-redesign`). Do not push.
- No new third-party libraries, NuGet packages, network assets, image resources, or DLLs. Only files compiled are `breaker.cs` and `theme.cs`; `Vazirmatn.ttf` and the four `assets\logo-*.png` stay as embedded resources.
- All user-visible strings live in `UiText` (FA + EN) — no bilingual "FA · EN" strings anywhere, no hard-coded literals inside forms. FA is default, EN via `IsFa=false`.
- Palette values stay as the contrast-verified tokens in `Theme.Apply` (surface tweaks only with ≥ 4.5:1 text contrast). Rules: no card/title exceeds its painted face (face = card inset by `ShadowPadTop 2` / `ShadowPadBottom 16`); every window fits 1366×728 including title bar; no text below 8pt; no Segoe UI for text; no Segoe Fluent Icons/MDL2 glyphs.
- `AtlanCore`, `AppState`, `StateService` stay byte-identical EXCEPT the `AtlanCore.LoadAccounts` fix in Task 1. Do not touch `gui.cs`, `main.go`, or internal Go packages.

## Test Harness (used by every visual task)

All screenshots and smokes run a **temp build** (`-Out "$env:TEMP\ab\build\AtlanBreaker.exe"`), never the repo exe. The harness already exists (do not commit it):

- `C:\Users\atlan\AppData\Local\Temp\opencode\ab\shot.ps1` — params `-Exe <temp exe> -Mode compact|dashboard|mini -Lang fa|en -Theme dark|light -Out <png> [-ExtraJson '<json>'] [-WaitMs 3500] [-Keep]`. Copies exe + sibling `icon.ico` + seeded `atlan-breaker.json` into `runs\<unique>\`, launches, captures the largest visible window via `PrintWindow`, saves PNG, kills process.
- `-ExtraJson` seeds settings keys, e.g. `-ExtraJson '{"accounts":["1234567890abcdef"],"active_account":0}'`.
- On this machine there is no network adapter path for the app, so the dashboard shows the "no adapter / not found" state; that is fine for layout checks. First-run flows are checked with `ExtraJson '{}'` for empty versus seeded accounts.
- Read PNGs with the `read` tool and inspect them visually before claiming a visual step passes. If image reading is unavailable in your environment, state that explicitly in your report and rely on code/pixel assertions — never claim a screenshot was visually verified.

---

### Task 1: LoadAccounts fix + Vazirmatn-only typography foundation

**Files:**
- Modify: `apps/win/breaker.cs` (`AtlanCore.LoadAccounts`, lines 410–441)
- Modify: `apps/win/theme.cs` (font section lines 380–617; new `FontWeight`, `Theme.Type`, scale constants; legacy font methods become Vazirmatn shims)

**Interfaces:**
- Consumes: existing `AtlanCore.LoadSettings()`, `AtlanCore.ParseToken()`, `AtlanCore.ReadToken()`.
- Produces:
  - `AtlanCore.LoadAccounts()` new behaviour: if `atlan-breaker.json` exists and deserializes to a dictionary, accounts come ONLY from its `accounts` key (array of tokens via `ParseToken`, or single string). Missing key / empty array → empty list. No raw-text regex over JSON. If the settings file is absent, legacy `ReadToken()` file is used when present. If the settings file exists but fails to parse (corrupt/legacy text), the old regex fallback over the raw text runs.
  - `enum FontWeight { Thin, ExtraLight, Light, Regular, Medium, SemiBold, Bold, ExtraBold, Black }` in `theme.cs`.
  - `Theme.Type(float size, FontWeight weight)` → cached Vazirmatn `Font`; selects family by weight: Thin→`Vazirmatn Thin`, ExtraLight→`Vazirmatn ExtraLight`, Light→`Vazirmatn Light`, Regular→`Vazirmatn` (Regular style), Medium→`Vazirmatn Medium`, SemiBold→`Vazirmatn SemiBold`, Bold→`Vazirmatn` + `FontStyle.Bold`, ExtraBold→`Vazirmatn ExtraBold`, Black→`Vazirmatn Black` (fallback `FontStyle.Bold` on base family if a weight family name is missing). Returns `new Font(FontFamily.GenericSansSerif, size)` only if Vazirmatn failed to load entirely.
  - Text scale helpers: `Theme.Display(float size)` = Bold, `Theme.Title(size)` = Bold, `Theme.Heading(size)` = SemiBold, `Theme.BodyStrong(size)` = SemiBold, `Theme.Body(size)` = Regular, `Theme.CaptionStrong(size)` = Medium, `Theme.Caption(size)` = Regular. Sizes used by the plan: Display 22, H1 17, H2 13, H3 11, Body 10, Caption 9, Micro 8.
  - During migration only: `Theme.Font(size, style)` returns `Type(size, style == FontStyle.Bold ? FontWeight.Bold : FontWeight.Regular)`; `Theme.FontFa(...)` same; `Theme.FontAuto(text, size, style)` ignores `text` and returns `Type(size, style == FontStyle.Bold ? FontWeight.Bold : FontWeight.Regular)` (so every existing call site becomes Vazirmatn immediately). `LatinFamily()` is deleted. `HasFa` stays (unused until later cleanup).

- [ ] **Step 1: Write the failing test for LoadAccounts**

Create a throwaway test folder `$env:TEMP\ab\t1` containing a minimal `csc`-compiled console harness that includes only the `AtlanCore` members needed by `LoadAccounts` (`LoadSettings`, `ParseToken`, `ReadToken`, `ExeDir`, constants, `SettingsFile`, `CredsFile`, `GetStr`) copied verbatim from `breaker.cs` with a `Main`. Cases to assert (run for each: write `atlan-breaker.json` into the harness folder, delete `atlan-dns.txt`):
1. `{}` → `Count == 0`
2. `{"compact_x":701,"last_mode":"dashboard"}` → `Count == 0` (currently returns 4; must fail before the fix)
3. `{"accounts":[]}` → `Count == 0` (currently returns 1: `accounts`)
4. `{"accounts":["1234567890abcdef","fedcba0987654321"]}` → exactly those 2 tokens in order
5. file absent + `atlan-dns.txt` containing `abcdef123456` → 1 token
6. file contains `not json token=abcd1234efgh` → regex fallback returns `abcd1234efgh`

Expected before fix: cases 2 and 3 FAIL. Record the failing output in your report.

- [ ] **Step 2: Fix `AtlanCore.LoadAccounts` in `apps/win/breaker.cs`**

New logic: keep the `accounts` parsing branch; when settings JSON exists and parsed to a dictionary, skip the raw-text regex fallback entirely. Raw regex fallback only runs when `atlan-breaker.json` exists but could not be parsed (`settingsParsed == false`). Legacy `ReadToken()` only when `atlan-breaker.json` does not exist. Preserve current `ParseToken` filtering and de-duplication.

- [ ] **Step 3: Re-run the harness**

Expected: all 6 cases PASS.

- [ ] **Step 4: Implement Vazirmatn typography in `theme.cs`**

- In `FaFamily()`: replace the single `pfc.Families[0]` choice with a `Dictionary<FontWeight, FontFamily>` resolved by family name from the collection (`Vazirmatn Thin`, `Vazirmatn ExtraLight`, `Vazirmatn Light`, `Vazirmatn`, `Vazirmatn Medium`, `Vazirmatn SemiBold`, `Vazirmatn ExtraBold`, `Vazirmatn Black`); Bold maps to base `Vazirmatn` family with `FontStyle.Bold`. Find families by `f.Name` case-insensitive; fall back to `Families[0]` for missing names.
- Add `enum FontWeight`, `Theme.Type(float, FontWeight)` (cached by key `VZ|<weight>|<size R>|<style int>`), and the scale helpers listed in Interfaces.
- Rewrite `Font`, `FontFa`, `FontAuto` as Vazirmatn-only shims; delete `LatinFamily()` and `_fontLatin`; `IconFont`/`IconFamily`/`IconGlyph`/`GlyphMissing` stay until Task 3 (they are still referenced by `FluentButton`, `NavItemPanel`, `AccountRow`, `CardGlyph`, `StatusChip` etc. right now).
- Font cache must be cleared-safe: `Type` uses `lock (_fontLock)` and a single `_fontCache` dictionary as before.

- [ ] **Step 5: Build and screenshot**

Run: `powershell -NoProfile -ExecutionPolicy Bypass -File G:\dns ui\repo\apps\win\build.ps1 -Out "$env:TEMP\ab\build\AtlanBreaker.exe"` → exit 0 (the pre-existing `LangSwitch.hover` CS0414 warning is the only allowed warning until Task 3 deletes the unused field; note it in the report).
Capture: `-Mode dashboard -Lang fa -Theme dark` and `-Mode compact -Lang en -Theme light` into `$env:TEMP\ab\t1\`. Verify: all visible text renders with Vazirmatn (Latin AND Persian), no tofu/missing glyph boxes, no clipped labels introduced by the font swap (if a label clips, widen/fix it in this task — do not defer).

- [ ] **Step 6: Commit**

```
git add apps/win/breaker.cs apps/win/theme.cs
git commit -m "fix(win): LoadAccounts ignores JSON keys as tokens; switch all text to Vazirmatn weights"
```

---

### Task 2: Vector icon set (`Icons`) + `ThemeToggle` + `Spinner`

**Files:**
- Modify: `apps/win/theme.cs` (new `static class Icons`, new `class ThemeToggle : Control`, new `class Spinner : Control`; append after `LogoPicture`)

**Interfaces:**
- Consumes: `Theme` tokens, `UiText.IsFa`, `Theme.ReducedMotion()`.
- Produces:
  - `static class Icons` with `public static void Draw(Graphics g, string name, RectangleF box, Color color, float stroke = 1.75f)`. Works in a 24×24 logical grid mapped to `box` (scale = `box.Width / 24f`); caller sets `SmoothingMode.AntiAlias` (Draw also sets it). Stroke pen: `Round` caps/joins, width `stroke` (logical px, scaled by scale when `box` differs from 24). Unknown name → draws nothing. Required names (all 24-grid, visible at 16px):
    `power` (arc + stem), `dashboard` (four rounded tiles), `compact` (rounded rect with left panel line), `mini` (rounded rect with small inner rect bottom-right), `settings` (gear: 8 teeth + center hole via path), `plus`, `link` (two chain links), `check`, `check-circle`, `refresh` (circular arrow), `restore` (counter-clockwise arc arrow), `trash`, `close`, `chevron-up`, `chevron-down`, `chevron-right`, `expand` (diagonal arrows), `paste` (clipboard), `shield`, `sun`, `moon`, `warning` (triangle + !), `info` (circle + i), `download` (arrow down into tray), `upload` (arrow up from tray), `gauge` (half dial + needle), `globe`, `user`, `eye`, `eye-off`, `auto` (monitor/half circle), `dot`, `chevron-left`.
  - `class ThemeToggle : Control` — Size 76×28, `public event EventHandler ThemeChanged;`, `public ThemeMode PendingMode;` (set to the clicked half's target — `ThemeMode.Light` for sun, `ThemeMode.Dark` for moon — right before raising `ThemeChanged`). Two halves: left sun (→ `ThemeMode.Light`), right moon (→ `ThemeMode.Dark`). Effective selection from `Theme.IsDark` at paint time (dark → moon selected). Clicking a half when it is already effective does nothing; otherwise sets `PendingMode` and raises `ThemeChanged` (the caller persists + applies the theme), selection highlight = `AccentWeak` fill + `Accent` border + `AccentText` icon, unselected = `Text2` icon; hover tints half with `CardAlt`; keyboard: TabStop, Left/Right toggles focused half, Space/Enter activates; focus ring like `LangSwitch`; small slide-free instant repaint (no timer needed). Must repaint correctly after theme switch via `Invalidate()`.
  - `class Spinner : Control` — Size 18×18, `public void Start()`, `public void Stop()`; paints a 270° accent arc rotating via 50ms timer when started; static full arc when `Theme.ReducedMotion()`.

- [ ] **Step 1: Implement `Icons` in `theme.cs`**

One `switch (name)` building paths with `GraphicsPath`/`Pen`/`SolidBrush`; coordinates in a `24×24` float grid, helper `RectangleF S(float x, float y, float w, float h)` mapping grid→`box`. No `Font` usage anywhere.

- [ ] **Step 2: Implement `ThemeToggle` and `Spinner` in `theme.cs`**

Use `Icons.Draw` with `sun`/`moon`. `ThemeToggle.OnPaint` erases parent background first (same pattern as `LangSwitch`), paints pill `CardAlt` + `Stroke`, two 50/50 cells, selected cell highlight.

- [ ] **Step 3: Build + a throwaway visual test**

Add a temporary `RenderProbe.cs`? No — do NOT add files to the repo. Instead compile a temp harness in `$env:TEMP\ab\t2` that `#`-includes nothing from the repo: copy `theme.cs` is not standalone-compilable (depends on `UiText`/`Theme` only — it actually compiles standalone with `/target:library` plus a tiny console `Main` that news up a `Form`, adds a `Panel` whose `Paint` calls `Icons.Draw` for every name in a grid with labels, adds a `ThemeToggle` and a `Spinner`, calls `ShowDialog`-less `Show()` + `Application.DoEvents()` + `DrawToBitmap` to `$env:TEMP\ab\t2\icons.png`). Verify via the PNG that every icon renders, strokes are ~1.75px at 24px, nothing is blank or clipped inside its 24×24 cell, sun/moon highlight is on moon in dark and sun in light.

- [ ] **Step 4: Build main exe (unchanged behavior) and commit**

```
git add apps/win/theme.cs
git commit -m "feat(win): code-drawn vector Icons, ThemeToggle control, Spinner"
```

---

### Task 3: Migrate shared controls to icons + Vazirmatn scale

**Files:**
- Modify: `apps/win/theme.cs` (`FluentButton`, `FluentSwitch`, `LogoPicture`, `FluentCard`, `StatusChip`, `InfoBar`, `PowerToggle`, `NavItemPanel`, `LangSwitch`, `FluentTextBox`)
- Modify: `apps/win/breaker.cs` (`AccountRow`, `PulseDot` polish, `ChartCtrl`/`SparkCtrl` fonts if they use any)

**Interfaces:**
- Consumes: `Icons.Draw`, `Theme.Type`/scale helpers, `FontWeight`.
- Produces (control API deltas):
  - `FluentButton.IconKind` now accepts `Icons` names (keep property name). Default `Font = Theme.BodyStrong(10f)`. Shrink-fit floor 8pt. Icon slot = 16px icon at 16px from text (RTL order respected). `FluentButtonVariant` unchanged (Accent, Standard, Subtle). Focus ring radius 12.
  - `FluentCard`: radius `Theme.RadCard`=14; title font `Theme.Heading(13f)`; `Title` optional; add `public bool NoTitle = false` not needed. Keep `Flat` for nested/none.
  - `StatusChip`: text `Theme.BodyStrong(9.5f)`; default `Size = new Size(150, 28)`; dot 7px; unchanged `SetState(on, any, has)`.
  - `InfoBar`: `Height = 28` default? Keep constructor height 36 (callers set size). Text `Theme.Caption(9.5f)` regular, icon `Icons.Draw("warning"/"info")` 14px; add `public event EventHandler Dismissed;` and paint a trailing 16px `close` icon hit-zone (leading edge on RTL) that raises `Dismissed` on click. Message/message colors unchanged (Err/Warn/Ok).
  - `PowerToggle`: power glyph drawn with `Icons.Draw(g, "power", centeredBox(46% of d), glyph, max(2f, 3.2f*s))`; remove "ON"/"OFF" text for `d >= 60`? KEEP existing text behaviour in this task (Task 6 rewrites Compact; Task 7 Mini; Task 6 decides shell hero text via param). Add `public bool ShowText = true;` — when false the ON/OFF/… text is not painted (Round mode decides).
  - `NavItemPanel`: icon via `Icons.Draw` 18px; label `Theme.Body(10f)` / `Theme.BodyStrong(10f)` when selected; selected fill `AccentWeak`?? Spec shell says selected = `CardAlt` fill + 3px `Accent` bar + `AccentText` icon; update paint: fill `CardAlt`, text `Text`, leading 3px accent bar, icon `AccentText` when selected; unselected icon `Text2`, hover fill `CardAlt` (alpha 120). Height stays caller-set.
  - `LangSwitch`: keep exact API/layout/click semantics (fixed order EN left, فارسی right). Text `Theme.BodyStrong(9.5f)`/`Theme.CaptionStrong(9.5f)`; delete unused `hover` field (kills CS0414).
  - `FluentTextBox`: default font `Theme.Body(10f)`; placeholder painting unchanged; rounded corners logic unchanged.
  - `AccountRow` (breaker.cs): replace delete glyph path with `Icons.Draw(g, "trash", 16px box centered in hit zone, tc)`; fonts: label `Theme.BodyStrong(compact? 9.5f : 10.5f)` when selected else `Theme.Body(...)`, sub `Theme.Caption(compact ? 8.5f : 9f)`; check badge stays; delete `Initial` avatar font → `Theme.Type(compact ? 10f : 11f, FontWeight.SemiBold)`. Rows keep adaptive height (`compact = Height <= 46`).
  - Delete all icon-font code: `IconFamily`, `IconGlyph`, `GlyphMissing`, `IconFont`, `_fontIcon*`, `_glyphMissing*`, `FluentButton.DrawIcon`. Delete `LatinFamily` remnants if any. `Theme.IconSm/IconMd/IconLg/IconBoxMd/IconTile` constants may remain only if referenced; otherwise delete.

- [ ] **Step 1: Rewrite `FluentButton` paint icon paths to `Icons.Draw`**

Icon-only buttons center a 16px (small buttons) or 18px icon in the body; icon+text: measure text width with the (possibly shrunk) font, total = iconW + gap(6) + textW, center group; RTL puts icon to the right of the text. Remove `DrawIcon` and icon-font branches. Press-state tint + focus ring unchanged.

- [ ] **Step 2: Update the remaining controls in `theme.cs` per Interfaces**

Radius constants in `Theme`: `RadCard = 14`, `RadBtn = 10`, `RadInput = 10`, add `RadTile = 8` (icon tiles), keep `RadRow = 10`, `RadChip = 999`, `RadNav = 8`, `RadSegCell = 6`, `RadMini = 16`. Then `StatusChip`, `InfoBar` (custom paint + `Dismissed` event + close hit test in `OnMouseClick`), `PowerToggle` (`ShowText` + `Icons.Draw("power")`), `NavItemPanel` (selected colors per spec: fill `CardAlt`, 3px leading `Accent` bar, icon `AccentText`, text `Text`; label/icon positions use 18px icon box and 10px gap in both LTR/RTL), `LangSwitch` (delete `hover`), `FluentTextBox`, `FluentCard` (radius 14, title `Heading(13f)` at `r.X + CardPadding, r.Y + 10`, 20px band), `FluentSwitch` keep geometry (44×24).

- [ ] **Step 3: Update `AccountRow` in `breaker.cs`**

Per Interfaces; keep `Pick`/`Delete`/keyboard/selection logic untouched. Trash hit-zone: 32×32 (compact 28) at trailing edge; icon 16px `trash`, color `Text2`, `Err` on hover with `ErrWeak` rounded hover pill.

- [ ] **Step 4: Build (must report 0 warnings) and grep**

Run `build.ps1 -Out $env:TEMP\ab\build\AtlanBreaker.exe` → exit 0, 0 warnings. Grep `theme.cs` + `breaker.cs` for `IconGlyph|IconFont|IconFamily|GlyphMissing|MDL2|Fluent Icons|Segoe` → zero hits (outside comments if any). Screenshot dashboard + compact + mini FA dark and EN light to confirm nothing regressed into blank buttons.

- [ ] **Step 5: Commit**

```
git add apps/win/theme.cs apps/win/breaker.cs
git commit -m "feat(win): vector icons + Vazirmatn scale across shared controls and AccountRow"
```

---

### Task 4: Host plumbing — feedback lifecycle, theme toggle event, settings page navigation, strings API

**Files:**
- Modify: `apps/win/breaker.cs` (`CompactForm` fields/methods; `AppState` untouched)
- Modify: `apps/win/theme.cs` (`UiText` rewrite)

**Interfaces:**
- Consumes: `InfoBar.Dismissed`, `ThemeToggle.ThemeChanged`, `StateService.TestMsg/Error/RegMsg`, existing `ApplyThemeModeLive`, `ApplyLanguage`.
- Produces (used by Tasks 5–9):
  - Host feedback: `public void SetFeedback(string text, string kind)` where kind ∈ `"ok"`, `"warn"`, `"err"`; `public void ClearFeedback()`; `public string FeedbackText`, `public string FeedbackKind` (empty when none), `public string NoticeMessage` (effective bar message: `S.Error` mapped if non-empty, else `FeedbackText`), `public string NoticeKind` (`S.Error` non-empty → `"err"`, else `FeedbackKind`), `public bool HasNotice`. Auto-dismiss: `"ok"` feedback clears after 6 s (host `uiTimer.Tick` checks `Environment.TickCount - feedbackAt >= 6000`), `"warn"`/`"err"` stay. `ClearFeedback()` also clears `S.Error = ""`. `SetFeedback` never sets `S.Error`. Any new DNS/account/test action start calls `ClearFeedback()` + `S.Error=""` then raises.
  - Test completion: `RunTestUi()` and new `public void RunTestFromDashboard()` (moved handler logic into host, same as `RunTestUi` but without noteBar references) call `svc.RunConnectionTest()`, then on UI thread set feedback: `ok` → `SetFeedback(UiText.MapServiceMessage(S.TestMsg), "ok")`; fail → `"err"`. `UpdateFromState` must NOT read `S.TestMsg` into any bar.
  - Account actions: `SwitchAccountFrom`/`RemoveAccountFrom` (existing, used by shell) and compact row handlers: after success `SetFeedback(UiText.MapServiceMessage("Account switched."), "ok")` / `"Account removed."`. Add-account success (`ShowAddDialog` result OK) → `SetFeedback(UiText.MapServiceMessage("Account added and selected."), "ok")` then `QueueRefresh(true)`. Toggle/Restore worker errors: existing `S.Error` path; on success `ClearFeedback()` at start.
  - Host theme switching: `ApplyThemeModeLive(ThemeMode mode)` exists; add `public void ToggleThemeTo(ThemeMode mode)` which sets `settings["theme"] = Theme.ModeKey(mode)`, calls `ApplyThemeModeLive(mode)` (covers this/mini/dash; `OnboardingForm` handles its own toggle locally because it has no host), then `SaveSettingsNow()`. `ThemeToggle.ThemeChanged` handlers on host-owned forms call `host.ToggleThemeTo(((ThemeToggle)s).PendingMode)` (Task 2 defines `PendingMode`).
  - Settings navigation: `public void ShowSettings()` → `ShowDashboard(); dash.ShowPage(DashboardForm.Page.Settings);`; `ShowDashboard()` → `dash.ShowPage(DashboardForm.Page.Dashboard); ...Show()` (Task 6 defines `DashboardForm.Page`; in THIS task keep `ShowSettings` calling the existing SettingsForm so the tree stays compiling; Task 6 switches it). Concretely: Task 4 only adds feedback + theme plumbing + UiText API; navigation switch happens in Task 6.
  - `UiText` rewrite (complete list; properties must be FA when `IsFa`, EN otherwise; no «·» separators anywhere):
    - States: `StatusFull(on, any, has)` → FA: `وصل` / `نیمه‌وصل` / `قطع` / `بدون شبکه`; EN: `Connected` / `Partial` / `Disconnected` / `No network`. `StatusShort` → same words as StatusFull. `HeroHeadline(on, any, has)` → FA: `DNS فعال است` / `DNS نیمه‌فعال است` / `DNS غیرفعال است` / `آداپتور شبکه پیدا نشد`; EN: `DNS is active` / `DNS is partially active` / `DNS is off` / `No network adapter found`.
    - Actions/copy: `TurnOn`=`فعال کردن`/`Turn on`; `TurnOff`=`خاموش کردن`/`Turn off`; `OffHint`=`برای فعال شدن، روی «فعال کردن» بزنید`/`Press "Turn on" to activate DNS`; `Restore`=`بازگردانی DNS قبلی`/`Restore previous DNS`; `ReRegister`=`ثبت دوباره IP`/`Register IP again`; `TestConn`=`تست اتصال`/`Test connection`; `AddAccount`=`افزودن حساب`/`Add account`; `Cancel`=`انصراف`/`Cancel`; `Paste`=`چسباندن`/`Paste`; `AccountLink`=`لینک حساب`/`Account link`; `Accounts`=`حساب‌ها`/`Accounts`; `PublicIP`=`IP عمومی`/`Public IP`; `Download`/`Upload`=`دانلود`/`آپلود`/`Download`/`Upload`; `Latency`=`تأخیر`/`Latency`; `Server`=`سرور`/`Server`; `Traffic`=`نمای ترافیک`/`Traffic`; `Dashboard`=`داشبورد`/`Dashboard`; `Compact`=`فشرده`/`Compact`; `Mini`=`مینی`/`Mini`; `SettingsTitle`=`تنظیمات`/`Settings`; `Appearance`=`ظاهر`/`Appearance`; `ThemeAuto`/`ThemeLight`/`ThemeDark`=`خودکار`/`روشن`/`تیره` (`Auto`/`Light`/`Dark`); `Startup`=`شروع برنامه`/`Startup`; `RememberWindow`=`حفظ مد پنجره`/`Remember window`; `Exit`=`خروج`/`Exit`; `ChartMax`=`بیشترین`/`max`; `VersionText`=`v2.2`; `AppTitle`=`Atlan Breaker`; `Tagline`=`Break the Barriers`; `NoAccountYet`=`حسابی ثبت نشده`/`No account yet`; `NotFound`=`یافت نشد`/`not found`; `ServerReplying`=`سرور پاسخ می‌دهد`/`Server is replying`; `ServerNoReply`=`سرور پاسخی نداد`/`Server did not reply`; `AccountRowLabel(n)`=`حساب N`/`Account N`.
    - Admin: `AdminHint`=`برای تغییر DNS دسترسی مدیر لازم است`/`Changing DNS requires administrator access`; `AdminAction`=`اجرای مجدد با دسترسی مدیر`/`Restart as administrator`; `AdminDialogTitle`=`دسترسی مدیر لازم است`/`Administrator access needed`; `AdminDialogBody`=`برای تغییر DNS ویندوز، برنامه باید با دسترسی مدیر اجرا شود.`/`Changing Windows DNS requires administrator access.`; `AdminDialogContinue`=`ادامه`/`Continue`; `AdminStatusOn`=`فعال`/`Enabled`; `AdminStatusOff`=`غیرفعال`/`Disabled`; `About`=`درباره`/`About`; `AdminRow`=`دسترسی مدیر`/`Administrator access`.
    - Onboarding: `WelcomeTitle`=`به Atlan Breaker خوش آمدید`/`Welcome to Atlan Breaker`; `WelcomeBody`=`برای شروع، حساب کاربری خود را اضافه کنید.`/`Add your account to get started.`; `AddAccountCta`=`افزودن حساب کاربری`/`Add account`; `Quit`=`خروج`/`Quit`; `ConnectTitle`=`حساب خود را وصل کنید`/`Connect your account`; `ConnectCaption`=`لینک حساب را از پنل بگیرید و اینجا بچسبانید.`/`Copy your account link from the panel and paste it here.`; `LinkPlaceholder`=`لینک پنل یا توکن`/`Panel link or token`; `VerifyContinue`=`بررسی و ورود`/`Verify and continue`; `Back`=`بازگشت`/`Back`; `Checking`=`در حال بررسی لینک…`/`Checking your link…`; `VerifiedOpening`=`حساب تأیید شد؛ در حال ورود…`/`Account verified. Opening…`; `ErrLinkInvalid`=`این لینک معتبر نیست. لینک پنل یا توکن را وارد کنید.`/`This link isn't valid. Paste your panel link or token.`; `ErrNoPublicIp`=`آدرس عمومی اینترنت پیدا نشد. اتصال را بررسی و دوباره تلاش کنید.`/`Couldn't find your public IP. Check your connection and try again.`; `ErrPanelRejected`=`پنل این لینک را نپذیرفت. درست بودن لینک را بررسی کنید.`/`The panel didn't accept this link. Check that it's correct.`; bullets: `Bullet1`=`اتصال امن DNS`/`Secure DNS access`, `Bullet2`=`مدیریت چند حساب`/`Multiple accounts`, `Bullet3`=`تست واقعی اتصال`/`Real connection test`.
    - Messages (`MapServiceMessage`): map each service string line to the single-language sentences listed below (FA/EN): `No account linked yet.`→`حسابی ثبت نشده`/`No account linked`; `No account linked. Paste your link in the app.`→`حسابی ثبت نشده`/`No account linked`; `That account is already saved. Selected it.`→`این حساب قبلاً ذخیره شده است`/`Account already saved`; `Account switched.`→`حساب عوض شد`/`Account switched`; `Account removed.`→`حساب حذف شد`/`Account removed`; `Account added and selected.`→`حساب ذخیره شد`/`Account saved`; `IP registration failed. Try again.`→`ثبت IP ناموفق بود؛ دوباره تلاش کنید`/`Couldn't register IP. Try again.`; `IP registered in your account.`→`IP ثبت شد`/`IP registered`; `Public IP not found. Try again.`→`آدرس عمومی پیدا نشد`/`Public IP not found`; `Public IP not found (`…→`آدرس عمومی پیدا نشد`/`Public IP not found`; `Public IP:`→`آدرس عمومی: ` + rest / EN unchanged; `Panel register:`→`ثبت در پنل: ` + rest; `DNS server `→`سرور DNS: ` + rest; `Result:`→`نتیجه: ` + rest; `Link not recognized`…→`این لینک معتبر نیست`/`This link isn't valid`; `Administrator approval`…→`دسترسی مدیر داده نشد؛ DNS تغییر نکرد`/`Administrator access wasn't granted. DNS was not changed.`; `DNS was not set`…→`DNS تنظیم نشد؛ دوباره تلاش کنید`/`DNS wasn't set. Try again.`; unknown lines pass through. `AccountLabelText`: FA maps `Account N of M  ·  token` → `حساب N از M` (drops token; EN keeps current format), `No account linked` → `حسابی ثبت نشده`.
    - Remove: `Connect`, `Disconnect`, `Connection`, `Session`, `QuickActions`, `ServerPerf`, `TrafficOverview` (renamed to `Traffic`), `NeedsAdmin`, `ElevatedNote`, `ElevateYesNo`, `LinkHelp` (replaced by `ConnectCaption`), old `MapLine` bilingual strings. Update all callers in `breaker.cs` to the new names (mechanical find-replace; keep compiling — old forms will be deleted/rewritten in Tasks 6–9 so for this task replace old call sites with the closest new property, e.g. `UiText.Connect` → `UiText.TurnOn`, `UiText.Disconnect` → `UiText.TurnOff`, `UiText.NeedsAdmin` → `UiText.AdminHint`, `UiText.ElevatedNote` → `UiText.AdminStatusOn`, `UiText.QuickActions` → `UiText.Traffic`, `UiText.Session` → `UiText.Traffic`, `UiText.LinkHelp` → `UiText.ConnectCaption`, `UiText.Connection` → `UiText.Server`).

- [ ] **Step 1: Implement `UiText` rewrite in `theme.cs`**

All members as static properties/methods per Interfaces; `MapLine` rewritten single-language.

- [ ] **Step 2: Implement host feedback + theme plumbing in `CompactForm`**

Add fields `feedbackText`, `feedbackKind`, `feedbackAt`; methods `SetFeedback`, `ClearFeedback`, `FeedbackText`, `FeedbackKind`, `NoticeMessage`, `NoticeKind`, `HasNotice`; hook `uiTimer.Tick` to expire `"ok"` feedback after 6000ms using `Environment.TickCount`; add `ToggleThemeTo(ThemeMode mode)`; wire existing `UpdateUi` to call new `ApplyNotice()` helper that pushes `NoticeMessage/NoticeKind` into the two InfoBar fields by name — `errBar` (the old compact error bar; `noteBar` is cleared and no longer used) and `errBarD` (old dashboard bar) — mapping `"ok"`→`ShowOk`, `"warn"`→`ShowWarn`, `"err"`→`ShowError`, `""`→`Clear()`. Tasks 6 and 7 rename these fields to `noticeBarD` / `noticeBar` and update `ApplyNotice()` accordingly (the plan's Task 6/7 steps say so). Wire `InfoBar.Dismissed` of both existing bars to `ClearFeedback()` + `UpdateUi()`. Ensure `RunTestFromDashboard` exists on host and both dashboards call `host.RunTestFromDashboard()`; after test completion set feedback. Ensure `SyncAccountCombo` and `SyncDashCombo` handlers/pick/delete set feedback per Interfaces (dashboard ones call host methods that set it; add feedback in `UpdateUi`? No — only in action handlers).
- Update all `UiText.*` references in `breaker.cs` to compile with the new surface.

- [ ] **Step 3: Build + smoke**

Build temp exe → exit 0, 0 warnings. Run `-Mode dashboard -Lang en -Theme light -ExtraJson '{}'` and `-Mode compact -Lang fa -Theme dark` screenshots: no crash, header title etc. show mapped strings; **important check:** empty accounts state: `SyncDashCombo` must show "No account yet" and header must NOT show `last…mode` bogus rows (the Task 1 fix + settings seeds without accounts key). Report if any text clipped by the renamed labels (fix immediately: widen/ellipsis).

- [ ] **Step 4: Commit**

```
git add apps/win/breaker.cs apps/win/theme.cs
git commit -m "feat(win): host notice lifecycle, theme toggle plumbing, single-language UiText"
```

---

### Task 5: Admin gate dialog + AddAccountDialog + OnboardingForm

**Files:**
- Modify: `apps/win/breaker.cs` (replace `AddAccountDialog` class; add `AdminGateDialog`, `OnboardingForm`, shared `AccountLinkValidator` static class; modify `Program2.Main`; modify `TogglePower`/`RestoreDns` non-admin paths)
- Modify: `apps/win/theme.cs` (only if a needed icon is missing — add to `Icons`)

**Interfaces:**
- Consumes: `AtlanCore.ParseToken`, `AtlanCore.ProbePublicIP`, `AtlanCore.Announce`, `AtlanCore.SaveAccounts`, `AtlanCore.LoadSettings/SaveSettings/GetStr`, `ThemeToggle`, `Spinner`, `Icons`, `FluentButton/FluentTextBox/FluentCard/InfoBar/LogoPicture/LangSwitch`, `UiText.*` onboarding/admin strings.
- Produces:
  - `static class AccountLinkValidator`: `public static string Validate(string input, out string token)` — runs synchronously (callers invoke on a ThreadPool thread); returns `null` on success (`token` set to parsed token) or one of `"invalid"`, `"noip"`, `"rejected"` (then map to `UiText.ErrLinkInvalid`/`ErrNoPublicIp`/`ErrPanelRejected` via `public static string ErrorText(string err)`).
  - `class OnboardingForm : Form` — 860×560 client, FixedSingle, CenterScreen, `ShowInTaskbar=true`, rounded DWM corners, FA/EN mirrored, 3 steps (`Welcome`, `Link`, `Verified`); returns `DialogResult.OK` only after `AtlanCore.SaveAccounts(new List<string> { tok }, 0)` + settings `last_mode="dashboard"` saved. Persists `lang` and `theme` immediately when toggled. `ThemeToggle.ThemeChanged` → `Theme.ApplyMode(target)` + save `settings["theme"]` + repaint via the color-map walk: make `CompactForm.RefreshThemeColors(Control, Dictionary<Color, Color>)` `public static` and call `Dictionary<string,Color> before = Theme.SnapshotColors(); Theme.ApplyMode(mode); RefreshThemeColors` on `this` with `Theme.SnapshotColorMap(before)` (the `ThemeToggle` field `PendingMode` gives the target), then `Invalidate(true)` and save settings.
  - `class AdminGateDialog : Form` — small modal (360×180) title `UiText.AdminDialogTitle`, shield icon, body `UiText.AdminDialogBody`, buttons `UiText.AdminDialogContinue` (Accent) / `UiText.Cancel` (Standard); `DialogResult.OK` = continue → caller calls `AtlanCore.ElevateMe()`.
  - `Program2.Main` new first-run gate before mode resolution:
    ```
    List<string> existing = AtlanCore.LoadAccounts();
    if (existing.Count == 0) {
        using (OnboardingForm ob = new OnboardingForm()) {
            if (ob.ShowDialog() != DialogResult.OK) return;
        }
        forceDash = true; // first-run launch always lands on the shell Dashboard page
    }
    ```
    After OK: open Dashboard regardless of flags/`start_last_mode` (`forceDash` overrides the `mini`/`dash` resolution so `dash = true; mini = false`); theme/lang read fresh from settings after the dialog. (Until Task 6 replaces DashboardForm, `--dashboard` opens the old DashboardForm — that is expected mid-plan; the gate itself is fully testable.)
  - `AddAccountDialog` rewritten: 420×300, uses `AccountLinkValidator` on a ThreadPool thread (`Spinner` + `UiText.Checking` while running, buttons disabled, field read-only), error text into inline `InfoBar`-style label (`UiText.ErrLinkInvalid` etc.), on success `host.AddAccountFrom(tok, out msg)` + `DialogResult.OK`, OK → host sets feedback + `QueueRefresh(true)`.
- [ ] **Step 1: Implement `AccountLinkValidator`, `AdminGateDialog`, `OnboardingForm`, rewritten `AddAccountDialog`, `Program2.Main` gate**

OnboardingForm details:
- Brand panel 340×560 on leading side (FA: right? Spec says "Left brand panel" with FA/EN mirrored layout — mirror the whole form: in FA brand panel on the right). Gradient `Accent`→`AccentHover` vertical; logo `LogoPicture` Mono=false (`Theme.LogoBitmap`) 200×64 top area (use mono/white variant: `Theme.LogoMonoBitmap`? Spec: "logo lockup (light/mono variant per theme)" — on the accent gradient use `Theme.LogoMonoBitmap`), app name H1 white, tagline Caption white 80% alpha, three bullets with `Icons.Draw(check-circle, 16, white)` + `Theme.Body(10f)` white text.
- Form panel: `Theme.Bg`; top corner `LangSwitch` + `ThemeToggle`; content column centered horizontally, width 400.
- Step Welcome: 44px rounded badge (`AccentWeak` fill + `Icons.Draw(shield, 24, AccentText)`), `WelcomeTitle` H1, `WelcomeBody` Body `Text2`, Accent button `AddAccountCta` 400×52 with `chevron-right`/leading icon (RTL mirrored), Subtle text button `Quit` → `DialogResult.Cancel`.
- Step Link: back button (icon-only Subtle 32×32 `chevron-right` in FA / `chevron-left`? Use `chevron-right` always and place it at leading edge: in LTR a "back" arrow points left → icon `chevron-right` flipped? Keep simple: text+icon Subtle button `Back` with `chevron-right` on leading—builder uses `chevron-right` rotated via helper? No: use `chevron-right` for RTL forward? To avoid confusion: Back button = Subtle text `Back` with `chevron-right` icon in RTL (points left?...) — decide: Back button is an icon-only Subtle 32×32 placed at the leading top corner of the column with `Icons.Draw("chevron-right")` in RTL and a new `chevron-left` in LTR (add `chevron-left` + `chevron-right` to `Icons` in Task 2 list; both exist). `ConnectTitle` H1, `ConnectCaption` Caption `Text2`, `FluentTextBox` 400×44, row below: `Paste` Standard button (icon `paste`, 36 high) and `VerifyContinue` Accent (48 high, full width below), inline `InfoBar` 400×32 for errors/progress (hidden when none). Enter in textbox submits.
- Validation runs on background thread: disable buttons, show InfoBar warn `Checking` (+ Spinner next to it), then on UI thread: error → InfoBar error; success → step Verified: Spinner + `VerifiedOpening` H1-ish, 400ms pause via Timer then save + `DialogResult.OK`.
- Window closing during check: ignore close? Just cancel results via `IsDisposed` checks. X button/Esc → Cancel unless checking (then ignore).
- FA mirroring: flip brand panel side and all child X positions on language toggle (rebuild layout: simplest robust approach — store two layout methods or `LayoutForLanguage()` that recomputes X of all controls based on `UiText.IsFa`; implement with a list of `(Control, int ltrX, int width)` entries like DashboardForm's `origXs`).
- `ThemeToggle` handlers in OnboardingForm: persist `theme` + apply `Theme.ApplyMode(mode)` + repaint all children colors (reuse the color-map walk: make `CompactForm.ApplyThemeModeLive` static core reusable: add `public static void ApplyThemeModeLiveOn(Form[] forms, ThemeMode mode)` in `CompactForm` static; the instance method calls it with this/mini/dash/onboarding refs).
- `AddAccountDialog`: header 52 (logo 40×22 + `AppTitle` H3 + DnsHost Caption + close icon button Subtle `close`), card with `AccountLink` CaptionStrong label, field 348×40 `LinkPlaceholder`, `Paste` + `Cancel` + `AddAccount` buttons (32 high), InfoBar 348×32 feedback area, Spinner overlay near InfoBar while checking; layout inside card face with ≥10px margin.
- `TogglePower`/`RestoreDns` non-admin paths: replace old `MessageBox.Show(... NeedsAdmin ...)` with `using (AdminGateDialog d = new AdminGateDialog()) { if (d.ShowDialog(this) == DialogResult.OK) { AtlanCore.ElevateMe(); } else { S.Error = "Administrator approval was not given. DNS was not changed."; S.Raise(); } }` — and when elevated relaunch starts, no success MessageBox (ElevateMe spawns new process; keep existing behavior of returning). (Keep behavior: TogglePower previously on ElevateMe() true showed a MessageBox about Yes prompt — replace with `AdminGateDialog` confirmation BEFORE calling `ElevateMe()`; after `ElevateMe()` returns true, just `return;`.)

- [ ] **Step 2: Build temp exe (0 warnings) and take onboarding screenshots**

Run with `ExtraJson '{}'` (no accounts key — after Task 1 fix this is zero accounts):
1. `-Mode dashboard -Lang fa -Theme dark -Out $env:TEMP\ab\t5\ob1-fa-dark.png -ExtraJson '{}'` → expect the 860×560 OnboardingForm (welcome step, FA mirrored, brand panel right).
2. Same with `-Lang en -Theme light` → EN layout, brand panel left, Vazirmatn text, sun selected in toggle.
3. Seeded accounts `-ExtraJson '{"accounts":["1234567890abcdef"],"active_account":0}'` → normal window opens (no onboarding).
Check: no clipping, text inside panels, logo renders, toggles visible.
Note: the harness kills the process after capture; do NOT try to click through with synthetic input in automated steps. Click-through verification (paste → invalid link error; valid link → enters app) is listed in Task 10 handoff for the owner; the plan's own automated check for validation logic is Step 3.

- [ ] **Step 3: Logic smoke for validator (throwaway harness)**

Compile a temp console harness (`$env:TEMP\ab\t5`) referencing `breaker.cs`? It's a WinForms app (Main conflicts) — instead test via a tiny reflection-free copy is overkill; verify by running the built exe in `-Mode dashboard` with a seeded `accounts:[]` and checking the onboarding window appears (covers gate + validator wiring compile). Format-invalid test: review code path that `AtlanCore.ParseToken("abc")` returns null → error branch, and confirm in the harness through a small static call: write temp `probe.cs` that `#`-includes no repo files but uses reflection on the built exe? Not required: mark click-through tests as owner verification in Task 10 report.

- [ ] **Step 4: Commit**

```
git add apps/win/breaker.cs apps/win/theme.cs
git commit -m "feat(win): first-run OnboardingForm with panel link validation, AddAccountDialog rewrite, AdminGateDialog"
```

---

### Task 6: Main shell — `DashboardForm` rewrite (1080×672, sidebar + Dashboard/Settings pages)

**Files:**
- Modify: `apps/win/breaker.cs` (replace `DashboardForm` class entirely; delete `MapCtrl`, `SettingsForm`, `DashModeCell`, `Card`, `BuildAccountsCard`, `SyncDashCombo` old internals; update `CompactForm.ShowSettings`/`ShowDashboard`/`ApplyLanguage`/`ApplyThemeModeLive`/`Compact_FormClosing`/`ShowMini` references to removed forms; `ShowAddDialog` keeps OK flow; tray settings item → `ShowSettings()`)
- Modify: `apps/win/theme.cs` (add `FluentCard.TitleAlign`? Only if needed; `ChartCtrl` uses `Theme.Caption`; `FluentCard` title draw uses leading edge per `UiText.IsFa` — already does)

**Interfaces:**
- Consumes: `host.State` (`AppState`), `host.State.HistDown/HistUp/HistPing`, `host.IsBusy`, `host.Settings`, `host.TogglePower()`, `host.RestoreDns()`, `host.QueueRefresh(true)`, `host.ToggleThemeTo(mode)`, `host.ShowAddDialog()`, `host.SwitchAccountFrom(idx)`, `host.RemoveAccountFrom(idx)`, `host.RunTestFromDashboard()`, `host.AccountCount/AccountToken/ActiveAccountIndex`, `host.FocusCompact()`, `host.ShowMini()`, `host.SaveSettingsNow()`, `host.ApplyThemeModeLive(mode)`; `ChartCtrl` (existing: fields `S`, `LineCol` etc. — keep), `SparkCtrl`, `AccountRow`, `FlatScrollPanel`.
- Produces:
  - `class DashboardForm : Form` — client 1080×672, `MinimumSize = MaximumSize = new Size(1080, 672)` client-equivalent (use `ClientSize = new Size(1080, 672); FormBorderStyle = FixedSingle; MaximizeBox = false;` no min/max needed beyond fixed single), `StartPosition.Manual`, `BackColor = Theme.Bg`, `Font = Theme.Body(10f)`.
  - Top-level `enum ShellPage { Dashboard, Settings }` in `breaker.cs`; `public void ShowPage(ShellPage p)` toggles visibility of the Dashboard-page controls and the Settings-page controls, sets sidebar nav `Selected`, and sets header title/subtitle (`lblPageTitle.Text`, `lblPageSub.Text` + X position); sidebar nav "Dashboard" → `ShowPage(ShellPage.Dashboard)`; "Settings" → `ShowPage(ShellPage.Settings)`; "Compact" → `host.FocusCompact()`; "Mini" → `host.ShowMini()`.
  - Existing public API kept: `UpdateFromState()`, `ApplySavedPos()`, `LayoutForLanguage()` (extends to all shell children incl. sidebar side, content x-delta via `origXs` dictionary for controls with LTR x captured at construction; pages are containers at fixed content X that shift by `delta` in FA like today).
  - `host.ShowSettings()` (Task 4/6): `ShowDashboard(); dash.ShowPage(ShellPage.Settings);` `host.ShowDashboard()`: `dash.ShowPage(ShellPage.Dashboard)` or keep last page? Spec: `ShowDashboard()` opens Dashboard page. Implement: `ShowDashboard()` → `dash.ShowPage(Dashboard)` then show; `ShowSettings()` → `ShowDashboard(); dash.ShowPage(Settings);`.
  - `public void TogglePowerFromHost` no; ip/reg strings mapped via `UiText.MapServiceMessage`.
- Layout constants (client 1080×672):
  - Sidebar `side`: `x = 0` LTR (208×672, `SideBg=CardAlt`), FA: `x = ClientSize.Width - 208` via `LayoutForLanguage`. Children (LTR x relative to side): LogoPicture `(16,14,176,48)` non-mono; name H3 at `(16,68)`; tagline Caption `Text2` at `(16,88)`; nav items x=12 width 184, height 36: Dashboard y=112, Compact y=152, Mini y=192, Settings y=232; bottom row: `LangSwitch` `(12, 672-48=624)` 92×28, `ThemeToggle` `(112, 624)` 76×28 (LTR; in FA keep LangSwitch/ThemeToggle order fixed? Sidebar is mirrored: keep the pair anchored bottom-start — simplest: place them at fixed sidebar-local x 12 and 112 in both languages; both are language-neutral order controls). Sidebar separator paint line at content-side edge (`IsFa ? 0 : Width-1`) as today.
  - Content header: title H1 at `(232, 16)` (in FA mirrored via delta -208 → 24); subtitle Caption at `(title right + 12? )` — simplest: subtitle drawn as its own label at `(232, 40)`? Spec: "Page title H1 + short subtitle Caption on the same baseline row". Implement label `lblPageTitle` (H1 17 Bold) at (232, 14) AutoSize, and `lblPageSub` (Caption 9 Regular Text2) at (232 + title width + 12, 26) computed in `UpdatePageHeader()` on lang change; header right cluster: `chipStatus` 150×28 at `(1056-150=906, 14)`, `lblTimerD` CaptionStrong 9 Medium? (spec: timer CaptionStrong, 00:00:00) at right of chip? Place timer at `(906-84=822, 20)` right-aligned width 76; in FA all shift by delta and mirror via anchors/manual X in LayoutForLanguage (capture origXs for every top-level control + uses left-based mirroring automatically since delta -208 mirrors only when widths are 872... careful: current LayoutForLanguage shifts every control x by delta (-208) and places side at right — controls keep their size; right-aligned cluster inside content zone means x = 1056 - w; after -208 shift → 848 = 1056-208 → still right-aligned to content zone right edge 848 = 1080-208-24? Content zone in FA is x 24..848 (since sidebar occupies 848..1080). Original LTR content zone is 232..1056. Shift -208 gives 24..848 ✓. So placing everything in LTR coords works with delta shift.)
  - Dashboard page = `Panel panelDash` at `(208, 0)` size `(872, 672)`, `BackColor = Transparent`? Transparent panels in WinForms are fine with parent bg; use `BackColor = Theme.Bg` (and `UiFix` sets labels transparent). Its children in LTR content-relative-to-panel coordinates? Current DashboardForm uses form-level absolute coords; simplest keep EVERYTHING as direct children of the form (as today) and toggle `Visible` per page; `origXs` shift covers them. So: page Dashboard controls = direct children of form (visible when page Dashboard), page Settings controls = direct children (visible when Settings); sidebar + topDiv always visible.
  - Rows (absolute LTR form coords; content x 232..1056, w 824): hero `(232, 66, 824, 132)`; stats `(232, 208, 266, 80)`, `(498, 208, 266, 80)`, `(765? )` — compute: 266*3 + gap 13*2 = 824 → x = 232, 511, 790; mid: Traffic `(232, 298, 496, 160)`, Server `(740? )` 496+12=508 → `(740, 298, 316, 160)` (232+496+12=740; 740+316=1056 ✓); accounts `(232, 468, 824, 160)`; InfoBar `(232, 636, 824, 28)`.
  - **Hero card** `FluentCard` with Title empty; add a subtle tint: `FluentCard` stays token gradient; skip extra tint (allowed not required). Children (card-local coords; card face starts at x=10,y=2 so keep ≥16px from card left → use x=18):
    - `power` PowerToggle `(18, 26, 80, 80)`, `ShowText = false`; Click → `host.TogglePower()`.
    - `lblHeadline` H1 `(114, 18)` AutoSize (dynamic `UiText.HeroHeadline(...)`).
    - `lblHeroSub` Body `Text2` `(114, 46)` AutoSize false width 380 height 18 ellipsis: on → `S.DurationText + "  ·  " + FormatBytes(S.SessionBytes)`; any→ same; off → `UiText.OffHint`; no adapters → `""`.
    - `btnPower` FluentButton Accent `(114, 72, 132, 34)` icon `power`: text `TurnOn/TurnOff`, variant Accent when off else Standard, enabled `!host.IsBusy`, Click → `host.TogglePower()`.
    - `btnRestoreD` Subtle icon+text `(254, 72)` autosize? FluentButton needs fixed size: `(254, 73, 150, 32)` text `Restore` icon `restore`; Click → `host.RestoreDns()`.
    - `btnReRegD` Subtle `(410, 73, 124, 32)` text `ReRegister` icon `refresh`; Click → `host.QueueRefresh(true)` (clear feedback + raise first).
    - `btnAdmin` Subtle? = AdminHint line: `(114, 108)` shield icon 14px painted via small `Panel`/`Label`? Use a custom small control or a Label + icon panel: icon Panel 16×16 at `(114, 112)` with Paint `Icons.Draw("shield", 0,0,16,16, Text2)`; `lblAdminHint` Caption `(134, 110)` `UiText.AdminHint`; link-button `btnAdminAct` Subtle `(?, 106)` text `AdminAction` height 22 small font CaptionStrong, Click → `AdminGateDialog` → `ElevateMe`. Hide all three when `S.Elevated`. Layout: `lblAdminHint` AutoSize; `btnAdminAct` X = lblAdminHint.Right + 6 (LTR; in FA mirror? FA uses RTL reading right→left: place at leading edge. Since we do manual LTR coords + delta shift with FA mirroring by layout only (not actual mirror of children inside card — children keep LTR positions), the hero in FA won't be truly mirrored inside the card unless we compute. Hmm — spec says FA mirrors horizontally. Current code does NOT mirror card internals; it relies on RightToLeftLayout for some and manual for sidebar. In the existing dashboard (FA screenshots) cards remained LTR-positioned inside (icon left, text right) while sidebar moved. For the new shell: the spec says "FA mirrors the whole shell (sidebar on the right ... + manual X for the shell's own children via origXs/LayoutForLanguage pattern)". So content grid stays LTR-positioned (cards order same), only sidebar side flips and the grid shifts; card internals keep LTR coords. Text alignment inside labels: FA labels use RTL text rendering. That matches today's behavior. So a single LTR coordinate set + delta shift is correct. Good — simplifies everything. (Sidebar children local coords stay as-is since sidebar position flips.)
    - Right block: `lblIpCap` CaptionStrong Text2 `(636, 22)` text `PublicIP`; `lblIPD` H3 11 SemiBold `(636, 40)` (IP or NotFound); `lblRegD` Caption `(636, 62, 170, 32)` Text2 ellipsis 2 lines? `AutoEllipsis = true` (single line 18h); use height 36 with 2-line wrap? Label doesn't wrap with AutoSize=false unless AutoEllipsis; keep `(636, 62, 170, 32)`.
  - **Stat cards** 3 × FluentCard 266×80, Title empty; children: tile Panel 32×32 `(16, 14)` painting `RoundRect` fill `Tint(token, 38)` + `Icons.Draw(kind, 18px box centered, color)`; label Caption `Text2` at `(58, 16)` (`Download`/`Upload`/`Latency`); value H2 13 Bold? spec: H2 value → but H2 is SemiBold 13; values in stats previously 18 Bold. Spec table says H2 13 SemiBold for card titles; stat value: the plan spec §5 says "Caption label + H2 value (`12.4 Mbps`...)" — use `Theme.Type(15f, FontWeight.Bold)` (close to H2 size but bold value; acceptable builder call) hmm keep consistent: define `Theme.Value(float s)` = Bold; use 15f. Place value `(58, 40)` AutoSize. Tiles: download Accent, upload Violet, gauge Ok; value colors: `Theme.Text` for all (per spec values are `Text`; earlier colored values were noise; spec §5 wireframe uses plain values; use Text). Sparklines: optional — omit for cleanliness (builder call in spec). Keep field names `lblDCard`, `lblUpCard`, `lblPingCard`.
  - **Traffic card** 496×160 Title `Traffic` (title drawn by FluentCard at face top: band 8..28; content y starts 36): legend dot1 Panel 8×8 `(16, 40)` Accent fill; `legDown` Caption AccentText `(28, 36)`; dot2 `(100? )` position after `legDown`: measure text widths on update? Simpler fixed x: `(110, 40)`/`(122,36)` Upload legend; `lblChartMax` Caption Text2 right-aligned: x = face width - 16 - width; recompute on update with `panelW=496` → x=496-26-w. Chart `(16, 62, 446? )`: spec says ChartCtrl 464×104 → card width 496, face inset 10 each side: content from card x 16..480 → width 464; y 62..152 (height 88)? Spec: "ChartCtrl 464×106" → y 58..154 exceeds face bottom 141 (face bottom = 160-19=141)! Careful: face bottom = CardY + (H - ShadowPadTop - ShadowPadBottom - 1) = H-19 = 141. Content must end ≤ 131 (10px margin). Title band drawn at r.Y+8..28; legend row y 34..48; chart y 52..128 (height 76). Chart 464×76. Adjust: `chart.Location = new Point(16, 52); Size = (464, 78)`. This is a builder-call deviation to satisfy face math; allowed by spec ("rows may be tuned ±4, nothing clipped").
  - **Server card** 316×160 Title `Server`: `lblHostS` H3 `(16, 36)` text `AtlanCore.DnsHost`; `lblSrvIp` Caption Text2 `(16, 56)` text ServerIP; `lblSrvMs` value Bold 15 `(16, 76)` ("42 ms"/NotFound); `lblSrvState` Caption at `(?, 84?)` next to ms — simpler stack: ms at (16,76), state under at (16,98) 16h; progress track Panel 8h `(16, 118, 264, 6)` + `barFill` Panel `(16,118, w, 6)` (set width `264` when ok else `0`? existing sets width 60%? Current sets barFill width per state? Look at existing code: `barFill.BackColor = ...; barFill.Invalidate()` — width probably set somewhere in UpdateFromState... it wasn't visible in read; search: `barFill.Width` — likely in UpdateFromState? we saw only BackColor. Original barFill set `Width` maybe in code not read (lines 2203-2243 showed no width). Let me keep it as-exists: barFill width 256 always, color Ok/Err. In new code: set `barFill.Width = 264` always, colors Ok/Err). `lblDetailD` Caption Text2 `(16, 128, 264, 16)` ellipsis. Face bottom 141 → detail ends 144? 128+16=144 > 141-10=131. Hmm too tall. Compress: host y 34 (18h), ip y 52 (14), ms y 68 (22) + state to the right of ms at (?, 74) (Caption), bar y 96, detail y 104 (16) ends 120 ✓. Final: host (16,34) H3; ip (16,53) Caption; ms (16,70) value 15 Bold; state (16+60, 75) or measured `(ms.Right + 8, 74)` Caption; bar (16, 98, 264, 6); detail (16, 106, 264, 16) ellipsis. Ends 122 ≤ 131 ✓.
  - **Accounts card** 824×160 `FluentCard` Title empty (custom header): `lblAccTitle` H2 `(16, 12)` text `Accounts`; `lblAccD` Caption Text2 `(16+lblAccTitle.Width+10, 18)` text `UiText.AccountLabelText(S.AccountLabel)` ellipsis (width up to 380); trailing buttons: `btnTestAcc` Subtle 110×30 icon `check` text `TestConn` at x = 824 - 10 - 16 - 110? Card-local face right edge = W-1-10=813; keep 16 margin → right = 797. `btnTestAcc` at (797-110=687, 10, 110, 30); `btnAddAcc` Accent 136×30 icon `plus` text `AddAccount` at (687-8-136=543, 10, 136, 30). Clicks: `host.RunTestFromDashboard()` / `host.ShowAddDialog()`; before action clear feedback. List `accListD` FlatScrollPanel `(16, 48, 792, 84)` height 84 shows 2 rows (40 high, pitch 44): rows width `792-18` (leave 17px for potential scrollbar? FlatScrollPanel hides scrollbars; child width 792 works; wheel scroll) → `new Size(792, 40)` at `(0, top)`, top += 44. `SyncDashCombo` rebuilt for height 40 rows (`row.Height` adapts compact for <=46) using `host.SwitchAccountFrom(idx)` / `host.RemoveAccountFrom(idx)` + `host.QueueRefresh(true)`. Empty state Label `NoAccountYet` Caption Text2 at (4, 12).
  - **InfoBar** `noticeBarD` 824×28 at `(232, 636)`: `Dismissed += host.ClearFeedback(); UpdateFromState();` painted by host `ApplyNotice()` (from Task 4) using `host.NoticeMessage/NoticeKind`.
  - Top divider `topDiv` Panel 1px `StrokeStrong` at y 58, x = 208 width = 872 LTR (in FA: x=0 width 872 → `LayoutForLanguage` sets `x = IsFa ? 0 : 208`).
  - Sidebar `ThemeToggle` wiring: `themeToggleD.ThemeChanged += delegate(object s, EventArgs e) { host.ToggleThemeTo(((ThemeToggle)s).PendingMode); };` (replaces the old `LangSwitch`-only bottom row; `LangSwitch.LangChanged` → `host.ApplyLanguage()` as today).
  - `CompactForm.ApplyNotice()` (Task 4) is updated to paint the shared notice into `noticeBarD` (old `errBarD` removed); `noticeBarD.Dismissed += delegate { host.ClearFeedback(); UpdateFromState(); };`. Stat icon tiles and other internal tiles use `Theme.RadTile` (8) for their rounded fill.
  - **Settings page** (direct children, visible when `Page.Settings`; LTR x 232..1056):
    - Title label `lblSetH1` H1 `(232, 14)` text `SettingsTitle` — wait page header labels (`lblPageTitle`, `lblPageSub`, chipStatus, timer) stay always visible? Spec: Settings page has its own title H1 `Settings`. Simplest: keep topbar cluster (chip+timer) only on Dashboard page; on Settings page show a Settings-page title label at (232,14) plus subtitle. Implement: header controls `lblPageTitle`, `lblPageSub` change text per page: Dashboard → `Dashboard` + `Atlan DNS`; Settings → `SettingsTitle` + `AtlanCore.DnsHost`? Keep header title dynamic (single labels) and hide chipStatus + timer on Settings page? Spec Settings page: "Title H1 «تنظیمات» + subtitle Caption." It doesn't forbid the chip; simpler keep chip+timer visible in header always (consistent topbar) and title text switches. Do that.
    - Cards stacked: `cTheme` `(232, 74, 824, 116)` Title `Appearance`: three segmented cells `SegCell` 160×40 at y 40? FluentCard.Title band takes top 28px; content y start 36; cells at (16, 44, 160, 40) x=16, 186, 356 (gap 10) with icons `auto/sun/moon` + labels; paint like spec selected `AccentWeak` fill + `Accent` border + `AccentText`; click → `PickMode(mode)` existing logic (sets settings theme, `host.ApplyThemeModeLive(mode)`, save, invalidate cells).
    - `cStartup` `(232, 202, 824, 96)` Title `Startup`: label `RememberWindow` Body (16, 40) + `FluentSwitch` at (824-10-16-44 = 754, 42). Handler existing (`start_last_mode`).
    - `cAbout` `(232, 310, 824, 132)` Title `About`: logo (16, 40, 150, 52) non-mono `LogoPicture`; `lblApp` H2 (180, 44) `AppTitle`; version Caption (180, 66) `VersionText`; host Caption (180, 82) `DnsHost`; admin row: shield icon 16px Panel (420, 44), `lblAdminRow` Body text `AdminRow + ": " + (S.Elevated ? AdminStatusOn : AdminStatusOff)` at (442, 42); when not elevated `btnAboutAdmin` Standard 200×30 text `AdminAction` at (600, 40) → AdminGateDialog → ElevateMe. Keep all inside face (bottom 132-19=113; content ends ≤ 103: card y 310+... fine).
    - Settings page appears when `ShowPage(Settings)`.
  - `LayoutForLanguage()`: set `side.Location = new Point(IsFa ? ClientSize.Width - 208 : 0, 0)`; `topDiv.Location = new Point(IsFa ? 0 : 208, 58)` and width 872; for each child in `origXs` (all non-side controls) set `x = origX + delta`; also re-run `UpdatePageHeader()` and `UpdateFromState`-driven label re-layouts (chart max x, admin button x). Register lang refresher that updates all static label texts (`CompactForm.SetCap` uses `Theme.FontAuto` — replace those with a helper `UiText` + `Theme` weight aware; simplest: update labels' Text via assigned `UiText.*` and set Font explicitly `Theme.Type(size, weight)` after text change since `SetCap` keeps font auto-routing which now ignores text; sizes are fixed by our explicit Font assignments, and SetCap only changes Text+Font via `FontAuto(text, c.Font.Size, c.Font.Style)` — with the Vazirmatn-only shim FontAuto returns same weight (style Bold/Regular only). For SemiBold/Medium labels SetCap would downgrade weight to Regular/Bold incorrectly! Therefore do NOT use `SetCap` for labels whose weight is SemiBold/Medium: change `CompactForm.SetCap` implementation to keep the existing `c.Font` object (just set `Text`) — all call sites then preserve explicit weights. Do this in this task (SetCap: `c.Text = t;` only). Also any direct `lbl.Font = Theme.FontAuto(lbl.Text, lbl.Font.Size, lbl.Font.Style)` refresh lines in old forms will be removed with old forms.)
  - `UpdateFromState()` mapping: hero headline/sub/power/btnPower/btnRestore/btnReReg/btnAdmin visibility; stat values (`-`, `Mbps`, `ms`); server host/ip/ms/state/bar color/detail; accounts label + `SyncDashCombo`; `chipStatus.SetState`; `lblTimerD`; `ApplyNotice` (Task 4); `lblSideStatus`? removed (sidebar has no status footer in new spec; status is chip). Remove `lblElevD`.
  - Delete `SettingsForm` class (all references: field `settingsForm` in CompactForm, `ShowSettings`, `ApplyLanguage`, `ApplyThemeModeLive`, `Compact_FormClosing`, `RefreshThemeColors` call). `CompactForm.Settings` property still used by Settings page controls via host.Settings (kept). `ShowAddDialog` unchanged except post-OK feedback.
  - `CompactForm.ApplyLanguage`: remove settingsForm block; keep side/dash layout + refreshers + UpdateUi.
  - `CompactForm.ShowDashboard()`: `dash.ShowPage(ShellPage.Dashboard)` (or keep? spec: ShowDashboard opens Dashboard page) then existing show/bring/activate.
  - Tray: `miToggle.Text` dynamic `TurnOn / TurnOff`? Use `UiText.TurnOn + " / " + UiText.TurnOff`? Spec says tray toggle = power action; simplest: single item text set in UpdateUi: `S.IsOn ? UiText.TurnOff : UiText.TurnOn`. Update `langRefreshers` accordingly (remove reference). Also tray menu labels are created once from UiText at startup — since lang changes live, refreshers update them (already exists; keep and change).

- [ ] **Step 1: Rewrite `DashboardForm` in `breaker.cs`** per Interfaces/Layout (delete `MapCtrl` class and old dashboard methods).
- [ ] **Step 2: Update `CompactForm` navigation/plumbing** (remove `SettingsForm` field + refs; `ShowSettings` → shell Settings page; `ShowDashboard` sets page Dashboard; SetCap keeps font; tray toggle dynamic; delete old `errBarD`/`noteBar` old wiring to match new host ApplyNotice: compact `errBar` remains until Task 7; Task 7 rewrites Compact window and connects `noticeBar` to host).
- [ ] **Step 3: Build temp exe (0 warnings) + screenshots**

Shots with seeded account `{"accounts":["1234567890abcdef","fedcba0987654321"],"active_account":0}`: dashboard FA dark, FA light, EN dark, EN light → verify grid geometry (no overlap/clipping, cards inside 1080×672, sidebar flips in FA, header cluster aligned, accounts card shows 2 rows, no `MapCtrl` remnants). Settings page shot: not reachable via harness — verify by code + owner; (the harness can't click). Report states honestly.
- [ ] **Step 4: Commit**

```
git add apps/win/breaker.cs apps/win/theme.cs
git commit -m "feat(win): modern single-shell DashboardForm (sidebar + Dashboard/Settings pages)"
```

---

### Task 7: Compact window rewrite (404×680)

**Files:**
- Modify: `apps/win/breaker.cs` (`CompactForm` constructor UI section lines ~878–1073 and methods `ModeCell`, `StatCol`, `tileTint`, `UpdateUi`, `SyncAccountCombo`, `RunTestUi`, `ApplyLanguage` compact-specific, `ApplyThemeModeLive`, `Compact_KeyDown` stays; delete `ModeCell`, `modeDashboard/modeCompact/modeMini/mode*Text` fields)

**Interfaces:**
- Consumes: `host` itself; `StatusChip`, `PowerToggle(ShowText=false)`, `FluentCard`, `FluentButton`, `FlatScrollPanel`, `AccountRow`, `ThemeToggle` (handler `host.ToggleThemeTo(((ThemeToggle)s).PendingMode)`), `InfoBar` + host notice API, `Icons`, `ThemeToggle`, `Spinner`, `UiText.*`.
- Produces: same public surface (all public methods/properties/fields) minus removed `errBar`/`noteBar`? Task 4's public API stays (`SetFeedback`, `ClearFeedback`, `NoticeMessage`, `NoticeKind`, `HasNotice`, `ToggleThemeTo`, `RunTestFromDashboard`); internal fields may be renamed. Client size `404×680`, `MinimumSize`/`MaximumSize` updated accordingly (fixed single). `btnTestLink` (FluentButton test) etc. keep names if referenced elsewhere (SettingsForm removed; only internal).
- Layout (single column, LTR coords; FA mirrors whole form by existing `ApplyFormDirection` RightToLeftLayout since children are direct children of the form — note: with nested `FluentCard` children, RightToLeftLayout on Form mirrors direct children positions; nested cards' children keep LTR like today. That is existing behavior for compact; keep):
  - Header Panel Dock Top height 52 `SideBg`, bottom 1px `StrokeStrong`: LogoPicture 44×24 at `(16, 14)`; `name` H3 at `(68, 9)`; `tag` Caption Text2 at `(68, 28)`; trailing `ThemeToggle` 76×28 at `(404-16-76=312, 12)`; gear FluentButton Subtle 32×32 icon `settings` at `(312-6-32=274, 10)`, click → `ShowSettings()`. (Anchors: Right|Top for theme/gear; in FA form mirror? RightToLeftLayout mirrors anchors automatically in WinForms for forms — current code places langSwitch via ClientSize.Width - 52 - 8 - 92 with Anchor Top|Right and it worked in FA screenshots. Keep Anchor Right|Top.)
  - Relative to `y0 = 52 + 10 = 62` (header docks top; body controls placed with absolute Y below header; since header is Dock=Top it overlays top 52px; remaining controls below it):
    - status row: `chipStatus` 150×28 at `(16, 62)`; `lblTimer` CaptionStrong 9 Medium at right `(404-16-80=308, 68)` width 80 right-aligned? Label AutoSize true with Anchor Top|Right at (308, 68) text "00:00:00". Fine.
    - `power` PowerToggle `(404/2-48=154, 98, 96, 96)`, `ShowText=false`, Click TogglePower.
    - `lblHeadline` H2 13 SemiBold centered label width 372 at `(16, 198)`, TextAlign MiddleCenter, dynamic `UiText.HeroHeadline(...)`. (y 198..220)
    - `adminHint` row (Panel `adminRow` at `(16, 222, 372, 20)` containing shield icon Panel 16×16 at (110? center) + `lblAdminHint` Caption + link-button `btnAdminAct` Subtle height 20 CaptionStrong text `AdminAction`): centered as a group; simplest left-aligned at x=16? Visual center is nicer: compute total width in a `LayoutAdminRow()` called on update/lang. Contents: icon 14, gap 4, hint text, gap 6, action button. Hide row when elevated.
    - IP row: Panel `ipRow` `(16, 246, 372, 44)`: `capIP` CaptionStrong Text2 `(0, 0)` text PublicIP; `lblIP` H3 11 SemiBold `(0, 14)` AutoSize; `lblReg` Caption Text2 — place to the right of IP (`lblIP.Right + 10, 16`), ellipsis width computed `btnRecheckLeft - 8 - x`; `btnRecheckIcon`? Spec: "trailing icon-only Standard button `refresh` (re-register, tooltip «ثبت دوباره IP»)". Use `FluentButton` Standard 36×36 icon `refresh` at `(336, 4, 36, 36)` with ToolTip `ReRegister`; Click → `ClearFeedback(); S.Error=""; QueueRefresh(true)`. Also add a small tooltip object.
      Height 44: y 246..290.
    - Stats card `FluentCard` `(16, 298, 372, 72)` no title: 3 columns width 120 → x 8, 128, 248 within card content: label Caption Text2 at (colX+6?, 14), value type 13 Bold? use `Theme.Type(13f, FontWeight.Bold)` at (colX+6, 34). Use FluentCard Title empty; card children at x = 14, 134, 254 (card face left is 10, +14=24 from card left... within 372 card). Keep labels `lblDown/lblUp/lblPing` (value texts "0.0 Mbps"/"-"). Colors: value Text; maybe color code per column subtle? spec: value H2; colors not specified → Text.
    - Accounts card `FluentCard` `(16, 378, 372, 176)` Title empty custom header: `lblAccTitleC` H2 `(14, 10)` text Accounts; `lblAccC` Caption Text2 at `(14 + titleW + 8, 16)` updates `UiText.AccountLabelText(S.AccountLabel)`; list `accList` FlatScrollPanel `(14, 36, 344, 84)`: rows width 344 height 40, top += 44; buttons: `bShowAdd`? keep field name `bShowAdd` Accent 168×30 at `(14, 130)` text `AddAccount` icon `plus` Click → `ShowAddDialog()`; `btnTestLink` Standard 168×30 at `(14+168+8=190, 130)` icon `check` text `TestConn` Click → `RunTestUi()`. face bottom = 176-19=157; content ends 160 > 147? Uh oh: face bottom 157, need 10px margin → content end ≤ 147. List y 36 + 84 = 120; buttons y 130 + 30 = 160 → too low. Fix: rows pitch 42 (40+2?) hmm 2 rows = 40+4+40 = 84; shrink buttons to 28 at y 122..150 still >147. Better: card height 184? Spec fixed 176 by builder check... "Compact is 404×680 with 96px power toggle, 176px accounts card" — but face math: 176-19=157 usable bottom, content must end ≤147; title 10..28; list 32..116 (84); buttons 120..150 (30) → 150 > 147. Make buttons 28 tall: 118..146 ✓ (2px margin short of 10? margin to face bottom = 157-146 = 11 ✓ face bottom is the visible edge, the "10px inner margin" is relative to face bottom 157 → 146 ≤ 147 ✓). List y 32..116; buttons y 120..150? 120+28=148 >147 → buttons y 118..146: list ends 116, gap 2 too tight. Use rows height 38 pitch 42 → 2 rows = 38+4+38 = 80: list y 34..114; buttons y 118..148 (30 high) → 148 > 147 by 1... rows pitch 41: 38+3+38=79 list 34..113; buttons 117..147, face bottom 157 margin 10 ✓. OK: account rows 38 high (AccountRow compact = Height<=46 path; avatar 28 + text y+4 etc. fine), pitch 41, list `(14, 34, 344, 82)`, buttons 30 high at y 116..146 wait 34+82=116, buttons y 118..148 (h30) ends 148 ≤ 147? 1px over. Just make card 180 tall: client height unchanged? We have 404×680 budget: y positions: header 52; status 62..90; power 98..194; headline 198..220; adminRow 222..242; ipRow 246..290; stats 298..370; accounts 378..558 (180); noticeBar 566..598 (32); footer 606..636 (30); bottom margin 44 left. Plenty of room! So accounts card `(16, 378, 372, 180)`: face bottom 161, content: title 10..30; list y 34..116 (82, 2×38 pitch 41); buttons y 122..152 (30) → face bottom 161, margin 9 → adjust buttons y 120..150 margin 11 ✓. And spec said 176px is builder target; 180 is within ±4. Good.
    - `InfoBar` `noticeBar` `(16, 566, 372, 32)`: Dismissed → ClearFeedback + UpdateUi; painted via ApplyNotice from host (compact uses `noticeBar` now; old `errBar`/`noteBar` deleted).
    - Footer: Subtle `btnFooterDash` 140×30 at `(16, 604)` icon `dashboard` text `Dashboard` Click `ShowDashboard()`; Subtle `btnFooterMini` 120×30 at `(164, 604)` icon `mini` text `Mini` Click `ShowMini()`. (y 604..634; bottom 46 loose → shift: use y 640? Let me place footer at `(16, 638)` → 638..668, bottom margin 12. And noticeBar at `(16, 598, 372, 32)` → 598..630; accounts ends 558, gap 40? Let's lay cleanly: status 62..90; power 98..194; headline 198..220; adminRow 222..242; ipRow 246..290; stats 298..370; accounts 378..558; noticeBar 566..598; footer 606..636; bottom margin 44 remains for breathing — fine (center content vertically by shifting whole body +16? Not needed; keep 44px bottom slack? That looks bottom-heavy. Instead distribute: add +8 to gaps → accounts 386..566, noticeBar 574..606, footer 614..644, bottom 36. Fine. Builder may distribute leftover ≤ 12px across gaps for vertical balance; list exact Ys final.)
    - Remove old fields `lblServer`, `lblSession`, `lblDetail`, `lblIP` kept? `lblIP`, `lblReg` kept. Remove `noteBar`, `errBar`, `modeDashboard/modeCompact/modeMini`, `ModeCell`, `StatCol`, `tileTint` (unused after rewrite), `modeDashText` etc.
  - `UpdateUi()` new mapping: chipStatus, headline, `btnPower`? (Compact has no primary hero button — wait spec compact layout list has no "فعال کردن" FluentButton: power toggle is the action. OK.) stats values (`-` or `0.0 Mbps`), IP/Reg, `lblAccount` (compact caption `AccountLabelText`), `SyncAccountCombo`, sync Z-order rows, `ApplyNotice()`, `btnAdminAct` visibility, `tray.Text = "Atlan Breaker - " + UiText.StatusFull(...)`; `power` state. `UpdateFromState` on dash/mini calls unchanged. `lblTimer.Text` from uiTimer.Tick and UpdateUi.
  - `SyncAccountCombo`: rows 344×38, pitch 41; Pick handler: if `svc.SwitchAccount(idx)` { `ClearFeedback(); SetFeedback(UiText.MapServiceMessage("Account switched."), "ok"); QueueRefresh(true); } Delete handler: existing logic then `ClearFeedback(); SetFeedback(UiText.MapServiceMessage("Account removed."), "ok"); QueueRefresh(true);` (also clears S.Error first). Row font handled by AccountRow.
  - `RunTestUi()`: button disable; `ClearFeedback(); SetFeedback(UiText.TestConn + "…", "warn")`; thread → `svc.RunConnectionTest()`; back on UI: `btnTestLink.Enabled=true; UpdateUi(); bool ok = S.TestMsg...` Actually `RunConnectionTest()` returns bool ok (existing signature `public bool RunConnectionTest()`). Use returned bool; set `SetFeedback(UiText.MapServiceMessage(S.TestMsg ?? ""), ok ? "ok" : "err")`; `UpdateUi()`.
  - `Compact_FormClosing`: drop `settingsForm` refs; keep others; `ShowSettings()` → `ShowDashboard(); dash.ShowPage(ShellPage.Settings);`.
  - `ApplyLanguage`: ApplyFormDirection(this); mini; dash.LayoutForLanguage; `addDlg`; refreshers; `UpdateUi()`. Ensure everything in compact registers refreshers or is updated in UpdateUi.
  - `ApplyThemeModeLive` → static core `public static void ApplyThemeModeLiveOn(Form[] forms, ThemeMode mode)` used by host instance method and OnboardingForm; instance method uses this/mini/dash.
  - Keyboard: unchanged Ctrl+Enter toggle, Ctrl+1 compact, Ctrl+0 dashboard, Ctrl+3 mini.

- [ ] **Step 1: Rewrite `CompactForm` UI ctor + methods** per Interfaces. Update `ApplyNotice()` to target the new `noticeBar` field (old `errBar`/`noteBar` deleted), wire `noticeBar.Dismissed` to `ClearFeedback()` + `UpdateUi()`, and clamp the saved compact position into `Screen.PrimaryScreen.WorkingArea` on load (`x = Math.Max(wa.Left, Math.Min(x, Math.Max(wa.Left, wa.Right - Width)))`, same for y) before applying `Location`.
- [ ] **Step 2: Build temp exe (0 warnings) + screenshots**

`-Mode compact -Lang fa -Theme dark`, `-Lang en -Theme light` with seeded 2 accounts → check 404×680 window (total height ≤ 728 incl. title bar), no clipping, all text Vazirmatn, Vazirmatn sizes/weights, accounts card shows 2 rows, footer buttons visible, admin row (non-elevated state since harness runs non-elevated) fits.
- [ ] **Step 3: Commit**

```
git add apps/win/breaker.cs
git commit -m "feat(win): compact window redesign (404×680, theme toggle, icons, notice bar)"
```

---

### Task 8: Mini window restyle (300×104)

**Files:**
- Modify: `apps/win/breaker.cs` (`MiniForm` class; remove `MiniGlyph` text buttons; `PulseDot` untouched; `SparkCtrl/ChartCtrl` fonts if needed)

**Interfaces:**
- Consumes: `Icons.Draw`, `Theme.Type` scale, `PowerToggle(ShowText=false)`, `FluentButton` Subtle icon-only (`IconKind` = `expand`, `close`), `UiText.*`, `host.TogglePower()`, `host.FocusCompact()`, `host.SaveWindowPos()`.
- Produces: same public surface (`ApplySavedPos`, `UpdateFromState`); client `300×104`; rounded card paint radius `Theme.RadMini` 16; drag behavior preserved (skip clicks on power + 2 buttons).
- Layout (LTR; FA mirrored using manual X flip on labels/buttons because this is a borderless painted form — existing mini mirrored via RightToLeftLayout; keep existing approach `ApplyFormDirection(this)` + local positions since direct children mirror automatically; verify in screenshot):
  - Row 1: `LogoPicture` mono 40×22 at `(12, 14)`; `lblName` H3 11 SemiBold at `(60, 8)`; trailing `power` PowerToggle 36×36 at `(202, 8)` ShowText=false; `btnExpand` FluentButton Subtle 24×24 icon `expand` at `(242, 14)`; `btnClose` Subtle 24×24 icon `close` at `(270, 14)`; Click handlers: expand → `host.FocusCompact()`, close → `host.SaveWindowPos(); Hide();`.
  - Row 2: `dot` PulseDot 10×10 at `(62, 32)`; `lblStatusMini` CaptionStrong 9 Medium at `(76, 29)` text `UiText.StatusShort(...)`.
  - Row 3 (y 58..92): stat1: `capDownM` Caption Text2 at `(14, 62)` text Download; `lblDown` value type 12f Bold AccentText at `(14, 76)` AutoSize ("0.0 Mbps"/"-"); stat2: `capUpM` at `(128, 62)` Upload; `lblUp` at `(128, 76)` color Violet; trailing server: `capSrvM` Caption at `(202, 62)` text Server; `lblServer` CaptionStrong 9 Medium at `(202, 78)` text `AtlanCore.DnsHost` width 86 ellipsis. Check fits: value "100.0 Mbps" at 12pt Bold ~ 80px wide → x 14..94 < 128 ✓; lblUp x 128..208 overlaps server at 202 for wide values (e.g. "12.4 Mbps" ~70px → ends 198 ok). Use value 11.5f Bold to be safe and server caption at `(210, 62)` width 78. Builder adjust within 300px.
  - `UpdateFromState`: values, dot color/pulse, status text `UiText.StatusShort`, power state, name color; when FA ensure status text aligns naturally.
  - `UiText.StatusShort` returns same state words.
- [ ] **Step 1: Rewrite `MiniForm` constructor + `MiniGlyph`/`MiniStat` removal** per Interfaces.
- [ ] **Step 2: Build temp exe + screenshots** mini FA dark, EN light → verify 300×104, no "x"/"^" text, icons crisp, no clipping.
- [ ] **Step 3: Commit**

```
git add apps/win/breaker.cs
git commit -m "feat(win): mini widget restyle (vector icons, Vazirmatn scale)"
```

---

### Task 9: Global cleanup + copy/icon/font audits

**Files:**
- Modify: `apps/win/breaker.cs`, `apps/win/theme.cs` (delete dead code; fix any leftover strings/icons)

**Interfaces:**
- Consumes: Task 1–8 results.
- Produces: clean tree, zero warnings, audits passing.
- [ ] **Step 1: Greps** (PowerShell Select-String over `apps/win/breaker.cs` + `apps/win/theme.cs`):
  - `Segoe|MDL2|Fluent Icons|IconGlyph|IconFont|IconFamily|GlyphMissing|DrawIcon` → only allowed hits: none outside comments (delete stale comments too).
  - `Theme\.Font\(|Theme\.FontFa\(|Theme\.FontAuto\(|HasFa\(` → zero code hits; delete those methods from `theme.cs` and delete `LatinFamily` remnants. Keep `Theme.Type` and helpers.
  - ` · ` inside `UiText` values → zero hits (allow only the literal ` · ` string patterns used by `MapServiceMessage` matching `S.DurationText` composition in hero? Hero uses ` · ` separator between duration and bytes? Spec subline example uses ` · ` as separator — that's a non-language data separator; allowed. Audit only `UiText` mixed-language leftovers: grep for `[A-Za-z]+ · ` patterns inside `UiText` → zero.)
  - `SettingsForm|MapCtrl|ModeCell|DashModeCell|SegCell old|statForm|noteBar|errBarD|lblElevD|QuickActions|ServerPerf|NeedsAdmin|ElevatedNote|Connect\b|Disconnect\b` (old UiText names) → zero references (verify removed from UiText too).
  - `_fontLatin|_fontIcon|_glyphMissing|LangSwitch.hover` → zero; build shows 0 warnings.
- [ ] **Step 2: Dead-code check** for new members with a single occurrence (declaration only): remove unreferenced new helpers/fields; keep `Theme.Type` etc. used.
- [ ] **Step 3: Copy audit:** dump all `UiText` property values in FA and EN (temporary script reading the source or a compiled reflection probe in temp dir) and confirm every user-visible string is single-language per mode, no `اتصال/متصل` outside `وصل` state word + `تست اتصال` + onboarding/admin text where "اتصال" means internet connection in error copy (allowed: `ErrNoPublicIp` "اتصال را بررسی کنید" = internet connection, not status). Confirm zero hard-coded user-visible literals in forms (grep for quoted Persian strings in `breaker.cs` → none; quoted English visible literals like `"00:00:00"`, `"-"`, `"Atlan Breaker"` (window title/brand) allowed).
- [ ] **Step 4: Build temp exe inside `$env:TEMP\ab\audit` from a clean copy of `apps/win` and verify 0 warnings + run the 4 base screenshots again.**
- [ ] **Step 5: Commit**

```
git add apps/win/breaker.cs apps/win/theme.cs
git commit -m "chore(win): remove dead code, finish Vazirmatn/icon/copy audits"
```

---

### Task 10: Final verification, full screenshot matrix, release build, report

**Files:**
- Create: `.superpowers/sdd/2026-12-15-windows-modern-shell/final-report.md` (untracked report per repo convention — do NOT git add `.superpowers/`), screenshots in same folder.
- Build artifact: `apps/win/AtlanBreaker.exe` (gitignored) via `build.ps1` default output.

- [ ] **Step 1: Build final exe**
  `powershell -NoProfile -ExecutionPolicy Bypass -File G:\dns ui\repo\apps\win\build.ps1` → exit 0, 0 warnings, prints size.
- [ ] **Step 2: Screenshot matrix with the final exe** (use temp run dirs; harness copies the repo exe):
  - dashboard (shell): FA dark, FA light, EN dark, EN light — `-ExtraJson '{"accounts":["1234567890abcdef","fedcba0987654321"],"active_account":0}'`.
  - compact: FA dark, FA light, EN dark, EN light.
  - mini: FA dark, EN light.
  - onboarding (welcome step): FA dark, FA light, EN dark, EN light — `-Mode dashboard -ExtraJson '{}'`.
  Save all under `.superpowers/sdd/2026-12-15-windows-modern-shell/`. Inspect each: window dimensions (shell 1086×703-ish incl. borders → client 1080×672; compact total ≤ 728 tall; onboarding 860×560; mini 300×104), no clipped/overlapping text, Vazirmatn weights visible, icons crisp, dark/light palettes applied.
- [ ] **Step 3: Regression checklist (manual, report honestly what was/wasn't executed):**
  - Empty settings → onboarding gate (shot); seeded accounts → shell opens.
  - Owner to verify live (needs network/panel): welcome → «افزودن حساب کاربری» → paste invalid link (error inline) → paste valid link (verifies with panel, registers IP, enters Dashboard), theme toggle live + persists, language toggle live, connect/disconnect elevation dialog (AdminGateDialog → UAC), restore DNS, register IP, test connection, add/switch/delete account, settings page theme/remember-window, tray menu, hotkeys Ctrl+Enter/Ctrl+0/Ctrl+1/Ctrl+3, last-mode restore, saved positions.
- [ ] **Step 4: Write `.superpowers/sdd/2026-12-15-windows-modern-shell/final-report.md`** with build result, audit grep outputs, screenshot list, what was verified vs. what needs owner click-through.
- [ ] **Step 5: Commit** (only tracked files if any fixups were needed during verification; report/screenshots stay untracked).

---

## Review Focus

1. **Settings file without accounts / empty array / corrupt JSON** — `LoadAccounts` must return zero accounts for `{}` and `{"accounts":[]}` and still accept legacy `atlan-dns.txt` / legacy raw text; otherwise onboarding is skipped or phantom accounts load. Pinned by Task 1 harness cases 1–6.
2. **Onboarding closed by X/Esc or killed** — must exit with no tray icon and no host window, and must leave no partial account saved; a link that fails format/IP/panel checks must leave the user on the link step with the inline error and the account list unchanged. Pinned by Task 5 code path + gate harness shot (empty settings → onboarding).
3. **Theme/language toggled while multiple windows are open and during onboarding** — every visible window repaints live (no stale BackColors, `ThemeToggle` highlight follows `Theme.IsDark`), choice persists in `atlan-breaker.json`, and FA mirrors sidebar/onboarding without clipped labels. Pinned by Task 4 color-map plumbing + Task 5–8 screenshots in both languages/themes.
4. **Feedback bar stickiness** — a test result must appear once and auto-dismiss after 6 s (no re-display every 3 s tick from `S.TestMsg`), a DNS error stays until × or next action, and the × clears both `S.Error` and host feedback. Pinned by Task 4 `ApplyNotice` wiring and Task 7 `RunTestUi`/`RunTestFromDashboard`.
5. **Long accounts/tokens and ≥3 accounts** — account rows keep 2 visible rows with wheel scroll at 40/38px heights, long tokens/labels ellipsize without pushing buttons or trash hit-zone, and an empty account list after deleting the last account shows «حسابی ثبت نشده» with add button still usable. Pinned by Task 6/7 `SyncDashCombo`/`SyncAccountCombo` with 2 seeded accounts and empty-state code paths.
