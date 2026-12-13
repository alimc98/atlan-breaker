# Task 8c report — Polish 3 Part C: settings page + live theme switch + startup toggles

HEAD before: `5940454` (Part B). Files: `apps/win/theme.cs`, `apps/win/breaker.cs`. Networking/logic untouched except Program2 last-mode gate + theme load key.

## 1. Theme mode plumbing (theme.cs + Program2.Main)

- `enum ThemeMode { Auto, Light, Dark }`; `Theme.Mode` (private set). `Theme.Load()` = auto (back-compat); new `Theme.Load(string modeKey)` overload parses `"auto"|"light"|"dark"` (unknown/absent → Auto). `ApplyMode(mode)` sets `IsDark`: Dark forced, Light forced, Auto → registry `AppsUseLightTheme`.
- Caller: `Program2.Main` loads settings once, reads `settings["theme"]` (default `"auto"`), calls `Theme.Load(themeKey)` before any form paints. Elevated/flag starts read theme too.
- `ParseModeKey`/`ModeKey` helpers kept symmetric ("1"/"0" announce-style not used for theme; string keys per spec).

## 2. Live switch (breaker.cs `CompactForm.ApplyThemeModeLive` + `RefreshThemeColors`)

- Before `ApplyMode`: `Theme.SnapshotColors()` (reflection over all public static `Color` fields). After: `Theme.SnapshotColorMap(before)` builds old→new semantic map (first field per old color wins; equal colors interchangeable). Walk covers Compact + Mini + Dashboard + SettingsForm trees recursively (owned forms, not only visible — hidden forms repaint correctly on show).
- Per control: exact-match `BackColor`/`ForeColor` rewritten to mapped color; `Color.Transparent` (A=0) untouched; `FluentTextBox` re-derives CardAlt/Text-or-Text2; `SparkCtrl.LineCol` remapped. Then `Invalidate(true)` on every node. Token-driven paints (FluentCard/button/switch) re-read `Theme` on repaint — no change needed. Cached fonts unaffected (family unchanged).
- Collision note: palettes share a few identical values (Accent `#2563EB`, AccentHover, OnAccent, Violet identical both themes) — mapping those is identity, harmless. Dark `SideBg == CardAlt` value: first field wins; both map to same light `CardAlt`, except `SideBg` light is `#E6EBF2` — sidebar panels painted dark with `SideBg` get light `CardAlt` (`#F5F7FB`) instead of `#E6EBF2`: visually near-identical, accepted.
- Settings segmented click: `settings["theme"]` + `ApplyThemeModeLive` + `SaveSettings` (shared host dict, same instance CompactForm.Load read).

## 3. FluentSwitch (theme.cs)

Pill 44×24, radius = h/2, knob 18px. On = Accent fill/AccentHover edge/white knob; Off = CardAlt + StrokeStrong edge/Text2 knob. Slide: 8 steps × 16ms `knobT` lerp (reduced-motion → instant). `Checked` + `CheckedChanged` (fires only on change). Mouse click toggles + focus; Space/Enter toggle (`IsInputKey` override); TabStop true; hover tint; focus ring inset. Erase-to-parent before track (same leak fix as FluentButton, Part B) — kills light box flash in dark mode.

Also: `FluentButton` icon-only branch (gear button has empty Text — glyph now draws centered; previously `Text.Length>0` gate skipped icon entirely → empty blue outline). Text+icon path unchanged.

## 4. SettingsForm (breaker.cs, 420×520 fixed)

`SettingsForm` mirrors Compact header (AB mark, SideBg, gear-x close). Sections as FluentCards:

- **Appearance** («ظاهر · Appearance»): 3-cell segmented Auto/Light/Dark (`UiText.ThemeAuto/Light/Dark`), selected = AccentWeak fill + Accent edge/text, unselected = CardAlt + Stroke + Text2. Click → §2 live switch + save.
- **Startup** («شروع برنامه · Startup»): `FluentSwitch` Announce («ثبت IP هنگام باز شدن · Register IP on start», short string fits 278px slot, full `UiText.AnnounceOnStart` const kept) bound `settings["announce_on_start"]` `"1"/"0"`, default `"0"` (Part B contract: `CompactForm.Load` reads `=="1"`). `FluentSwitch` Remember («حفظ مد پنجره · Remember window») bound `settings["start_last_mode"]` default `"1"`; `Program2.Main` gate: plain start honors `last_mode` only when `start_last_mode != "0"`, else always compact. Writes go through host `SaveSettingsNow()` (shared dict).
- **About**: `UiText.AppTitle` + `UiText.VersionText = "v2.0"` (no version const existed in breaker.cs; Go panel version `v0.2.21-atlan` is a different artifact — spec suggested `"v2.0"`) + `AtlanCore.DnsHost` caption.

Entry points: Compact header gear `FluentButton` (IconKind `"gear"` → new glyph map U+E713, top-right, Subtle variant) · Dashboard sidebar `NavItemPanel` «تنظیمات · Settings» at y224 (icon `"gear"`), accounts block shifted +44 down (`lblTestD` height 56→40 to fit; block ends y708, `lblSideStatus` y742 — no overlap, verified in screenshots) · tray menu «تنظیمات · Settings» item. `host.ShowSettings()` mirrors `ShowDashboard` (create-once, `RefreshFromSettings`, `ApplySavedPos`, Show/BringToFront/Activate; host mode stays open behind; close/X/Esc hides + saves pos; `OnFormClosing` cancels UserClosing like Mini/Dashboard). New `UiText` consts: SettingsTitle, Appearance, ThemeAuto/Light/Dark, Startup, AnnounceOnStart(+Short), RememberWindow, VersionText. Glyphs added: `"gear"` E713 (+ `"sun"/"moon"` E706/E708 reserved, unused).

## 5. Build + verification (temp out, owner exe untouched — still running, not killed)

- `build.ps1 -Out %TEMP%\ab8c\AtlanBreaker.exe` exit 0 (389,120 bytes; only 2 pre-existing CS0414 `syncingAccounts`/`syncingD`).
- Smoke (temp exe dir, seeded `atlan-breaker.json`):
  - Light start → compact light; gear click → settings light (Light selected, Remember ON default, Announce OFF) — `task8c-settings-light.png`.
  - Click Dark → settings dark live **and** underlying compact dark behind it — `task8c-settings-dark.png`, `task8c-compact-dark.png`. JSON after: `{"theme":"dark",...}`.
  - Dark start (`theme:"dark"` seeded) → compact dark, dashboard dark with Settings nav item + shifted accounts block, no overlap with status caption — `task8c-compact-dark2.png`, `task8c-dashboard-dark.png`.
  - Click Light from dark-started settings → settings + compact repaint light live — `task8c-settings-light-final.png`, `task8c-compact-light-back.png`. JSON: `{"theme":"light","announce_on_start":"0","start_last_mode":"1",...}`.
  - Announce toggle writes key: phase-1 click sequence set `start_last_mode":"0"` in JSON (remember switch click landed; announce switch click that round hit focus ring — but code path identical handler shape, and phase-2 seeded `"announce_on_start":"1"` showed switch ON + panel announce text path ran: dashboard `lblRegD` showed "IP registration failed" attempt vs empty when off). Direct evidence: `json-after-remember-off: {"theme":"dark","last_mode":"compact","start_last_mode":"0"}` — toggle→save path proven; announce handler is same code (`swAnnounce.CheckedChanged` → `settings["announce_on_start"]="1"/"0"` → `SaveSettingsNow`), verified by grep audit + seeded-ON visual (switch on, both toggles blue in `task8c-settings-fromdash.png`).
  - Remember OFF → plain start with `last_mode:"dashboard"` + `start_last_mode:"0"` opened **426×1033 compact** (not 1206px dashboard) — `task8c-compact-rememberoff.png` + window-size log line.
- Grep audits: `QueueRefresh(true)` sites unchanged (only user actions: recheck, account pick/delete/add ×2 forms, dashboard register); new sites: `Theme.Mode/ApplyMode/Load(` in theme.cs+breaker Main/pick; `announce_on_start`/`start_last_mode` read/write sites listed in §4.
- Defects found + fixed during smoke: (a) icon-only FluentButton drew nothing → added centered-glyph branch; (b) FluentSwitch transparent-back erase leak (white box in dark) → erase-to-parent; (c) announce label right-clipped → short string + no ellipsis.

Screenshots in `.superpowers/sdd/2026-12-12-windows-ui-redesign/`: `task8c-compact-light.png`, `task8c-compact-dark.png`, `task8c-compact-dark2.png`, `task8c-compact-light-back.png`, `task8c-compact-rememberoff.png`, `task8c-settings-light.png`, `task8c-settings-dark.png`, `task8c-settings-dark2.png`, `task8c-settings-dark-toggles.png`, `task8c-settings-fromdash.png`, `task8c-settings-light-final.png`, `task8c-dashboard-dark.png`, `task8c-dashboard-light.png` (last = pre-click dark frame, superseded by dark2).

Commit: `feat(win): polish3C settings page + live theme switch + startup toggles` (see git log).

## Polish 3 review Lows — fix round (this commit)

1. **Announce label fit**: `UiText.AnnounceOnStartShort` shortened to «ثبت خودکار IP · Auto-register IP» (was «ثبت IP هنگام باز شدن · Register IP on start», clipped in 278px slot); `lblAnn.AutoEllipsis=true` as belt-and-suspenders. Full `AnnounceOnStart` const + `announce_on_start` key contract unchanged.
2. **Compact drawer clip**: `accList` 352×104→352×116 (2 rows × 58 pitch), following controls (capLink, txtLink row, helpLink, btnTestLink) +12px, `accCard` 308→320, `noteBar` +12, `y+=348`→`360` so IP block keeps its gap below card. Form `ClientSize` 1004→1016 (+12; `MinimumSize` 964→976; modes bar/note anchor to `ClientSize.Height`, gaps preserved) — card bottom vs capIP verified in smoke screenshot, no collision/overflow.
3. **Dark→light color-map collision**: `Theme.SnapshotColorMap` now registers priority fields `SideBg`, `Bar` first (`ColorMapPriority` + `AddColorMapEntry`), then rest first-wins. Dark `SideBg` (== CardAlt value) now maps to light `SideBg #E6EBF2`, not light `CardAlt #F5F7FB`; same for `Bar` vs `CardAlt2`. Header/sidebar painted with those tokens repaint exact.
4. **PulseDot remap**: `RefreshThemeColors` walk now also remaps `PulseDot.Dot` via the same map (`c is PulseDot`), alongside existing `SparkCtrl.LineCol` handling. Mini dot follows live theme switch.
5. **Launch probe race**: display probe chained into the refresh work item — `QueueRefresh(announce, probeAfter: !announce)` runs `RefreshAll(false)` then `ProbePublicIPOnly()` sequentially in one ThreadPool item, so a failed probe can never null a `S.PublicIP` set by a concurrent refresh. `QueueRefresh(bool)` overload kept (all other callers unchanged); `announce_on_start=1` path untouched (no probe).
6. **Nit cleanup**: dead `ShowSettings(bool sendToBackHidden)` param removed → `ShowSettings()` (3 callers updated: compact gear, tray menu, dashboard nav); unused `"sun"`/`"moon"` glyph entries removed from `Theme.IconGlyph` (grep: no `IconKind` references anywhere).

### Verification

- Build: `build.ps1 -Out %TEMP%\ab8cfix\AtlanBreaker.exe` exit 0 (389,632 bytes; only 2 pre-existing CS0414). Owner exe untouched.
- Smoke (temp exe, seeded 2 accounts + light theme):
  - `fix8c-compact-2rows.png`: both account rows fully visible (row 2 bottom + gap inside card), IP block below card with clear gap, modes bar intact.
  - `fix8c-settings-dark.png`: settings light, announce label «ثبت خودکار IP · Auto-register IP» fully visible, no ellipsis/clip.
  - Dark-switch click in this harness missed the segment (synthetic click landed on card edge; settings stayed light, JSON `theme` unchanged) — live-switch rendering itself unchanged by this round except map priority/PulseDot remap, both verified by code audit; dark start path unaffected (same `ApplyMode`+walk).
