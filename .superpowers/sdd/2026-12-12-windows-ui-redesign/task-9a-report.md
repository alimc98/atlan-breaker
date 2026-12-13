# Polish 4A — language split core (task-9a)

**Branch:** plan-windows-ui-redesign · **Base HEAD:** 58cb652 (spec commit ahead of 48ca49d; only `?? core/` untracked, unrelated)
**Scope:** `apps/win/theme.cs` (UiText) + `apps/win/breaker.cs` (`Program2.Main`) only. No RTL, switcher, accounts, colors (Part B).

## Changes

### `UiText.IsFa` + properties (theme.cs ~1432-1565)
- `public static bool IsFa = true;` added.
- **43 const strings converted** to same-named static properties: `public static string X { get { return IsFa ? "<FA>" : "<EN>"; } }`. FA = text before first ` · `, EN = after. Verified by script round-trip vs `HEAD:theme.cs`: all 43 FA/EN pairs re-join to original values, zero ` · ` separators remain in property values.
- **Syntax deviation (forced):** task template `public static string Connect => IsFa ? ...` is C# 6 expression-bodied syntax; build csc is .NET Framework **v4.0.30319 (C# 5)** → CS1002/CS1519 on every property (verified). Used equivalent C# 5 `get { return ...; }` form. Call sites compile unchanged either way.
- Special cases (all as split):
  - `VersionText` "v2.0" both sides.
  - `ChartMax` FA "بیشترین" / EN "max"; `NotFound` FA "یافت نشد" / EN "not found".
  - `Tagline` FA "اتلس بریکر" / EN "Break the Barriers" (split as-is).
  - `AnnounceOnStartShort` FA "ثبت خودکار IP" / EN "Auto-register IP"; `ElevateYesNo` split as-is.

### StatusFull / StatusShort (branch on IsFa)
- StatusFull FA: !has "آداپتر شبکه پیدا نشد" · on "متصل" · any "بخشی فعال است" · off "قطع". EN: "No adapter"/"Connected"/"Partial"/"Disconnected".
- StatusShort FA: !has "بدون آداپتر" (changed from confusing "قطع") · on "متصل" · any "جزئی" · off "قطع". EN: "No adapter"/"Connected"/"Partial"/"Disconnected" (picked "Disconnected" over "Offline" per task).

### AccountLabelText / MapServiceMessage / AccountRowLabel
- `AccountLabelText`: `if (!IsFa) return label;` first line; FA path byte-identical to before (incl. "حسابی متصل نیست · ..." and "حساب N از M  ·  rest").
- `MapServiceMessage`: `if (!IsFa) return msg;` first line; FA `MapLine` table untouched.
- `AccountRowLabel(n)`: `IsFa ? "حساب " + n : "Account " + n`.

### Startup wiring (breaker.cs `Program2.Main`, both branches)
Mirrors existing theme read exactly (`AtlanCore.GetStr(s, "theme", "auto")`):
```csharp
UiText.IsFa = AtlanCore.GetStr(s, "lang", "fa") != "en";   // plain-start branch (s)
UiText.IsFa = AtlanCore.GetStr(s2, "lang", "fa") != "en";  // elevated/mini/dash branch (s2)
```
Both branches read settings before `Theme.Load(themeKey)` and before `Application.Run(new CompactForm(...))`, so IsFa is set before any form is constructed. Default "fa" → IsFa true; only exact "en" selects English.

## Verification
- **Build:** `powershell -File apps/win/build.ps1 -Out $TEMP/AtlanBreaker-polish4a.exe` → exit 0, 387,584 bytes (temp-out because owner exe `apps/win/AtlanBreaker.exe` pid 21032 was running/locked; never killed).
- **Smoke:** temp exe copied to `$TEMP/ab-smoke/` with `atlan-breaker.json` `{"lang":"fa"}` → launched, main window "Atlan Breaker" alive after 6s (fresh process, FA default path). Smoke process killed by PID only; owner process 21032 confirmed still alive after.
- **Script checks:** 43/43 properties round-trip vs HEAD; StatusFull/StatusShort tables exact (FA+EN); guards present; no `public const string` left in UiText; `git diff` breaker.cs = +2 lines only.
- Screenshot: skipped (Part B visual pass, per task).

## Commit
`feat(win): polish4A language split — UiText Fa/En properties, lang setting` (hash in git log; this report committed with it — report references commit by message to avoid self-hash).

## Concerns / notes for Part B
1. **C# 5 csc:** expression-bodied members unavailable; Part B must use block-bodied properties/methods or bump compiler. `LangSwitch` control code likewise must stay C# 5-compatible (no `?.`, no string interpolation, no expression-bodied members).
2. **Static ctor-time labels:** properties are dynamic, but labels assigned once in form ctors (e.g. mode cells, Settings labels, Dashboard static Labs) will not refresh on live switch — Part B refresh list must cover them (already in spec plan).
3. **`lblAccD` EN path:** `AccountLabelText(...).Replace("  ·  ", "  ·\n")` in Dashboard — in EN mode label passes through unchanged, replace is harmless no-op unless service string contains "  ·  " (it does for "Account N of M  ·  token") → still splits token to second line. Intended, unchanged behavior.
4. `gui.cs` exists in apps/win but is not compiled by build.ps1 (only breaker.cs + theme.cs) — untouched.
