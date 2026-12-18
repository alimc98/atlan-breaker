# Atlan Breaker — WinForms → WPF (.NET 10, MVVM) migration plan

Date: 2026-12-15. Status: Stage 0 (inspection) complete; implementation
incremental per stages below. The WinForms app (`apps/win`, csc single-exe)
stays buildable and operational at every stage until the Stage 5 cutover.

Brand/visual direction (unchanged): ATLAN BREAKER — BREAK THE LIMITS,
premium glassmorphism, teal/cyan accents, Dark / Light / OLED themes,
FA+EN with RTL. DNS engine and networking behavior are preserved verbatim.

## 1. Current-state inventory (inspected 2026-12-15)

Build: `apps/win/build.ps1` — one `csc` invocation (.NET Framework
4.0.30319), references `System`, `System.Drawing`, `System.Windows.Forms`,
`System.Web`; embeds `Vazirmatn.ttf` + 4 logo PNGs; `icon.ico` beside exe
(optional tray icon). Two source files only: `breaker.cs` (~147 KB) and
`theme.cs` (~104 KB). `gui.cs` (legacy) and `main.go` (Go experiment) are
not in the Windows build path and are out of scope.

`breaker.cs` splits cleanly at line 668:

- **Core (lines 20–668) — portable BCL only, no UI types:**
  - `AdapterInfo2`, `AtlanCore` (static): constants (`my.atlanbr.ir`,
    `94.184.37.126`, `plus.atlanbr.ir`), token parse/read
    (`ParseToken`/`ReadToken`/`ShortToken`), settings load/save,
    accounts load/save, HTTP: public-IP probe, panel announce
    (`/ddns/{token}`), connection test; adapter enumeration + traffic
    counters (`NetworkInterface`), DNS set/restore with JSON backup file,
    UAC elevation (`Process` verb `runas`), admin check (`WindowsIdentity`).
  - `AppState`: plain state + `Changed` event + sample histories.
  - `StateService`: account CRUD, `RefreshAll` sampling loop (counters,
    ping, optional IP announce), `RunConnectionTest`. ThreadPool-based,
    UI-agnostic apart from the `Changed` event.
- **UI (lines 670+)**: `PulseDot`, `AccountRow`, `FlatScrollPanel`,
  `UiFix`, `CompactForm` (host: feedback/theme/lang services, tray,
  timers, navigation), `MiniForm`, `ChartCtrl`, `DashboardForm`
  (shell + Settings page), `AddAccountDialog`, `AdminGateDialog`,
  `AccountLinkValidator`, `OnboardingForm`, `Program2.Main`
  (args `--mini/--dashboard/--elevated`, first-run onboarding gate).

`theme.cs` (UI only, not migrated — re-expressed as XAML resources):
palette tokens for Auto/Light/Dark/OLED, Vazirmatn weight scale,
`UiText` (FA/EN strings + English-service-message mapping), code-drawn
`Icons` set, hand-painted controls (FluentButton/Card/Switch/TextBox,
StatusChip, InfoBar, PowerToggle, NavItemPanel, LangSwitch, ThemeToggle,
Spinner, LogoPicture).

Runtime files beside the exe: `atlan-breaker.json` (settings + accounts),
`atlan-dns.txt` (legacy token), `atlan-dns-backup.json` (DNS backup).

Behavior contracts to preserve (already pinned by the WinForms redesign):
feedback lifecycle (host-owned, 6 s ok auto-dismiss, sticky err),
`LoadAccounts` phantom-key fix, onboarding gate = parse + probe + announce
(no offline bypass), theme modes auto/light/dark/oled persisted as
`auto|light|dark|oled`, window-size/position persistence keys.

## 2. .NET 10 porting blockers in Core (only three)

1. `System.Web.Script.Serialization.JavaScriptSerializer` — removed from
   modern .NET. Used at 9 sites, only for
   `Dictionary<string,object>`, `List<Dictionary<string,object>>`, and
   serializing such dictionaries. Replacement: a small internal JSON
   shim over `System.Text.Json` that materializes numbers as
   `long`/`double` (so existing `Convert.ToInt32`-based getters keep
   working unchanged) and writes settings numbers back as numbers.
2. `HttpWebRequest` (obsolete, SYSLIB0014) — replaced with a shared
   `HttpClient`, same URLs/methods/timeout semantics.
3. Everything else (`NetworkInterface`, `Process` elevation,
   `WindowsIdentity`, `ThreadPool`, `AppDomain.BaseDirectory`) is
   available in `net10.0` unchanged. Core therefore targets plain
   `net10.0` (not `-windows`), which also makes it unit-testable
   headlessly. No live DNS mutation in automated tests.

## 3. Library evaluation

| Candidate | License (verified upstream) | Verdict |
|---|---|---|
| WPF UI (`lepoco/wpfui`, NuGet `WPF-UI`) | MIT | **Adopt.** Fluent controls + `WindowBackdropType` (Mica Win11 / Acrylic fallback), matches current Fluent identity. |
| CommunityToolkit.Mvvm (`dotnet` repo) | MIT (.NET Foundation) | **Adopt.** `[ObservableProperty]`/`[RelayCommand]` MVVM plumbing. |
| MaterialDesignInXamlToolkit | MIT | Reject as primary: Material language conflicts with Fluent/Mica identity; duplicates WPF-UI. Fallback only. |
| Rive / Lottie players | MIT runtimes; Rive free exports carry splash | Not adopted: native player weight vs. current code-drawn icon/pulse animation; revisit only for a specifically justified onboarding animation. |
| Hardcodet.NotifyIcon.Wpf (tray) | MIT (to re-verify at adoption) | Stage 3 candidate vs. in-house Win32 `NotifyIcon` wrapper (prefer in-house if trivial). |

Animations: WPF Storyboards + `VisualStateManager` (WPF-UI control
templates), page cross-fade storyboard, power-button pulse via
Storyboard on a `Canvas`/`Ellipse`. No extra animation packages.

## 4. Target architecture

```
src/
  AtlanBreaker.Core/            net10.0, no UI refs
    AtlanCore.cs  AppState.cs  StateService.cs  JsonCompat.cs
  AtlanBreaker.App/             net10.0-windows, WPF + WPF-UI + MVVM Toolkit
    App.xaml (theme dicts: Themes/Light|Dark|Oled.xaml)
    Views/     MainWindow, CompactWindow, MiniWindow,
               OnboardingWindow, AddAccountDialog, AdminGateDialog
    ViewModels/ Shell, Dashboard, Settings, Compact, Mini,
                Onboarding, AddAccount (CommunityToolkit source gens)
    Services/  CoreService (StateService→Dispatcher bridge),
               ThemeService, LanguageService (FA/EN + FlowDirection),
               NavigationService, DialogService, TrayService (S3)
    Assets/    Vazirmatn.ttf (copied from apps/win), logo PNGs, icon.ico
  AtlanBreaker.CoreSmoke/       net10.0 console — headless Core tests
```

Data flow: `StateService.Changed` → `CoreService` marshals to the WPF
Dispatcher → ViewModels raise `[ObservableProperty]` changes → bindings.
`AppState` stays the single mutable state object (as today); VMs project
it to bindable properties (formatted strings, histories → chart points).

Visual parity targets: shell 1080×672, compact 404×680, mini 300×104,
onboarding 860×560, add-account 420×300; Mica backdrop + translucent
glass cards; teal/cyan accent tokens; Vazirmatn everywhere; code-drawn
icon geometry re-expressed as WPF `Path`/`Geometry` resources
(Iconoir-style strokes, see `docs/THIRD_PARTY_NOTICES.md`).

## 5. Stages (each ends green: WinForms build + WPF Release build + screenshots)

- **S0 — Inventory + this plan.** (done)
- **S1 — Core extraction.** Create `AtlanBreaker.Core` from breaker.cs
  lines 20–668 with the JSON shim + `HttpClient`; `CoreSmoke` console
  tests: `ParseToken` cases, `LoadAccounts` phantom-key cases
  (`{}`/missing/`[]`/valid/legacy-file/corrupt-regex), settings
  round-trip (numbers stay numbers, accounts survive save/load),
  backup JSON round-trip, `ShortToken`. WinForms untouched.
- **S2 — WPF shell skeleton.** Solution + App project; MainWindow with
  sidebar + Dashboard/Settings pages bound read-mostly to Core
  (state, timer, stats, accounts list, theme/lang switching incl. OLED
  segment); Mica; Vazirmatn; screenshots FA/EN × Dark/Light/OLED.
  Args `--dashboard/--mini/--compact` honored for screenshot parity.
- **S3 — Feature parity.** Power toggle/restore/re-register/test
  connection, accounts CRUD + add-account validation flow, onboarding
  gate, Compact + Mini windows, tray + menus, keyboard shortcuts
  (Ctrl+Enter/1/0/3), elevation gate, position persistence,
  `last_mode`/`start_last_mode` semantics.
- **S4 — Release hardening.** `apps/wpf/build.ps1`: `dotnet publish
  -c Release` (single-file self-contained); verify on Win10 (Acrylic
  fallback, no Mica) and Win11 (Mica); .NET 10 OS-support matrix checked
  against Microsoft's lifecycle docs at this stage; settings-file
  compatibility both ways with the WinForms build (same JSON keys).
- **S5 — Cutover.** Parity checklist sign-off (Section 6), default
  build switches to WPF, WinForms folder frozen then removed in a
  separate commit; notices updated (WPF-UI MIT, CommunityToolkit MIT).

## 6. Parity checklist (S5 gate)

Power on/off (DNS set + backup/restore), restore-previous-DNS,
re-register IP, test connection + feedback lifecycle, add/switch/remove
account (incl. last-account delete → onboarding next launch only),
onboarding valid/invalid/cancel paths, elevation approve/deny,
theme auto/light/dark/oled persistence + live switch, FA/EN live switch
+ RTL, tray show/hide/exit + dynamic toggle text, mini drag + hide,
window positions/mode memory, compact/dashboard/mini navigation,
first-run gate with `--elevated/--mini/--dashboard` flags.

## 7. Environment note

This machine initially had **no `dotnet` SDK**. Stage 1 installs the
.NET 10 SDK user-locally (no admin) via `dotnet-install.ps1` into
`%LOCALAPPDATA%\Microsoft\dotnet`; NuGet restore needs network access.
If either is unavailable, S1+ is blocked and reported as such — the
WinForms app remains the shipping build meanwhile.
