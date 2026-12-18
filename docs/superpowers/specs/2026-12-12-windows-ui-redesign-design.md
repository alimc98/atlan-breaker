# Windows UI Redesign — Fluent Design

**Date:** 2026-12-12
**Status:** Approved (owner confirmed) — awaiting plan
**Scope:** `apps/win/breaker.cs` presentation layer only. Core networking untouched.

## Goal

Reskin the Windows helper (dashboard + compact + mini modes) with modern
Fluent design tokens, bilingual Persian/English UI. No behavior change:
same public-IP registration flow, adapter DNS set/restore, account
link/switch, traffic sampling, elevation, tray/mini switching.

## Non-goals

- No change to `AtlanCore`, `StateService`, `AppState` logic.
- No new features, no new modes.
- `gui.cs` and `main.go` in `apps/win/` stay as-is (not built).
- Later phases (Android, web panel) get their own specs.

## Current state (verified 2026-12-12)

`breaker.cs` (~2270 lines) is a hand-painted WinForms app: dark neon
palette (`Ink` class), custom `PowerBtn`/`DarkBtn`/`LinkTextBox`/
`AccountRow` controls, `SparkCtrl`/`ChartCtrl`/`MapCtrl` painters, three
forms (`CompactForm`, `DashboardForm`, `MiniForm`) driven by a shared
`AppState` + `StateService`. Build: `csc.exe` (framework 4.x), single-file
exe, no project file. English-only UI today.

## Design system — `Theme` token class

Replace `Ink` constants with a `Theme` class holding resolved colors for
the active mode. All forms/controls read tokens; no hard-coded hex in
paint code after the migration.

### Modes

- Dark (default) and light, following Windows user theme:
  read `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`
  value `AppsUseLightTheme` at startup. Falls back to dark.
- Tokens switch atomically; forms repaint on `WM_SETTINGCHANGE` is out of
  scope for v1 (restart picks the new theme) — note in UI if trivial.

### Color tokens (accent family = panel blue)

| Token | Dark | Light |
|---|---|---|
| `Bg` | `#202020` | `#F3F3F3` |
| `Card` | `#2B2B2B` | `#FFFFFF` |
| `CardAlt` | `#323232` | `#F9F9F9` |
| `Stroke` | `rgba(255,255,255,0.09)` | `rgba(0,0,0,0.08)` |
| `Text` | `#FFFFFF` | `#1B1B1B` |
| `Text2` | `#A3A3A3` (secondary) | `#5D5D5D` |
| `Accent` | `#60A5FA` | `#2563EB` |
| `AccentText` | `#FFFFFF` | `#FFFFFF` |
| `Ok` | `#6CCB5F` | `#107C10` |
| `Warn` | `#FCE100`→ `#F7B500` | `#9D5D00` |
| `Err` | `#FF99A4` | `#C50F1F` |
| `InfoBarBg` (error) | `#44272A` tint | `#FDE7E9` |

Rule: semantic colors only for state (status dot, InfoBar, progress);
cards stay neutral. Accent used for primary action, selected nav,
active toggle.

### Shape & spacing (Fluent)

- Corner radius: card 8, button 4, input 4, chip full (pill).
- 1px stroke on cards/buttons; no drop shadows except flyout/card hover
  (WinForms: draw soft offset rect, keep subtle).
- Spacing scale 4/8/12/16/20/24; card padding 16; gap 12.
- Window corner rounding on Win11 via DWM
  (`DwmSetWindowAttribute` 33) — best-effort, no-op elsewhere.

### Typography

- Latin: `Segoe UI Variable Text` (fallback `Segoe UI`).
- Persian glyphs: `Vazirmatn` (already embedded/shipped as
  `Vazirmatn.ttf`). WinForms font fallback handles mixed runs; verify
  visually.
- Scale: title 20 semibold, subtitle 14, body 13, caption 11, metric
  value 28 semibold, metric label 12.

### Language — bilingual

- Persian headings/labels with English technical terms retained
  (e.g. «اتصال به DNS اطلس · Connect»). Right-to-left layout for
  Persian-dominant screens; numbers/IP/hostnames stay LTR.
- Status strings: «متصل · Connected» etc. Existing `StateService`
  English messages remain the data source; UI maps them to bilingual
  labels (mapping table in plan). No service-layer string changes.

## Controls (new shared set, replaces Ink-era painters)

- `FluentButton` — variants: Accent (primary), Standard, Subtle.
  States: hover/pressed/disabled. Keyboard focus rectangle.
- `FluentCard` — Panel with radius+stroke paint; hosts title+content.
- `StatusChip` — pill with dot + text; color by state
  (on=Ok, partial=Warn, off=Text2, checking=Text2 pulse).
- `PowerToggle` — large circular/rounded toggle (replaces `PowerBtn`);
  on=accent fill, off=neutral; busy ring while `State.Busy`.
- `InfoBar` — inline message bar (error/warning/success) replacing the
  red error label; auto-hide for success/info.
- `ProgressRing` — indeterminate ring painted on busy; determinate bar
  reused for server performance.
- `NavItem` — sidebar item with accent indicator bar when selected.
- Inputs: `FluentTextBox` (link paste field) with 4px radius, accent
  focus border; account combo/rows restyled to match.

Painters `SparkCtrl`, `ChartCtrl`, `MapCtrl` keep their data APIs;
colors/radii come from `Theme`. Chart grid/axis labels use `Text2`.

## Screens

### Compact (default mode)
Vertical stack, 420px wide:
1. Header: app mark + «اتلس بریکر» / subtitle `plus.atlanbr.ir`.
2. `StatusChip` + duration.
3. `PowerToggle` (connect/disconnect) — Ctrl+Enter.
4. Card «خط شما · This line»: public IP, registration message.
5. Account card: current account label, link-paste field + add,
   switcher rows, remove; test-connection result inline (InfoBar).
6. Actions: «اتصال DNS · Connect», «بازگردانی DNS قبلی · Restore»,
   «ثبت دوباره IP · Re-register».
7. Adapter detail line (caption, Text2).
8. Footer: elevation badge when not elevated; app version.

### Dashboard
- Sidebar (220px): brand block, nav (داشبورد/کامپکت/مینی/حساب‌ها),
  account list, status summary at bottom.
- Topbar: status chip, session timer, mode segmented control.
- Metric cards row: Connection, Download, Upload, Latency, Server —
  icon + label + value + sparkline (existing data).
- Middle row: Session card (bytes + public IP + reg msg), Server map
  card (host, IP tip, map), Quick actions card.
- Bottom row: Traffic overview chart, Server performance (progress bar
  + ping), Session traffic card.
- Error → InfoBar under topbar; elevation notice in footer.
- Layout: fixed grid as today (no responsive reflow; min size kept).

### Mini
- Floating pill: status dot, short status text, mini power button.
  Fluent radius/stroke; drag behavior unchanged.

## Behavior preserved (regression checklist)

- Elevation flow, `--elevated/--mini/--dashboard` args, last-mode memory.
- Ctrl+Enter toggle, Ctrl+1/Ctrl+3 mode keys.
- Tray icon + context menu actions identical.
- Adapter DNS set/restore + backup file behavior identical.
- Account add-by-link validation and messages identical (display mapped).
- Sampling intervals and history lengths identical.

## Files

- Modify: `apps/win/breaker.cs` (only file).
- Possibly split: if file grows unwieldy, extract `Theme`/controls to
  `apps/win/theme.cs` compiled in the same csc invocation — decision in
  plan, must keep single-exe build simple (csc lists both files).
- Build script: add `apps/win/build.ps1` (csc invocation) — currently
  no documented build for C#; script makes verification repeatable.

## Verification

1. `csc` compile clean (warnings ok, errors not).
2. Launch each mode (`compact`, `--dashboard`, `--mini`): screenshot
   check by owner.
3. Toggle connect/disconnect on a throwaway adapter state; verify
   status chip, duration, IP registration message update.
4. Light theme: set `AppsUseLightTheme=1`, relaunch, verify tokens.
5. Bilingual strings: no clipped Persian text at default sizes.

## Risks

- Mixed-script font fallback differences on other machines → keep
  Vazirmatn embedded resource (already the pattern in `gui.cs`).
- DWM rounding API absent on Win10 → feature-check, no-op.
- WinForms custom paint on high-DPI → existing app already hand-paints;
  keep `AutoScaleMode` handling as-is, flag only.
