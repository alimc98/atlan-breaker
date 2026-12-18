# Atlan Breaker multiplatform + fixes — design

Date: 2026-12-15. User decisions (same day): compressed 78 MB Windows build; full Avalonia GUI for Linux; revive existing Kotlin Android app. Brand name is **Atlan Breaker / آتلان‌برکر** (never Atlas/اطلس).

## Intent

Fix user-visible defects in the Windows WPF app, shrink its executable, and ship the same product on Android and Linux GUI.

## Sub-project 1 — Windows fixes, review, size

- Typo: `UiText.PanelDns`, `ConnViaPanel`, `ConnDirectOnly` FA strings say «اطلس‌برکر»; change to «آتلان‌برکر».
- Remove `plus.atlanbr.ir` from Windows UI: `AtlanCore.DnsHost` const deleted; the six usages (Shell/Dashboard/Mini/Compact/Connection/Settings VMs) show `ServerIP` (`94.184.37.126`) instead. Actual DNS never used the hostname (Windows sets DNS by IP); panel host `my.atlanbr.ir` stays (functional DDNS/portal).
- Full code review of Core (AtlanCore, StateService, ServiceInfo, JsonCompat) and App (App, CoreService, UpdateService, AppLog, TrayService, UiText, ViewModels, MainWindow code-behind). Known suspects to verify/fix: `RunPS` sequential stdout/stderr `ReadToEnd` deadlock risk and missing timeout; `ParseToken` `/ddns/` offset uses case-sensitive `StartsWith` after case-insensitive search (uppercase URLs break). Fixes land with tests in CoreSmoke/harness.
- Size: `apps/wpf/build.ps1` gains `-p:EnableCompressionInSingleFile=true` → measured 78.1 MB self-contained single-file, launches standalone (verified). Trimming is blocked for WPF (NETSDK1168); framework-dependent 10.4 MB rejected by user (needs .NET 10 Desktop Runtime on user PCs).

## Sub-project 2 — Android revive

Existing Kotlin app `apps/android` (namespace `ir.atlanbr.dns`, VpnService DNS by `SERVER_IP`). Remove `plus.atlanbr.ir`: delete `DOT_HOST`/`DOH_URL` constants and the DoT/DoH instruction lines in `MainActivity.kt`; keep VPN guidance with the plain IP. Build requires JDK 17 + Gradle wrapper (absent in repo and this VM; Android SDK 34 present) → install Temurin JDK 17 user-locally, generate wrapper (Gradle 8.9, AGP 8.5.2, Kotlin 2.0.20), assemble debug and release APKs, verify with `aapt2 dump badging`.

## Sub-project 3 — Linux Avalonia GUI

Core is `net10.0` but its DNS layer is Windows-only at runtime (PowerShell `Get/Set-DnsClientServerAddress`, `Get-NetAdapterStatistics`; `WindowsPrincipal` admin check; `runas` elevation). Introduce a platform seam in Core: OS-branched implementations behind the existing static API surface so the WPF app is unchanged in behavior:

- Windows: unchanged PowerShell paths.
- Linux adapters: `nmcli` connection list (name = interface), DNS servers from `nmcli -g IP4.DNS connection show <name>` (fallback `/etc/resolv.conf` nameserver lines), counters from `/sys/class/net/<iface>/statistics/{rx,tx}_bytes` keyed by interface name, `netstat`-free. `Index` stays 0 on Linux; identity is `Name`.
- Set/restore DNS: `nmcli connection modify <con> ipv4.dns <ip>` + `ipv4.ignore-auto-dns yes` (restore = auto from DHCP: `ipv4.dns ""` / ignore-auto-dns no), `nmcli connection up` reapply guarded. Where nmcli unavailable, fall back to `resolvectl dns/ revert` via systemd-resolved.
- `IsAdmin`: WindowsPrincipal on Windows; `getuid()==0` P/Invoke on Linux/macOS (wrapped, false on error).
- `ElevateMe`: Windows unchanged; Linux `pkexec` preferred, else false (GUI is run elevated by user where needed).

New app `apps/linux/AtlanBreaker.Linux` (Avalonia Desktop, `net10.0`, references Core): single window with Dashboard (power toggle sets/restores DNS on all adapters, state, ping to ServerIP, server IP), Connection page (adapters with panel/direct chips), Settings page (accounts/token add-remove, service info fetch/refresh, auto-connect, theme follows system), Log page (Core-independent file log reused conceptually; Linux app writes the same `atlan-breaker.log` format). EN/FA strings minimal in-app (FA default). Publish: `dotnet publish -r linux-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true` → `dist/linux/AtlanBreaker` (no `.exe`). Also publishable for win-x64 to smoke-test the UI on this machine.

## Constraints

- Nothing pushed to git remote, ever, without explicit user instruction.
- Windows behavior preserved: CoreSmoke ALL PASS, harness PASS, Release build 0 errors, single-instance/elevation semantics untouched.
- No new runtime dependency for end users on Windows (compressed self-contained).
- Android APK signed with debug key for now (release signing needs user keystore later).
- Linux GUI cannot be runtime-tested on this Windows VM unless WSL exists; verification = win-x64 Avalonia publish + launch here, linux-x64 publish + binary inspection.

## Approaches rejected

- MAUI for Android/Linux: extra workload installs here, existing Kotlin app already implements VpnService.
- Framework-dependent Windows build: rejected (Runtime prerequisite on user PCs).
- Trimmed Windows build: blocked by WPF (NETSDK1168, measured).
