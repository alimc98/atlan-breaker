# Windows Modern Shell Redesign — Vazirmatn, onboarding, vector icons, copy cleanup

**Date:** 2026-12-15
**Status:** Design for owner approval (approach 2 chosen: "شل واحد مدرن")
**Scope:** `apps/win/breaker.cs` + `apps/win/theme.cs` (+ `build.ps1` if new resources are needed). Presentation, layout, copy, first-run onboarding. Service logic (`AtlanCore`, `AppState`, `StateService`) stays byte-identical.

## Owner complaints (round 6, verbatim essence)

1. All fonts must be Vazir (Vazirmatn); bold/thin weights and sizes must be applied correctly everywhere.
2. On first launch with no account added: show a message, user clicks "Add account", pastes the subscription link, and only enters the app if the link is valid.
3. Icons must be updated.
4. Cards and their contents must be clean — they are too big and badly shaped.
5. Dark/light mode switch must be an icon in the UI so it is easy to toggle.
6. "Connected / Connection" is repeated everywhere; tidy the wording.
7. The footer "DNS change needs administrator" is confusing — what is it for?
8. Overall the app must feel modern and beautiful — "به به، عجب چیزیه".

## Root causes found in current code

- **Fonts:** `Vazirmatn.ttf` already embeds all weights and loads through `PrivateFontCollection` as families `Vazirmatn` (Regular; Bold via `FontStyle.Bold`), `Vazirmatn Thin`, `ExtraLight`, `Light`, `Medium`, `SemiBold`, `ExtraBold`, `Black`. But `Theme.Font()` always uses Segoe UI and `Theme.FontAuto()` sends every non-Persian string to Segoe; only Regular/Bold styles are ever used; `FluentButton` shrink-fit goes down to 7pt.
- **No first-run gate:** `Program2.Main` opens `CompactForm` regardless of `AtlanCore.LoadAccounts().Count`. Accounts card sits mid-page with an inline add button. `AddAccountDialog` → `host.AddAccountFrom` → `StateService.AddAccountByLink` only runs `ParseToken` (format check); nothing is verified against the panel.
- **Icons:** `Theme.IconGlyph` returns Segoe Fluent Icons / Segoe MDL2 Assets codepoints, with a hand-drawn fallback in `FluentButton.DrawIcon`; several places draw icons by hand (check circle, trash, mini "x"/"^", info icons). Mixed styles, OS-font dependent, inconsistent optical sizes.
- **Cards:** `DashboardForm` is a 1200×800 fixed canvas with 12 hand-positioned cards; "Session traffic / Session", "ServerPerf" (map card) and "ServerPerf" (perf card) duplicate data; "Connection" card duplicates the status chip; `CompactForm` is 420×1016 (taller than a 1366×768 laptop work area); `MiniForm` 300×112.
- **Theme switch:** only in `SettingsForm` (separate 420×520 window, segmented Auto/Light/Dark). No quick toggle anywhere.
- **Copy:** `UiText` still returns mixed "FA · EN" strings in `AccountLabelText`/`MapServiceMessage`; "اتصال/متصل" appears in status chip, power button, connection card, connect button, tray, messages. `UiText.NeedsAdmin` ("تغییر DNS نیاز به مدیر دارد") / `ElevatedNote` are gray footer notes (`CompactForm` `note` label, `DashboardForm` `lblElevD`) with no explanation or action.

## Approaches

- **A — Polish in place (rejected by owner):** keep three windows and current card grid, only fix fonts/icons/copy. Low risk but keeps the root causes (manual 1200×800 grid, duplicated cards, no onboarding).
- **B — Modern single shell (chosen):** rebuild `DashboardForm` as the app shell (sidebar + pages: Dashboard, Settings; Onboarding becomes the first-run gate); Compact and Mini are restyled as compact companion windows of the same design system; Vazirmatn everywhere, vector icon set, quick theme toggle, admin hint, copy system. Logic untouched.
- **C — Rewrite UI in WPF/WebView (rejected):** would give the most freedom but breaks the single-exe `csc` .NET Framework 4 pipeline, adds runtime dependencies, and re-implements all state binding. Not justified.

## Goals

- A modern, clean desktop dashboard that fits a 1366×768 screen and looks intentional in both dark and light themes, FA (default, RTL mirrored) and EN.
- One typographic voice: Vazirmatn for every visible text, with a fixed weight/size scale.
- First launch with zero accounts never shows the app UI: welcome → add account → verify link with the panel → enter the app.
- One consistent vector icon set; quick sun/moon theme switch; clear, non-repetitive copy; an understandable admin notice with an action.

## Non-goals

- No changes to `AtlanCore`, `AppState`, `StateService` (DNS set/restore, announce, probe, ping, counters, account storage format). The only logic added is a new validation call that composes existing `AtlanCore.ParseToken`, `AtlanCore.ProbePublicIP`, `AtlanCore.Announce`.
- No Android, web panel, or server changes. No new product features (no auto-update, no new metrics).
- No change to build pipeline (still `build.ps1` + `csc`, single exe, embedded Vazirmatn + logos). No new third-party libraries, no network/CDN assets.
- No settings storage migration: existing keys (`theme`, `lang`, `accounts`, `active_account`, `last_mode`, `start_last_mode`, `*_x/_y`) keep their names and meaning.
- C# 5 syntax only (matches `csc` v4.0.30319).

## Design

### 1. Typography — Vazirmatn only

- **Loading:** keep the existing `FaFamily()` `PrivateFontCollection`; the collection exposes 8 named families + the base family with a real Bold face (verified via `AddMemoryFont`):
  `Vazirmatn` (Regular), `Vazirmatn` + `FontStyle.Bold`, `Vazirmatn Thin`, `Vazirmatn ExtraLight`, `Vazirmatn Light`, `Vazirmatn Medium`, `Vazirmatn SemiBold`, `Vazirmatn ExtraBold`, `Vazirmatn Black`.
- **API:** add `enum FontWeight { Thin, ExtraLight, Light, Regular, Medium, SemiBold, Bold, ExtraBold, Black }` and `Theme.Type(float size, FontWeight weight)` returning cached `Font`s. Vazirmatn covers Latin glyphs, so it is used for FA and EN alike.
- **Remove Segoe from UI text:** `Theme.Font(...)` / `Theme.FontAuto(...)` / `LatinFamily()` become Vazirmatn-returning shims during migration, then are removed once all call sites use `Theme.Type`. Only fallback if the font fails to load at all is `FontFamily.GenericSansSerif`.
- **Scale (pt → weight → use):**

| Token | Size | Weight | Use |
|---|---|---|---|
| `Display` | 22 | Bold | Hero value (session bytes / headline numbers) |
| `H1` | 17 | Bold | Page titles (`داشبورد`, `تنظیمات`), server ping, onboarding headline |
| `H2` | 13 | SemiBold | Card titles |
| `H3` | 11 | SemiBold | Sub-headings, emphasized labels, account row title |
| `Body` | 10 | Regular | Body text, inputs, inactive nav, secondary buttons |
| `BodyStrong` | 10 | SemiBold | Primary button labels, active nav, account names |
| `Caption` | 9 | Regular | Helper text, captions, footers |
| `CaptionStrong` | 9 | Medium | Chips, overlines, legend labels, small buttons |
| `Micro` | 8 | Medium | Absolute minimum; only dense captions |

- **Rules:** no text below 8pt; no shrink-fit below 8pt (fix over-long button labels by shortening the copy or sizing the button, not by shrinking text); Light/Thin/ExtraLight only for decorative large text ≥ 16pt (default: do not use); Persian and English both use the same scale. Charts/labels painted in `ChartCtrl`/`SparkCtrl`/`MapCtrl` use the same font scale.
- **Icons are not fonts** — no icon font remains (see §2).

### 2. Icon system — one vector set

- New `static class Icons` in `theme.cs`: `Icons.Draw(Graphics g, string name, RectangleF box, Color color, float stroke = 1.75f)`. All icons drawn in code on a 24×24 grid with `GraphicsPath`/`Pen` (round caps and joins, `SmoothingMode.AntiAlias`), scaled to `box`. No font glyphs, no external files, identical on Win10/Win11.
- **Names (24 grid):** `power`, `dashboard` (4-tile grid), `compact` (window/sidebar), `mini` (PiP), `settings` (gear), `plus`, `link`, `check`, `check-circle`, `refresh`, `restore` (undo arc), `trash`, `close`, `chevron-up`, `chevron-down`, `expand`, `paste`, `shield`, `sun`, `moon`, `warning`, `info`, `download`, `upload`, `gauge` (latency), `globe`, `user`, `eye`, `eye-off`, `auto` (half sun/moon or monitor).
- **Sizes:** 16px inside buttons/nav (icon box 20–24), 20px in stat tiles (tile 32–36), 24px standalone (hero/topbar). Stroke stays visually constant (1.6–1.8px at 16–24px).
- **Replace:** `Theme.IconGlyph`, `IconFamily`, `GlyphMissing`, `IconFont`, `FluentButton.DrawIcon`, `LangSwitch`/`InfoBar` hand glyphs, `PowerToggle` glyph (redraw from `power`), `MiniForm` "x"/"^" buttons, `MapCtrl` decorations (map card is removed, see §5), `PulseDot` stays a dot.
- `FluentButton.IconKind` / `NavItemPanel.IconKind` / `CardGlyph(kind)` keep the string-kind API but resolve through `Icons.Draw`.

### 3. Visual language — tokens kept, applied consistently

- **Palette:** keep the contrast-verified `Theme` tokens (dark: `Bg #17191D`, `Card #2B2B2B`, `CardAlt #323232`, `Accent #2563EB`, `AccentText #7DB3FF`, `Ok #6CCB5F`, `Err #FF99A4`, `Text #FFF`, `Text2 #B5B5B5`; light: `Bg #E9ECF1`, `Card #FFF`, `CardAlt #F5F7FB`, `AccentText #1D4ED8`, `Ok #107C10`, `Err #C50F1F`, `Text #1B1B1B`, `Text2 #5D5D5D`). Builder may refine surface values only if every text/surface pair used for text stays ≥ 4.5:1 (computed, sRGB).
- **Shape:** card radius 14, button/input radius 10, inner tiles 8, account row 10, pills full. 1px stroke; light mode keeps the soft bottom-only shadow; dark mode flat with stroke.
- **Spacing:** 4px base; page gutter 24; grid gap 12; card padding 16 (hero 20).
- **Cards:** flat surface, no heavy gradients except the optional subtle top-to-bottom card gradient already in tokens; the hero card may carry a faint `AccentWeak` tint to mark the primary surface. No card contains another full card except small inline tiles.
- **Motion:** existing `FadeIn`, switch slide, power pulse retained; the theme toggle animates its selection (~120ms); all respect `Theme.ReducedMotion()`.
- **One idea per card:** each card answers one question; no data is shown twice on the same screen.

### 4. Window architecture

| Window | New role | Size (client, fixed) |
|---|---|---|
| `OnboardingForm` (new) | First-run gate when zero accounts | 860×560 |
| `CompactForm` (host) | Logic owner (StateService, tray, timers, refresh, settings, language/theme plumbing) + its own compact window | 404×648 |
| `DashboardForm` | **Main shell**: sidebar + pages `Dashboard` and `Settings` (replaces old dashboard + old `SettingsForm`) | 1080×664 |
| `MiniForm` | Floating mini widget (same design system) | 300×104 |
| `AddAccountDialog` | Modal add-account dialog used after onboarding (restyled, validated) | 420×280 |

- Every window must fit a 1366×768 screen (working area ≈ 1366×728) including title bar.
- `SettingsForm` class is removed; Settings becomes a page of the shell. `CompactForm.ShowSettings()` → `ShowDashboard()` then `dash.ShowPage(Settings)`. Compact's gear button does the same. Tray "تنظیمات" does the same.
- `ShowDashboard()` opens the shell on the Dashboard page; sidebar items "فشرده" and "مینی" call `host.FocusCompact()` / `host.ShowMini()` (existing navigation semantics).
- `DashboardForm` keeps its public surface (`UpdateFromState`, `ApplySavedPos`, `LayoutForLanguage`) and the host-driven state flow (`S.UpdateFromState` on every state change). Hotkeys unchanged (Ctrl+Enter toggle in all windows, Ctrl+1 compact, Ctrl+0 dashboard, Ctrl+3 mini).
- Saved positions (`compact_x/y`, `dashboard_x/y`, `mini_x/y`, `settings_x/y`) keep working; clamp into the working area on show. `settings_x/y` becomes unused.
- RTL: FA mirrors the whole shell (sidebar on the right, `RightToLeftLayout` as today + manual X for the shell's own children via the existing `origXs`/`LayoutForLanguage` pattern). Hand-painted controls check `UiText.IsFa` for icon/label order.

### 5. Main shell — `DashboardForm` (1080×664)

**Sidebar (208px wide, full height, `Theme.SideBg`, 1px separator on the content side):**
- Top: brand lockup (`LogoPicture`, 176×56) + app name (H3) + tagline (Caption, `Text2`).
- Nav (36px high items, 8px gap, icons 18px + label Body/BodyStrong, selected = `CardAlt` fill + 3px `Accent` bar on the leading edge + `AccentText` icon):
  1. داشبورد / Dashboard → shows Dashboard page (selected on Dashboard page)
  2. فشرده / Compact → opens compact window
  3. مینی / Mini → opens mini window
  4. تنظیمات / Settings → shows Settings page
- Bottom (y ≈ height − 56): `LangSwitch` (92×28) + `ThemeToggle` (76×28) side by side, 8px gap; version caption (`v2.2`) beneath is optional.

**Content header (x = 232, width 824, y 18..52):**
- Page title H1 (`داشبورد` / `Dashboard`) + short subtitle Caption (e.g. `Atlan DNS` / `plus.atlanbr.ir`).
- Opposite side: `StatusChip` (state word, 150×28) + session timer (CaptionStrong, `00:00:00`).

**Dashboard page grid (x 232..1056; rows with 12px gaps; bottom info-bar zone y 624..656):**

Wireframe (LTR; FA mirrors horizontally):

```
┌ sidebar ┬─────────────────────────────────────────────────────────────┐
│ logo    │ داشبورد  Atlan DNS                  [● وصل]  00:12:30         │
│ name    │ ┌─ hero ───────────────────────────────────────────────────┐  │
│ tagline │ │  (power)   DNS فعال است                  IP عمومی          │  │
│         │ │   88px     00:12:30 · 12.4 MB            1.2.3.4          │  │
│ ▸داشبورد│ │            [خاموش کردن]  ↺  ⟳            IP ثبت شد         │  │
│  فشرده  │ └───────────────────────────────────────────────────────────┘  │
│  مینی   │ ┌ دانلود ──────┐ ┌ آپلود ──────┐ ┌ تأخیر ──────┐              │
│  تنظیمات│ │ ↓  12.4 Mbps │ │ ↑  1.8 Mbps │ │ ◔  42 ms    │              │
│         │ └───────────────┘ └─────────────┘ └─────────────┘              │
│         │ ┌ نمای ترافیک ───────────────┐ ┌ سرور ──────────────────┐     │
│         │ │ ● دانلود  ● آپلود    max 20 │ │ plus.atlanbr.ir        │     │
│         │ │ ~~~~~~ chart ~~~~~~~~~~~~~ │ │ 94.184.37.126          │     │
│         │ │ ~~~~~~~~~~~~~~~~~~~~~~~~~~ │ │ 42 ms  پاسخ می‌دهد      │     │
│         │ │                            │ │ ▓▓▓▓▓░░░░░  detail      │     │
│         │ └────────────────────────────┘ └────────────────────────┘     │
│ [FA][☀]│ ┌ حساب‌ها ───────────────────── [تست اتصال] [＋ افزودن حساب] ┐  │
│  v2.2   │ │ (✓) حساب ۱  a1b2…9f0e                            🗑     │  │
│         │ │ ( ) حساب ۲  c3d4…7a6b                            🗑     │  │
│         │ └───────────────────────────────────────────────────────────┘  │
│         │ [i/! info bar: transient message]                              │
└─────────┴───────────────────────────────────────────────────────────────┘
```

- **Hero card** (824×140, radius 14, faint `AccentWeak` tint allowed):
  - `PowerToggle` 84×84 at left (x+20, vertically centered) — same control, new vector power glyph.
  - Headline H1: on → «DNS فعال است» / "DNS is active"; off → «DNS غیرفعال است» / "DNS is off"; no adapters → «آداپتور شبکه پیدا نشد» / "No network adapter found".
  - Subline Body `Text2`: when on → duration + ` · ` + session bytes (`FormatBytes`); when off → one-line hint (see copy table).
  - Primary `FluentButton` Accent (132×38) with power icon: off→ «فعال کردن» / "Turn on"; on→ «خاموش کردن» / "Turn off"; click → `host.TogglePower()`.
  - Two Subtle icon+text buttons (32px) next to primary: «بازگردانی DNS قبلی» (`host.RestoreDns()`) and «ثبت دوباره IP» (`host.QueueRefresh(true)`).
  - When `!S.Elevated`: under the button row, `AdminHint` = shield icon + Caption text «برای تغییر DNS دسترسی مدیر لازم است» + link-button «اجرای مجدد با دسترسی مدیر» (`AtlanCore.ElevateMe()`). Hidden when elevated; no footer note anywhere.
  - Right block (≈190px wide, visually separated): overline CaptionStrong `Text2` «IP عمومی» + IP value H3 (`S.PublicIP ?? NotFound`) + register result Caption (`UiText.MapServiceMessage(S.RegMsg)`, 2 lines, ellipsis). Mirrors to the left side in FA.
- **Stat cards** (3 × 266×82, 13px gaps): tinted 32px icon tile (`download` Accent, `upload` Violet, `gauge` Ok) + Caption label + H2 value (`12.4 Mbps`, `42 ms`, `-` when unavailable). Sparkline right-aligned 64×22 optional; the Traffic card already carries history, so stat cards may drop sparklines for cleanliness (builder call: keep if it fits without crowding).
- **Traffic card** (496×162): title H2 «نمای ترافیک» + legend (`● دانلود`, `● آپلود`, Caption) + max label (Caption, `Text2`, right aligned); `ChartCtrl` inside, `Theme.Stroke` grid, `Accent`/`Violet` series.
- **Server card** (316×162, gap 12): title H2 «سرور»; host `plus.atlanbr.ir` (H3); server IP Caption; ping H1 (`42 ms` or `یافت نشد`); state Caption (`سرور پاسخ میدهد` Ok / `سرور پاسخی نداد` Err); rounded progress bar (track `Bar`, fill Ok/Err); detail Caption (`S.Detail`, 1 line ellipsis). One server card only — the duplicate map card and the duplicate `ServerPerf` title are removed.
- **Accounts card** (824×132): header row inside the card: title H2 «حسابها» + right side buttons: Subtle «تست اتصال» (test icon, calls `host.RunTestFromDashboard()`) and Accent «افزودن حساب» (plus icon, opens `AddAccountDialog`); both 30–32px high. Below: `FlatScrollPanel` with `AccountRow`s (height 40, pitch 44, shows 2 rows, wheel scroll), rows full inner width; active row = `AccentWeak` fill + `Accent` border + check circle; trash icon (`Icons.trash`, `Err` on hover) at trailing edge. Empty state (all accounts deleted while running): Caption text «حسابی ثبت نشده» + the add button still available.
- **InfoBar zone** (y 624, 824×32): one shared `InfoBar` at the bottom of the content column. Sources: `S.Error` (Err) takes priority; otherwise test result / account action message / validation message (Ok or Warn). Hidden (`Visible=false`) when empty. All strings mapped by the single-language mapper (§9).
- **Removed from the old dashboard:** topbar mode tabs (now in sidebar), "Connection" card, "Session" card (duration + session bytes move to hero; public IP + register message move to hero right block), map card (`MapCtrl`), `lblElevD` footer, `settingsForm` window.

**Settings page (same shell, content column, cards ≈ 824 wide, stacked with 12px gaps):**
- Title H1 «تنظیمات» + subtitle Caption.
- **Appearance card:** segmented 3 cells with icons (`auto`, `sun`, `moon`) and labels «خودکار/روشن/تیره»; behaves like today (`host.Settings["theme"]=…`, `host.ApplyThemeModeLive`, `SaveSettingsNow`); selected cell = `AccentWeak` + `AccentText`.
- **Startup card:** row «حفظ مد پنجره» + `FluentSwitch` (existing `start_last_mode` key/handler).
- **About card:** logo lockup + «Atlan Breaker» (H3) + version Caption + `plus.atlanbr.ir` Caption + admin row: shield icon + «دسترسی مدیر: فعال/غیرفعال» + (when not elevated) button «اجرای مجدد با دسترسی مدیر».
- No other settings are added.

### 6. Theme toggle (quick dark/light switch)

- New `ThemeToggle : Control` (76×28 pill, like `LangSwitch` visually): two halves — left `sun` icon, right `moon` icon (visual order fixed in both languages). Selected half = `AccentWeak` fill + `Accent` border + `AccentText` icon; unselected = `Text2` icon. Effective selection follows `Theme.IsDark`.
- Click on sun → `ThemeMode.Light`; click on moon → `ThemeMode.Dark`; persist `settings["theme"]` (`"light"`/`"dark"`), then `host.ApplyThemeModeLive(mode)` + `host.SaveSettingsNow()`. From `Auto`, a click resolves to the explicit opposite of the currently effective theme. `Auto` stays selectable in Settings only.
- Keyboard: Tab focus, Left/Right moves focus, Space/Enter activates; focus ring like `LangSwitch`.
- Placement: main shell sidebar bottom (next to `LangSwitch`), Compact header (next to gear button), OnboardingForm corner. In Compact/Onboarding the toggle calls `Theme.ApplyMode` + refresh via the existing color-map walk (host helper), so every open window updates live.

### 7. Compact window — `CompactForm` (404×648)

- Keep all existing handlers and public methods (`TogglePower`, `RestoreDns`, `QueueRefresh`, `ShowMini`, `ShowDashboard`, `FocusCompact`, `ShowSettings`, `ShowAddDialog`, `ApplyLanguage`, `ApplyThemeModeLive`, etc.).
- Layout (single column, gutter 16, inner width 372):
  - Header 52px: mono logo (44×24) + «Atlan Breaker» H3 + `plus.atlanbr.ir` Caption; trailing: `ThemeToggle` (76×28) + gear icon button Subtle 32×32 (`settings` icon → `ShowSettings()`).
  - Status row: `StatusChip` (state word) + timer CaptionStrong at trailing edge.
  - Power block: `PowerToggle` 112×112 centered; no "ON/OFF" text inside (state is in the chip + headline); below it Headline H2 («DNS فعال است» / «DNS غیرفعال است») — one state statement, not a second chip.
  - IP row: overline CaptionStrong «IP عمومی» + IP value H3 + register message Caption (1 line ellipsis) + trailing icon-only Standard button `refresh` (re-register, tooltip «ثبت دوباره IP»).
  - Stats card (372×80): 3 columns (label Caption + value H2; download AccentText, upload Violet, latency Ok).
  - Accounts card (372×~196): title H2 «حسابها»; `FlatScrollPanel` 2 rows (40px rows, pitch 44); button row: Accent «افزودن حساب» (plus icon, → `ShowAddDialog()`) + Standard «تست اتصال» (check icon, → `RunTestUi()`), 34px high.
  - `AdminHint` row (shield + Caption + link-button «اجرای مجدد با دسترسی مدیر») shown only when not elevated.
  - `InfoBar` (372×32) for transient messages (test result, account messages, errors).
  - Footer: two Subtle buttons «داشبورد» (dashboard icon → `ShowDashboard()`) and «مینی» (mini icon → `ShowMini()`).
- The old 420×1016 window, `lblServer`, `lblSession`, `lblDetail` footer lines, mode-cell bar and bottom `note` label are removed; session bytes/duration and server detail live in the shell only.

### 8. Mini window — `MiniForm` (300×104)

- Rounded 16px card (`Card` fill, 1px stroke, light shadow; same paint as today), draggable by background.
- Row 1: mono logo 40×22, name «Atlan Breaker» H3, trailing: `PowerToggle` 36×36 and two icon-only Subtle buttons 24×24 (`expand` → `host.FocusCompact()` — or `ShowDashboard()`? keep existing target `host.FocusCompact()`; `close` → hide as today).
- Row 2: status dot (PulseDot, colors by state) + status word CaptionStrong.
- Row 3: two stat blocks: Caption «دانلود» + value H3 AccentText; Caption «آپلود» + value H3 Violet; trailing host `plus.atlanbr.ir` Caption Bold (`Text`). All text Vazirmatn; no "x"/"^" text buttons.

### 9. Onboarding — first-run gate (`OnboardingForm`, 860×560)

- **Gate:** in `Program2.Main`, before resolving mode/theme: if `AtlanCore.LoadAccounts().Count == 0` → show `OnboardingForm` via `ShowDialog()`. If it returns anything other than `OK`, exit (no tray icon, no main window). On success (account saved + `last_mode` set to `"dashboard"` in settings) continue to the normal startup path → the shell opens on the Dashboard page.
  - `--elevated`, `--mini`, `--dashboard` starts with zero accounts also show onboarding first (after an elevated relaunch accounts already exist, so it is skipped).
  - Deleting the last account while the app is running does not reopen onboarding; it only gates the next launch.
- **Layout (860×560, fixed, rounded DWM corners, FA/EN mirrored):**
  - Left brand panel (~340px, `Accent`→`AccentHover` vertical gradient): logo lockup (light/mono variant per theme), app name H1 white + tagline (Caption, white 80%), three short bullets with `check-circle` icons (e.g. «اتصال امن DNS», «حسابهای نامحدود», «تست واقعی اتصال» — final copy builder drafts in FA/EN).
  - Right panel (`Theme.Bg`): top-right corner `LangSwitch` + `ThemeToggle` (live, persisted); centered content column (~400px) per step.
- **Step 1 — Welcome:** icon badge (shield/logo mark, 44px), headline H1 «به Atlan Breaker خوش آمدید» / "Welcome to Atlan Breaker", body Body `Text2` «برای شروع، حساب کاربری خود را اضافه کنید.» / "Add your account to get started.", primary Accent button «افزودن حساب کاربری» / "Add account" (56px tall on this screen), secondary Subtle text button «خروج» / "Quit" (closes with Cancel).
- **Step 2 — Link:** back chevron button (→ step 1), headline H1 «حساب خود را وصل کنید» / "Connect your account", caption «لینک حساب را از پنل بگیرید و اینجا بچسبانید.» / "Copy your account link from the panel and paste it here.", `FluentTextBox` 400×44 (Vazirmatn, placeholder «لینک پنل یا توکن» / "Panel link or token"), inline `Paste` button (clipboard icon, Standard, 40px), primary Accent button «بررسی و ورود» / "Verify and continue" (48px, full width), feedback row (`InfoBar` style) for errors/progress. Enter submits.
- **Validation (shared by onboarding and `AddAccountDialog`):**
  1. `tok = AtlanCore.ParseToken(input)`; null → error: «این لینک معتبر نیست. لینک پنل یا توکن را وارد کنید.» / "This link isn't valid. Paste your panel link or token." (stay on step 2).
  2. Background thread: `ip = AtlanCore.ProbePublicIP(out ipErr)`; null → error «آدرس عمومی اینترنت پیدا نشد. اتصال را بررسی و دوباره تلاش کنید.» / "Couldn't find your public IP. Check your connection and try again."
  3. `AtlanCore.Announce(tok, ip, out err)`; false → error «پنل این لینک را نپذیرفت. درست بودن لینک را بررسی کنید.» / "The panel didn't accept this link. Check that it's correct." (network errors use the same retryable message).
  4. Success → step 3 briefly: spinner + «حساب تأیید شد؛ در حال ورود…» / "Account verified. Opening…", then save: `AtlanCore.SaveAccounts(new List<string> { tok }, 0)`, `settings["last_mode"]="dashboard"`, persist, `DialogResult = OK`.
  - While checking: buttons disabled, spinner animates (new small `Spinner : Control` in `theme.cs`, 18px arc, respects reduced motion), field read-only.
  - No "skip" path: closing the window (X/Esc) asks nothing and exits (user can only enter the app with a verified account).
- **`AddAccountDialog` (post-onboarding):** same visual system (Vazirmatn, vector icons, real `close` icon instead of "x"), uses the same validation with the same progress/error states; on success calls `host.AddAccountFrom(tok, out msg)` with the already-parsed token (existing method/persistence path unchanged) and closes with OK → `host.QueueRefresh(true)`.

### 10. Copy system — one language, one word per meaning

- **Vocabulary (fixed terms, do not substitute synonyms):**

| Meaning | FA | EN |
|---|---|---|
| Connection state (chip, tray tooltip, mini, sidebar footer) | وصل / قطع / نیمهوصل / بدون شبکه | Connected / Disconnected / Partial / No network |
| Primary power action (hero button, tray toggle) | فعال کردن / خاموش کردن | Turn on / Turn off |
| Hero headline | DNS فعال است / DNS غیرفعال است / آداپتور شبکه پیدا نشد | DNS is active / DNS is off / No network adapter found |
| Hero off-hint | برای فعال شدن، روی «فعال کردن» بزنید | Press "Turn on" to activate DNS |
| Restore / re-register | بازگردانی DNS قبلی / ثبت دوباره IP | Restore previous DNS / Register IP again |
| Test action | تست اتصال | Test connection |
| Account actions | افزودن حساب / حسابها | Add account / Accounts |
| Server states | سرور پاسخ میدهد / سرور پاسخی نداد | Server is replying / Server did not reply |
| Admin hint | برای تغییر DNS دسترسی مدیر لازم است | Changing DNS requires administrator access |
| Admin action | اجرای مجدد با دسترسی مدیر | Restart as administrator |

- **Rules:** the state word appears in the chip only (plus tray tooltip and mini status); the hero states the outcome in a sentence, not a second chip; no second "Connection" card; no "اتصال DNS"/"Cut connection" wording (action is «فعال کردن / خاموش کردن»); "تست اتصال" is the only remaining use of "اتصال" as an action name. Mixed "FA · EN" strings are forbidden everywhere (including `AccountLabelText`, `MapServiceMessage`, test results, tray menu, tooltips). Service-class English messages keep coming from `StateService`; `UiText` maps each to a single-language human sentence (drop the old «فارسی · English» pairs in `MapLine`).
- **Message mapping (single language, short):**
  - "Link not recognized…" → «این لینک معتبر نیست…» / "This link isn't valid…"
  - "Account added and selected." → «حساب ذخیره شد» / "Account saved"
  - "That account is already saved…" → «این حساب قبلاً ذخیره شده است» / "Account already saved"
  - "Account switched." → «حساب عوض شد» / "Account switched"
  - "Account removed." → «حساب حذف شد» / "Account removed"
  - "IP registered…" → «IP ثبت شد» / "IP registered"
  - "IP registration failed…" → «ثبت IP ناموفق بود؛ دوباره تلاش کنید» / "Couldn't register IP. Try again."
  - "Public IP not found…" → «آدرس عمومی پیدا نشد» / "Public IP not found"
  - "Administrator approval was not given…" → «دسترسی مدیر داده نشد؛ DNS تغییر نکرد» / "Administrator access wasn't granted. DNS was not changed."
  - "DNS was not set…" → «DNS تنظیم نشد؛ دوباره تلاش کنید» / "DNS wasn't set. Try again."
  - Test results (`TestMsg` lines) → collapse to one concise sentence per language (e.g. «تست اتصال موفق بود» / «تست ناموفق: …» with the specific failing step).
- Account label: FA «حساب ۱ از ۲» (no English suffix, no «·»); EN "Account 1 of 2". Empty state: «حسابی ثبت نشده» / "No account yet".
- **Admin notice (replaces the confusing footer):** the hint sits next to the power action that needs it (hero in shell, under power in Compact), explains *why* («برای تغییر DNS دسترسی مدیر لازم است»), and offers the action «اجرای مجدد با دسترسی مدیر» (`AtlanCore.ElevateMe()`). When an elevation-requiring action is clicked without admin rights, show a clear dialog (`AdminGateDialog` or `MessageBox`): title «دسترسی مدیر لازم است», body «برای تغییر DNS ویندوز، برنامه باید با دسترسی مدیر اجرا شود.» and «ادامه» → `ElevateMe()` / «انصراف». The footer notes (`note`, `lblElevD`) and `UiText.ElevatedNote` are deleted.

### 11. Plumbing and cleanup

- `ApplyLanguage()` keeps working: every new label/button/title registers a refresher (or uses `UiText` at paint time); `LayoutForLanguage()` handles the shell's sidebar side and per-control X mirroring; OnboardingForm implements its own mirroring on lang toggle.
- Theme switching: `ApplyThemeModeLive(mode)` must also cover `OnboardingForm` and the removed/added forms; `ThemeToggle` instances read `Theme.IsDark` at paint time; the color-map walk resets `BackColor`/`ForeColor` of static labels as today.
- Delete: `SettingsForm`, `MapCtrl`, old `Card/SegCell/DashModeCell/ModeCell/LatinFamily/IconFamily/GlyphMissing/IconFont/IconGlyph/FluentButton.DrawIcon`, `LangSwitch.hover` (removes the only build warning), old footer labels. Keep `PulseDot`, `AccountRow` (restyled via `Theme.Type`), `ChartCtrl`, `SparkCtrl`, `FluentCard`, `FluentSwitch`, `FluentTextBox`, `InfoBar`, `PowerToggle`, `NavItemPanel`, `LangSwitch`, `LogoPicture`.
- `build.ps1`: unchanged unless new embedded resources are added (none planned; logo bitmaps and Vazirmatn are already embedded).

### 12. Data mapping (nothing lost)

| AppState / source | New place |
|---|---|
| `IsOn`, `AnyOn`, `HasAdapters` | State chip (shell header, compact, tray, mini status), hero headline + power button |
| `DurationText` | Shell header timer + hero subline when on; Compact timer |
| `SessionBytes`, `Since` | Hero subline when on |
| `DownMbps/UpMbps/Ping`, `HistDown/HistUp/HistPing` | 3 stat cards (+ optional sparkline), Traffic chart, Server card ping/bar |
| `PublicIP`, `RegMsg` | Hero right block (IP + register message); Compact IP row |
| `AccountLabel`, `Accounts`, `ActiveAccount` | Accounts card (rows, count in title/caption), Compact accounts card |
| `TestMsg` | Shared InfoBar (and `AddAccountDialog`/onboarding feedback) |
| `Error` | Shared InfoBar (Err), priority over other messages |
| `Detail` | Server card detail line |
| `Elevated`, `Busy` | `AdminHint` visibility, primary button disabled/busy states, elevation dialog |
| `DnsHost`, `ServerIP` | Sidebar/brand, Server card, hero |

### 13. Verification

- Build: `powershell -ExecutionPolicy Bypass -File apps/win/build.ps1` → exit 0, **0 warnings** (clears the existing `LangSwitch.hover` CS0414).
- Greps: zero `Segoe`/`MDL2`/`Fluent Icons`/`IconFont` references; zero `Theme.Font(`/`FontAuto(` legacy call sites; zero « · » mixed-language strings in `UiText`; no `NeedsAdmin`/`ElevatedNote` footer usage.
- Screenshots (temp exe + seeded `atlan-breaker.json`, FA/EN × dark/light): onboarding welcome, link step, checking, error; shell Dashboard; shell Settings; Compact; Mini; AddAccountDialog. Check: no clipping/overlap, Vazirmatn weights visible, icons aligned, RTL mirrored, nothing exceeds 1366×728.
- First-run smoke: empty settings → onboarding appears, main UI hidden; invalid-format link shows inline error and stays; window close exits. Valid-link path and panel failures require a live panel/link (owner verifies; builder verifies format-invalid + offline/public-IP-failure paths and code inspection).
- Theme toggle: sun/moon switches all open windows live, persists across restart; `Auto` still available in Settings.
- Language toggle: FA↔EN live on every form including onboarding, layout mirrors, no mixed strings.
- Regression: connect/disconnect + elevation flow, restore DNS, re-register, test connection, account add/switch/delete, tray menu, hotkeys, last-mode restore, saved positions, light-mode shadows, reduced-motion.

## Owner decisions already given

- Approach 2 (modern single shell) chosen.
- First run without account: welcome → «افزودن حساب کاربری» → paste link → verify with panel → only then enter.
- All fonts Vazirmatn; weights/sizes correct; icons refreshed; cards clean; quick dark/light icon toggle; copy cleanup; admin footer explained/replaced.

## Builder calls (settled in this doc)

- Window sizes: shell 1080×664, compact 404×648, mini 300×104, onboarding 860×560 — all sized to fit 1366×768.
- Settings becomes a shell page; `SettingsForm` removed.
- Server "map" card removed (duplicate of Server perf card); session/IP/register data folded into hero.
- Link validation = parse + public IP probe + `Announce` (same check `TestConnection` uses); applied to both onboarding and post-onboarding add-account dialog.
- Validation network failures block entry with a retryable message (no offline bypass).
- Exact palette values stay as the contrast-verified tokens; minor surface refinements allowed with ≥ 4.5:1 text contrast.
- Icons are code-drawn vectors (no icon font, no image files).
