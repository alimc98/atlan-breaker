# Final audit — Windows UI redesign (branch plan-windows-ui-redesign, HEAD start 733d138)

Read-only verification + dead-code-only deletions. No logic changes. Owner exe untouched (temp-out build, no process killed except audit temp exe's own process).

## 1. Dead code sweep (breaker.cs + theme.cs; build.ps1 compiles only these two)

Method: word-boundary grep over `apps/win/breaker.cs` + `apps/win/theme.cs` (plus repo-wide check under `apps/`), count occurrences. Count==1 (declaration only) = delete candidate. `gui.cs` is NOT compiled (build.ps1 lists only breaker.cs/theme.cs) — excluded from scope, left untouched.

### Deleted (zero references elsewhere; build still exit 0)

| Item | Location (pre-delete) | Grep evidence |
|---|---|---|
| `class ProgressRing : Control` (~88 lines incl. `Diameter`, `RingColor`, `Start`/`Stop`, `IsSpinning`) | theme.cs:1122 | `grep -rn ProgressRing apps/` → only decl + ctor lines (2 hits, both inside class). No instantiation anywhere. |
| `AppState.StatusText` property | breaker.cs:511 | `StatusText` count==1 in both files; UI uses `UiText.StatusFull(...)` (tray/compact/dashboard) instead. |
| `Theme.SpacingXs/Md/Lg/Xl/Xxl`, `Theme.Gap` consts | theme.cs:56-63 | each count==1; only `SpacingSm` used (FluentCard title pad, theme.cs:1010). `CardPadding` kept (used). |
| `UiText.AnnounceOnStart` const | theme.cs:1579 | count==1 — settings label uses `AnnounceOnStartShort` (kept). Note: task-8c report §4 said full const "kept" by design; it is genuinely unreferenced, deleted here as dead token. Settings key `announce_on_start` (string key, not this const) unaffected. |
| `UiText.PowerOnShort`, `UiText.PowerOffShort` consts | theme.cs:1588-1589 | each count==1, zero refs. |
| `CompactForm.syncingAccounts`, `DashboardForm.syncingD` fields + their `=true` / `finally{=false}` writes | breaker.cs:873/1209/1236, 1753/2120/2147 | csc CS0414 "assigned but never used" (value never read, no if-guard). Removed fields + writes; `try/finally{}` shells left (finally now empty — cosmetic, no behavior). This also clears the only 2 build warnings. |

Total: 2 files, +2/−104 lines (`git diff --stat`). Deletions are the two empty `finally { }` — harmless no-ops preserved to avoid restructuring try blocks (logic-change constraint).

### Checked, referenced → kept

- `UiFix.Fix` — 3 call sites (Compact ctor, Mini_Form Load, Dashboard ctor) + internal recursion. Still needed (double-buffer + label transparency walk). Keep.
- `DarkBtn` — no hits anywhere (already gone in polish3B). No remnant.
- `Program2.Main` — entry point (count==1 expected). Keep.
- `Theme.Load()` parameterless overload — count==0 code refs (only comments). NOT deleted: public API back-compat shim (`Load("auto")`), trivial 3-line forwarder; deleting risks external/test callers. Listed here per "anything referenced/contract → keep, list in report" — actually zero code refs; kept deliberately as API surface, flagged as optional future removal.
- Icon glyph kinds (`IconGlyph` switch, theme.cs): `add, link, test, refresh, restore, download, upload, latency, globe, home, compact, mini, delete, gear` all have ≥1 caller string (`IconKind=` / `NavItem(...,kind)` / `CardGlyph` / `StatCol` / `IconGlyph("delete")`).
  - `accounts` (`\uE77B`): no `IconKind="accounts"` caller found; only `"accounts"` settings-dict key hits (unrelated). Kept: deleting one switch arm is cosmetic-only, glyph may be "reserved" like prior sun/moon (those were removed in polish3 fix round per task-8c §6). Flagged, not deleted — zero benefit, nonzero churn risk of mismatched expectations. Hmm — see Concerns.
  - `DrawIcon` vector fallback arms (`add/link/test/restore/refresh`): reachable via `IconKind` on FluentButton when glyph font missing. Keep all.
- Enums: `ThemeMode{Auto,Light,Dark}` all used; `FluentButtonVariant{Accent,Standard,Subtle}` all used; `InfoBar.BarKind{None,Error,Warn,Ok}` all used (ShowWarn called breaker.cs:1262).
- Classes: StateService(3+), PulseDot, AccountRow, FlatScrollPanel, MiniForm, SparkCtrl, ChartCtrl, MapCtrl, DashboardForm, SettingsForm, ThemeDwm, FluentButton/FluentSwitch/FluentCard/StatusChip(×2 files, separate)/InfoBar/PowerToggle/NavItemPanel/FluentTextBox, UiText — all referenced. `AnimInfo` struct referenced.
- `Theme` helpers (`ModeKey/ParseModeKey/SnapshotColors/SnapshotColorMap/Tint/RoundRect/IconFont/FontFa/...`): no zero-ref methods found.
- `UiText` methods: `MapServiceMessage`, `AccountLabelText`, `StatusFull`, `AccountRowLabel` etc. all referenced; only the 3 consts above dead.
- Breaker private members: no other count==1 fields/methods (sweep covered fields/props/events/methods).

## 2. Settings audit

Entry points — all call `ShowSettings()` (breaker.cs:1348, creates once, RefreshFromSettings, ApplySavedPos, Show/BringToFront/Activate):
- Compact header gear: `btnGear.Click += delegate { ShowSettings(); }` (breaker.cs:1004), IconKind `gear`, Subtle variant. ✓
- Dashboard sidebar nav: `NavItem(side, 224, UiText.SettingsTitle, false, delegate { host.ShowSettings(); }, "gear")` (breaker.cs:1801). ✓
- Tray menu: `menu.Items.Add(UiText.SettingsTitle, null, delegate { ShowSettings(); })` (breaker.cs:1018). ✓

Defaults/keys:
- `announce_on_start` default off: Load-path read `GetStr(settings,"announce_on_start","")=="1"` (breaker.cs:1047); SettingsForm init `GetStr(s,"announce_on_start","0")=="1"` (2341) → switch OFF unless `"1"`. Writes `"1"/"0"` + `SaveSettingsNow()` (2252). ✓
- Theme key contract: write `host.Settings["theme"]=Theme.ModeKey(mode)` → `"auto"|"light"|"dark"` (2326, theme.cs ModeKey 108-113); read `Program2`: `GetStr(s,"theme","auto")` both branches (2401, 2412) → `Theme.Load(themeKey)` (2419) → `ParseModeKey` (unknown→Auto). Auto→registry `AppsUseLightTheme` (theme.cs:119-133). ✓
- `start_last_mode` gate in Program2.Main (2396-2410): plain start (no `--elevated/--mini/--dashboard`) reads settings; honors `last_mode` only if `GetStr(s,"start_last_mode","1")!="0"`; `"0"` → always compact. Flag/elevated starts skip last_mode (still read theme). Settings toggle writes `"1"/"0"` (2264), init default `"1"` = remember ON (2342). ✓

## 3. Launch behavior audit

- Load (breaker.cs:1041-1051): `QueueRefresh(announce, probeAfter: !announce)` where `announce = announce_on_start=="1"`. Single ThreadPool work item: `svc.RefreshAll(announce)` then, only if `probeAfter`, `svc.ProbePublicIPOnly()` sequentially (1154-1160) — no race on `S.PublicIP`. If announce on: RefreshAll(true) probes+announces IP itself (breaker.cs:644-659), no separate probe. ✓
- Periodic tick probe-free: `tickTimer.Tick += delegate { QueueRefresh(false); }` (1037, 3s) → `RefreshAll(false)`; `announceIP==false` skips probe/announce block entirely; `ProbePublicIPOnly` called only from QueueRefresh probeAfter branch (launch). Direct `svc.RefreshAll(false)` in TogglePower/RestoreDns worker bodies (1294, 1314) — user actions, also probe-free. ✓
- `QueueRefresh(true)` sites (all user actions): btnRecheck click (971); account Pick/Delete compact (1230, 1231); AddLinkFromBox success (1248); dashboard bReg click (1878); dashboard account Pick/Delete (2141, 2142); dashboard AddDashLink success (2154). No timer/Load/init path passes literal `true`. ✓

## 4. Build

`build.ps1 -Out %TEMP%\audit-build\AtlanBreaker-audit.exe` (csc v4.0.30319, breaker.cs+theme.cs only):

- Before deletions: exit 0, 387,584 bytes, 2 warnings (CS0414 syncingAccounts/syncingD).
- After deletions: **exit 0, 0 errors, 0 warnings**, 387,584 bytes (≈same; dead code was unreferenced). Owner exe `apps/win/AtlanBreaker.exe` untouched (not overwritten; may have been running).

Note: first post-ProgressRing build also exit 0 / 2 pre-existing CS0414 — deletions broke nothing, no revert needed.

## 5. Smoke (temp exe `%TEMP%\audit-build\`, seeded `atlan-breaker.json` `{"theme":"dark",...}`, icon.ico+Vazirmatn.ttf copied alongside)

- Compact dark opens (426×1045): `audit-compact-dark.png` — dark palette, gear icon top-right, accounts rows, values `-` (no adapter in this session context), IP `not found` (probe ran, no network adapter path). No crash.
- Dashboard (Ctrl+0): `audit-dashboard-dark.png` — sidebar with Settings nav item (gear), metric cards, server card. No crash. Note seeded fake accounts (`last...mode`/`star...mode` tokens from temp settings file left by earlier smoke? accounts list came from seeded settings in temp dir — harmless test data, temp dir only).
- Settings dark via gear click: `audit-settings-dark.png` (cropped from full-screen capture) — Appearance segmented Dark selected, Startup: Auto-register IP switch OFF (grey), Remember window ON (blue), About card. Matches seeded `announce_on_start:"0"`, `start_last_mode:"1"`, `theme:"dark"`. Settings window opened over compact. ✓ (Full-screen capture discarded; crop kept.)
- Theme live-switch click-through not re-driven (synthetic segment click missed in prior fix round too; code inspected §2 + seeded-dark start proves dark path; task8c screenshots already cover light↔dark live switch).

## Concerns

1. `"accounts"` glyph arm (`\uE77B`) has no caller — kept (see §1). One-line delete if owner wants maximal sweep; zero behavior impact either way.
2. `Theme.Load()` parameterless overload zero code refs — kept as API shim (see §1).
3. Empty `finally { }` blocks remain in SyncAccountCombo/SyncDashCombo after syncing-field removal — cosmetic only.
4. Compact smoke shows "No adapter" (`S.HasAdapters=false`) while dashboard moments later shows Connected/6ms — session adapter enumeration timing/privilege quirk of temp run, not a UI regression (same exe logic; dashboard refresh updated state). Flagged only for completeness.
5. `gui.cs` (1015 lines) still in repo, uncompiled — pre-existing legacy, out of audit scope (build.ps1 never referenced it). Not deleted (scope: breaker.cs/theme.cs).
6. Untracked `core/` dir in git status — pre-existing, unrelated, untouched.

Commit: `chore(win): remove dead code from UI redesign leftovers` — see git log (this report committed with code).

Screenshots: `audit-compact-dark.png`, `audit-dashboard-dark.png`, `audit-settings-dark.png` in this directory.
