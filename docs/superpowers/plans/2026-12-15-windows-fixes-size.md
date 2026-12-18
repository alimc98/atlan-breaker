# Windows fixes, code review, size Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix «اطلس‌برکر» typo, remove `plus.atlanbr.ir` from Windows UI, review Core+App and fix found bugs, ship compressed 78 MB exe.

**Architecture:** String/display-only changes in App VMs + Core const removal; bug fixes in Core with CoreSmoke tests; publish flag change in `apps/wpf/build.ps1`.

**Tech Stack:** .NET 10, WPF-UI 4.3, CommunityToolkit.Mvvm. Build via Release `dotnet build`; smoke via `src/AtlanBreaker.CoreSmoke`.

**Spec:** `docs/superpowers/specs/2026-12-15-multiplatform-design.md` (sub-project 1)

## Global Constraints

- Brand is Atlan Breaker / آتلان‌برکر everywhere user-visible.
- `plus.atlanbr.ir` must not appear in `src/` after this plan; `my.atlanbr.ir` (PanelHost) stays.
- Windows behavior otherwise unchanged; CoreSmoke ALL PASS; harness PASS; nothing pushed.

## Review Focus

- Uppercase `/DDNS/<TOKEN>` pasted link: ParseToken must still extract the token.
- PowerShell child process emitting large stderr: RunPS must not deadlock or hang (timeout).
- Corrupt/legacy settings JSON: LoadAccounts tolerance unchanged after edits.
- Compressed single-file exe launched with no `DOTNET_ROOT`: must show dashboard (measured 78.1 MB).
- Any remaining `DnsHost` reference: compile breaks it in, grep confirms zero in `src/`.

---

### Task 1: Typo + remove DnsHost display

**Files:**
- Modify: `src/AtlanBreaker.App/Services/UiText.cs` (FA strings «اطلس‌برکر» → «آتلان‌برکر» ×3)
- Modify: `src/AtlanBreaker.Core/AtlanCore.cs` (delete `DnsHost` const)
- Modify: `src/AtlanBreaker.App/ViewModels/{Shell/Dashboard/Mini/Compact/Connection/Settings}ViewModel.cs` (host text = `AtlanCore.ServerIP`; Connection = `ServerIP` alone)

**Interfaces:**
- Consumes: `AtlanCore.ServerIP` = `94.184.37.126` (unchanged).
- Produces: no `DnsHost` symbol anywhere.

- [ ] **Step 1:** Edit the 3 FA strings in `UiText.cs`.
- [ ] **Step 2:** Replace each `AtlanCore.DnsHost` usage listed above with `AtlanCore.ServerIP`; delete the const.
- [ ] **Step 3:** `grep DnsHost|plus.atlanbr.ir src/` → zero hits. Release build → 0 errors.

### Task 2: Code review Core + App, fix bugs with tests first

**Files:**
- Read/test: `src/AtlanBreaker.Core/{AtlanCore,StateService,ServiceInfo,JsonCompat}.cs`, `src/AtlanBreaker.App/{App.xaml.cs, Services/*.cs, ViewModels/*.cs, Views/MainWindow.xaml.cs}`
- Modify: `src/AtlanBreaker.Core/AtlanCore.cs` (`RunPS` async dual-read + try/catch; `ParseToken` case-insensitive `/ddns/` offset)
- Test: `src/AtlanBreaker.CoreSmoke/Program.cs` (add uppercase `/DDNS/` ParseToken case; add RunPS-equivalent guard only if directly testable, else harness)

**Interfaces:**
- Consumes: existing `ParseToken(string) -> string`, `RunPS(string) -> string` (private).
- Produces: same signatures; `ParseToken("https://my.atlanbr.ir/DDNS/AB12CD34EF")` returns `AB12CD34EF`.

- [ ] **Step 1:** Review all listed files; bug list written in ledger before fixes.
- [ ] **Step 2:** Add CoreSmoke case: uppercase `/DDNS/` token extraction. Run → FAIL before fix.
- [ ] **Step 3:** Fix `ParseToken` offset computation case-insensitively.
- [ ] **Step 4:** Fix `RunPS`: start process in try/catch (missing powershell → ""), read stdout+stderr via `ReadToEndAsync` both, wait with timeout, kill on timeout.
- [ ] **Step 5:** Run CoreSmoke → ALL PASS; Release build 0 errors; harness PASS (EN+FA seeds).

### Task 3: Compressed publish 78 MB

**Files:**
- Modify: `apps/wpf/build.ps1` (add `-p:EnableCompressionInSingleFile=true` to publish args)

**Interfaces:**
- Consumes: existing publish pipeline to `dist\AtlanBreaker.exe`.
- Produces: `dist\AtlanBreaker.exe` ≈ 78 MB, self-contained, standalone launch verified.

- [ ] **Step 1:** Edit build.ps1.
- [ ] **Step 2:** Run build.ps1 → Published line ≤ 85 MB.
- [ ] **Step 3:** Launch `dist\AtlanBreaker.exe --dashboard` from a clean temp dir (seed json only, no DOTNET_ROOT) → alive with main window; kill by PID.

### Task 4: Commit + ledger

- [ ] **Step 1:** `git add src apps docs` (docs by path), commit `Windows fixes: Atlan name typo, drop plus host display, review bugfixes, compressed 78MB publish`.
- [ ] **Step 2:** Append ledger lines to `.superpowers/sdd/2026-12-15-windows-modern-shell/progress.md`.
