# Linux Avalonia GUI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Linux GUI app (Avalonia) with connect/disconnect DNS, status, adapters, accounts/service info, reusing Core logic.

**Architecture:** Add OS-branched platform implementations inside Core (Windows PowerShell unchanged; Linux nmcli/resolvectl + `/sys/class/net` counters + `getuid` admin check) behind existing static APIs. New Avalonia app `apps/linux/AtlanBreaker.Linux` references Core only, with its own slim ViewModels (Dashboard/Connection/Settings/Log pages, EN/FA).

**Tech Stack:** .NET 10, Avalonia.Desktop 11.x, CommunityToolkit.Mvvm. Publish `linux-x64` self-contained single-file compressed.

**Spec:** `docs/superpowers/specs/2026-12-15-multiplatform-design.md` (sub-project 3)

## Global Constraints

- Windows path byte-for-byte behavior preserved (CoreSmoke ALL PASS, harness PASS).
- Brand Atlan Breaker / آتلان‌برکر; no `plus.atlanbr.ir` anywhere in `src/` (Linux app uses `ServerIP`).
- Linux binary name `AtlanBreaker` (no suffix) in `dist/linux/`; nothing pushed.

## Review Focus

- Linux `ListAdapters` with no NetworkManager: resolv.conf fallback returns at least one nameserver row or empty list without throwing.
- `SetDns` on Linux when `nmcli` missing: returns explanatory error string, never throws.
- Counters map keys = interface names matching adapter `Name` (chart/log consistency).
- Avalonia win-x64 publish launches on this Windows VM (UI smoke), linux-x64 publish produces ELF binary.
- Settings/accounts JSON next to exe uses same keys as Windows build.

---

### Task 1: Core platform seam (Linux implementations)

**Files:**
- Modify: `src/AtlanBreaker.Core/AtlanCore.cs` — branch `IsAdmin` (getuid on non-Windows), `ListAdapters`, `AdapterCounters`, `SetDns`, `RestoreOne` by `RuntimeInformation.IsOSPlatform(OSPlatform.Windows)`; add private Linux helpers (`RunCmd` generic process runner with async dual-read, nmcli/resolvectl/sysfs reads). Windows branches keep current PowerShell scripts verbatim.
- Test: `src/AtlanBreaker.CoreSmoke/Program.cs` — add platform-branch smoke (no throw on current OS for ListAdapters/AdapterCounters; Linux-only asserts compiled under `OperatingSystem.IsLinux()` guard where applicable).

**Interfaces:**
- Consumes: unchanged public static API (`ListAdapters()`, `AdapterCounters()`, `SetDns(List<AdapterInfo2>)`, `RestoreOne(AdapterInfo2, List<string>)`, `SaveBackup`, `LoadBackup`, `RestoreAll`, `IsAdmin()`).
- Produces: on Linux, `AdapterInfo2.Name` = interface/connection name, `Index` = 0, `Servers` = configured DNS IPs.

- [ ] **Step 1:** Add CoreSmoke platform smoke case; run on Windows → PASS (Windows branch regression).
- [ ] **Step 2:** Implement OS branches in AtlanCore (Linux: nmcli connection show/modify, resolvectl fallback, `/sys/class/net/*/statistics`, getuid admin).
- [ ] **Step 3:** CoreSmoke ALL PASS; Release build App 0 errors; harness PASS.

### Task 2: Avalonia app scaffold + Dashboard/Connection

**Files:**
- Create: `apps/linux/AtlanBreaker.Linux/AtlanBreaker.Linux.csproj` (net10.0, Avalonia.Desktop, ProjectReference Core)
- Create: `apps/linux/AtlanBreaker.Linux/Program.cs`, `App.axaml`, `MainWindow.axaml` (+code-behind), `ViewModels/{Main,Dashboard,Connection,Settings,Log}ViewModel.cs`, `Services/LinuxStrings.cs` (EN/FA minimal)
- Dashboard: power toggle (SetDns all adapters / RestoreAll), state text (panel DNS active?), ping ms to ServerIP, server IP display, refresh.
- Connection: adapter rows (name, servers, panel/direct chip by ServerIP membership).
- Settings: accounts list add/remove (ParseToken/LoadAccounts/SaveAccounts), service info fetch (FetchServiceInfo) + refresh, auto-connect toggle (existing setting key).
- Log: tail of `atlan-breaker.log` next to exe + refresh.

**Interfaces:**
- Consumes: Core APIs from Task 1 + `StateService` snapshot if convenient, else direct `AtlanCore` calls on timer (5 s refresh) — implementer picks direct calls to avoid Windows timer assumptions.
- Produces: runnable Avalonia window.

- [ ] **Step 1:** Scaffold project; `dotnet build` → 0 errors.
- [ ] **Step 2:** Implement Dashboard + Connection pages bound to Core calls.
- [ ] **Step 3:** Implement Settings + Log pages.
- [ ] **Step 4:** Publish win-x64 self-contained single-file to temp; launch; screenshot via existing shot script pattern adapted to Avalonia window; verify pages render, no crash.

### Task 3: Linux publish + commit + ledger

**Files:**
- Create: `apps/linux/build.ps1` (dotnet publish `-r linux-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o dist/linux`, copies binary as `AtlanBreaker`, chmod note)

- [ ] **Step 1:** Run linux publish → `dist/linux/AtlanBreaker` exists; first 4 bytes ELF (`7F 45 4C 46`) verified in PowerShell.
- [ ] **Step 2:** If WSL available on this VM, run the binary briefly (`timeout`) to smoke-start; else record unverified-runtime note in ledger.
- [ ] **Step 3:** Commit `apps/linux` + Core changes: `Linux: platform DNS in Core (nmcli/resolvectl/sysfs) + Avalonia GUI app`.
- [ ] **Step 4:** Ledger line; final Persian summary to user covering all three sub-projects and open items (Android signing, Linux runtime test limits).
