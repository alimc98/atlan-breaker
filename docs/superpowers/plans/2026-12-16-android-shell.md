# Android Shell Redesign Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 4-tab Android shell (Dashboard / Connection / Settings / Log) with Vazirmatn, FA/EN, dark/light themes, and subscription info parsed from the panel portal page.

**Architecture:** Plain Android Views built programmatically in Kotlin (no new dependencies). `MainActivity` owns state + actions and four page classes; `DnsVpnService` unchanged except publishing live status to `VpnStatus` and reporting the selected transport. Pure-Kotlin helpers (`ServiceInfoParser`, `Fmt`, `AppLog`) are unit tested; UI covered by Robolectric + emulator screenshots.

**Tech Stack:** Kotlin 2.0.20, AGP 8.5.2, compileSdk/targetSdk 34, minSdk 26, JUnit 4 + Robolectric 4.14.1.

**Spec:** `docs/superpowers/specs/2026-12-16-android-shell-design.md`

## Global Constraints

- No new third-party dependencies; APK stays small.
- `DnsVpnService` tunnel logic, `TokenParser`, `PublicIpProbe`, `TcpWire`, `DnsWire` behavior unchanged (only additive `VpnStatus` updates + notification wording).
- Brand آتلان‌برکر / Atlan Breaker; DoH host `plus.atlanbr.ir` stays internal, never shown in UI text; panel host `my.atlanbr.ir` for announce + portal.
- FA default; EN available; RTL layout in FA; dark default theme persisted with light.
- Existing 27 tests pass (updated for the new UI where they assert labels).

## Review Focus

- Portal HTML shapes: limited volume + request quota + expiry, unlimited volume with "(5000 مجاز)", requests-only blocked, 404/empty page → `hasData=false` (no crash).
- Token input: bare token, full `/ddns/` link, full `/my/` link, junk → all route through `TokenParser` and store the extracted token.
- VPN already running when activity reopens → tabs show real on-state/transport, no duplicate announce/tunnel start.
- Panel unreachable / public IP probe fails → announce returns error text, UI shows it, VPN toggle still usable, no crash.
- Service info fetch fails or returns non-2xx → card shows unavailable state with retry, never blank or "active".

---

### Task 1: Pure-Kotlin helpers + tests

**Files:**
- Create: `apps/android/app/src/main/java/ir/atlanbr/dns/ServiceInfo.kt` (`ServiceInfo` data class + `ServiceInfoParser` port of Core `ServiceInfo.cs`, `parsePortal(html: String?, today: LocalDate = LocalDate.now())`)
- Create: `apps/android/app/src/main/java/ir/atlanbr/dns/Fmt.kt` (`formatBytes(long): String`, `faDigits(String): String`, `maskToken(String): String`)
- Create: `apps/android/app/src/main/java/ir/atlanbr/dns/AppLog.kt` (`object AppLog`: `init(context)`, `log(context, line)`, `lines(context): List<String>`, `clear(context)`, cap 200 lines in prefs key `log`)
- Create: `apps/android/app/src/main/java/ir/atlanbr/dns/VpnStatus.kt` (`object VpnStatus { @Volatile var running=false; @Volatile var transport="" }`)
- Test: `ServiceInfoParserTest.kt` (limited, unlimited, requests-only blocked, 404/null/empty), `FmtTest.kt` (bytes units, FA digits, mask)

**Interfaces:**
- Produces: `ServiceInfo` fields mirror Core names (`hasData, blocked, expiresText, expiresDay: LocalDate?, daysLeft: Int?, volumeLimited, remainingBytes, limitBytes, volumeUsedPct, downBytes, upBytes, hasDownUp, requestsLimited, dailyReqLimit, usedReqToday, remainingReqToday, hasReqToday, reqUsedPct`); `Fmt.formatBytes(Long): String`; `Fmt.faDigits(String, Boolean isFa): String`; `AppLog.log(Context, String)`; `VpnStatus.running/transport`.

- [ ] Step 1: write tests first, run `gradlew testDebugUnitTest` → fail (classes missing).
- [ ] Step 2: implement the four files; tests pass.

### Task 2: Theme + string resources

**Files:**
- Create: `apps/android/app/src/main/res/font/vazirmatn.ttf` (copy of `src/AtlanBreaker.App/Assets/Vazirmatn.ttf`)
- Create: `apps/android/app/src/main/java/ir/atlanbr/dns/Theme.kt` (`object Theme`: `apply(activity)` sets palette by prefs `theme` ("dark" default / "light"), `typeface(weight)` via `Resources.getFont(R.font.vazirmatn)` + `Typeface.create(font, weight, false)`, `dp(context, Int)`, `rounded(fill, radius, stroke?, strokeWidth?)` drawable factory, color fields `bg, card, cardAlt, stroke, text, text2, accent, accentText, accentWeak, onAccent, ok, warn, err, info, violet, navBg`)
- Create: `apps/android/app/src/main/java/ir/atlanbr/dns/Strings.kt` (`object Strings { var isFa = true; ... }` all FA/EN labels)
- Create: `apps/android/app/src/main/res/drawable/ic_dashboard.xml`, `ic_connection.xml`, `ic_settings.xml`, `ic_log.xml` (24dp vector paths)

**Interfaces:**
- Produces: `Theme.*` colors/drawable/typeface helpers; `Strings.*` accessors used by pages.

- [ ] Step 1: add assets + Theme + Strings; `gradlew assembleDebug` → BUILD SUCCESSFUL (unused-code warnings acceptable at this step).

### Task 3: Service status hooks + notification wording

**Files:**
- Modify: `DnsVpnService.kt` (only additive): set `VpnStatus.running = true` in `startTunnel` after establish; `false` in `stopTunnel`; reset `VpnStatus.transport = ""` in `startTunnel`; set `VpnStatus.transport = transport` when a transport is selected in `exchange`; notification title «آتلان‌برکر روشن است» / text «کوئری‌های DNS از تونل عبور می‌کنند».

**Interfaces:**
- Consumes: `VpnStatus`. Produces: live `VpnStatus.running/transport` readable from `MainActivity`.

- [ ] Step 1: apply edits; existing tests still pass (`testDebugUnitTest` BUILD SUCCESSFUL).

### Task 4: Shell activity + pages

**Files:**
- Rewrite: `MainActivity.kt` — state fields, `token`, `publicIp`, `regResult`, `statusKind/statusTitle/statusDetail`, `serviceInfo/error/fetchedAt`, `pingMs`, handler ticker (1s UI refresh, ping every 6s), tab host + bottom nav, `saveToken`, `announce()`, `toggleVpn()`, `startVpn()`, `stopVpn()`, `runSelfTest()`, `fetchService(force)`, `measurePing()`, `setTab(index)` persists `last_tab`.
- Create: `DashboardPage.kt`, `ConnectionPage.kt`, `SettingsPage.kt`, `LogPage.kt` (each `class X(private val a: MainActivity) { val view: View; fun refresh() }`).

**Interfaces:**
- Dashboard: hero (headline, detail, primary power button «روشن کردن»/«خاموش کردن», secondary «ثبت IP فعلی», IP line + reg caption), subscription card, server card, refresh pill on subscription.
- Connection: tunnel rows (status, transport, DNS server, DoH fallback, underlying network), «تست DNS» + «ثبت IP فعلی», Private DNS block, steps guidance.
- Settings: account card (token EditText + «چسباندن» + «ذخیره» + masked token + «حذف حساب»), language [فارسی|English], theme [تیره|روشن], auto-connect Switch, About (آتلان‌برکر, «نسخه 0.2.0»).
- Log: lines + «بازخوانی» + «پاک کردن».
- Language/theme changes save prefs and `recreate()`; selected tab preserved in `savedInstanceState` / `last_tab`.

- [ ] Step 1: implement pages + activity.
- [ ] Step 2: update `MainActivityTest.kt` for new labels (tab switching, empty token toast, power button starts service or permission, turn-off state, no plus host / no اطلس in any page text, theme/language pref persistence) + run `gradlew testDebugUnitTest assembleDebug` → all pass.
- [ ] Step 3: bump `versionName` to `0.2.0` in `app/build.gradle.kts`.

### Task 5: Emulator verification + release build + commit

- [ ] Step 1: boot AVD `atlan`, install debug APK, screenshot Dashboard dark FA, Connection, Settings, Log; toggle light + EN; register fake-token IP → status shown; turn VPN on → on-status and Connection transport; turn off; assert no FATAL in logcat.
- [ ] Step 2: `gradlew assembleRelease`; copy both APKs to `dist/android`; `adb emu kill`.
- [ ] Step 3: commit `apps/android` + design/plan docs; ledger lines; push both remotes (branch + main FF) as before.
