# Android Shell Redesign — short design

Date: 2026-12-16. User approved approach A ("A اوکیه") after the Android DNS fixes shipped and were confirmed working on a real phone.

## Intent

Bring the Android app's presentation to the same product level as the Windows/Linux shells: a 4-tab shell (Dashboard, Connection, Settings, Log), Vazirmatn typography, a light/dark palette taken from the Windows tokens, and service info/status the user can read at a glance. No behavior regressions on the DNS path that was just verified.

## Constraints

- No new third-party dependencies (plain Android Views + programmatic UI, same as today). APK stays small.
- No Material/Compose rewrite; keep `ir.atlanbr.dns` package, minSdk 26, targetSdk 34.
- `DnsVpnService` tunnel logic, `TokenParser`, `PublicIpProbe`, `TcpWire`, `DnsWire` stay behavior-identical; only additive status reporting and notification text change.
- Brand: آتلان‌برکر / Atlan Breaker; DoH host stays `plus.atlanbr.ir`; panel host stays `my.atlanbr.ir`.
- FA default; EN available; RTL layout for FA.

## Design

- **Tabs (bottom navigation, custom LinearLayout of 4 items with simple vector icons drawn as TextViews / ImageViews from VectorDrawable XML):** داشبورد، اتصال، تنظیمات، لاگ.
- **Dashboard tab:**
  - Hero card: big status headline (DNS فعال است / غیرفعال / در حال…), big power button (primary accent), sub text with self-test result or hint, public IP + last registration result.
  - Subscription card: fetched from `https://my.atlanbr.ir/my/<token>` and parsed (same rules as Core `ServiceInfoParser`: remaining traffic, expiry date + days left, DNS requests today/limit, blocked state). Shows "اشتراک فعال/غیرفعال/تمام‌شده", remaining volume, request quota, expiry. Refresh button. Empty state when no token.
  - Server card: server IP 94.184.37.126, ping latency measured by ICMP (`InetAddress.isReachable` fallback TCP/443 connect time), transport in use (UDP/DoH) reported by the service.
- **Connection tab:** status of the tunnel (on/off, transport in use UDP/53 or DoH, bound to underlying network), DNS server IP, DoH fallback state («فعال روی 443», hostname not shown in UI), Private DNS warning block, a «تست DNS» action, and guidance steps; the IP registration button also lives here as a secondary action.
- **Settings tab:** token/link field with paste, save, account summary (masked token), language toggle FA/EN, theme light/dark (default dark, persisted), auto-connect on app open (auto-starts tunnel when permission already granted), version/about, "روشن کردن DNS آتلان"/"خاموش" remains available in Dashboard hero; move nothing DNS-critical out of reach.
- **Log tab:** in-app ring buffer of recent events (announce result, self-test rcode, transport switches, tunnel start/stop, errors) with timestamps, persisted in SharedPreferences (last ~200 lines), refresh/clear.
- **Visual system:** dark default (`bg #10151C`, `card #1C2126`-like solid, stroke `#24FFFFFF`, text `#FFFFFF`, text2 `#C2C8D2`, accent `#0E7490` / accent text `#22D3EE`, ok `#6CCB5F`, err `#FF99A4`, warn `#F7B500`, violet `#B394FF`) and light (`bg #EDF1F5`, `card #FFFFFF`, stroke `#24000000`, text `#1B1B1B`, text2 `#4A4F57`, accent `#0E7490`, ok `#107C10`, err `#C50F1F`). Rounded cards 14dp, buttons 10dp. Vazirmatn variable font from `src/AtlanBreaker.App/Assets/Vazirmatn.ttf` copied to `apps/android/app/src/main/res/font/vazirmatn.ttf` (single variable font file works with `TextView.setTypeface(Typeface.createFromFile(...))` via `ResourcesCompat`-free `getResources().getFont(R.font.vazirmatn)`; weight via `Typeface.create(font, weight, italic)` on API 28+, fallback normal on 26–27).
- **Persistence:** SharedPreferences `atlan` adds `theme` ("dark"/"light"), `lang` ("fa"/"en"), `auto_connect` ("0"/"1"), `log` (newline text). Existing `token` key unchanged.

## Approaches rejected

- B (single-page restyle): user picked A; B would leave no subscription/service visibility.
- C (Jetpack Compose): APK size and build time growth, rewrite of verified code, no gain for 4 simple screens.

## Verification

- Unit tests: `ServiceInfoParser` Kotlin port (sample portal HTML fixtures from CoreSmoke: limited, unlimited, requests-only, blocked, 404/none), `UiState`/formatter tests, existing 27 tests still pass.
- Emulator (AVD `atlan`): install debug APK, screenshot all 4 tabs in dark + light, FA; toggle language; register IP; turn VPN on (plain on-status), view Connection tab (transport reported), turn off; log entries appear; no FATAL.
- Real-device check left to user as before (unsigned release unchanged).

## Builder calls

- Theme default dark; light saved across restarts.
- Service info refresh throttled to 5 minutes on resume and after a successful IP registration; manual refresh always fetches.
- Ping via `InetAddress.getByName(server).isReachable(1500)` has no ICMP on Android for unprivileged apps on many devices; fallback is measured TCP connect to `plus.atlanbr.ir:443` (or the server IP) and labeled «تأخیر اتصال» if ICMP fails.
- Transport display comes from the service via a static volatile field + broadcast to the activity; when off, shows «—».
- Log is capped at 200 lines, timestamps `HH:mm:ss`, stored in prefs.
- Auto-connect: only starts the tunnel directly when `VpnService.prepare` returns null; otherwise leaves it to the user button (no surprise permission dialog on launch).
