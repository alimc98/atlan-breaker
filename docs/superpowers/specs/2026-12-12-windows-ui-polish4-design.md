# Windows UI Polish 4 — Language split + RTL, fringe, accounts placement, dark contrast

**Date:** 2026-12-13
**Status:** Owner feedback round 4 — approved decisions inline
**Scope:** `apps/win/theme.cs` + `apps/win/breaker.cs` presentation + settings. Logic untouched except language/theme plumbing.

## Owner complaints (round 4)

1. Mixed "فارسی · English" strings look bad — split into separate languages with a language switcher at top.
2. English → menu/sidebar LEFT; Persian → sidebar RIGHT (full mirror).
3. Light mode: dark/black edge still visible around rounded frames.
4. Accounts are too big; their box is too small; move them elsewhere.
5. Dark mode: some text colors bad; still too much white (light).
6. Connect OpenPencil MCP for design work — DONE by controller (added
   connector `openpencil` → https://cloud.openpencil.dev/mcp, authorize
   browser opened; owner completes login).

## Decisions (owner-confirmed)

- Default language: **Persian** first run; choice persisted in settings
  key `lang` ("fa"|"en", default "fa").
- Switcher: header chip «EN | فارسی» at top of Compact header and
  Dashboard topbar (both directions always visible).
- **Full mirror RTL**: forms `RightToLeft = Yes` in FA mode (WinForms
  mirrors docking/anchors/tab order). Hand-painted controls must honor
  direction: FluentButton text/icon order flips, StatusChip dot side,
  AccountRow avatar/trash sides, sidebar paints at right. Implementation
  approach: central `UiText.IsFa` + `Theme.Dir` helpers; each custom
  paint checks direction for its x-layout. Absolute-positioned children
  in Dashboard/Compact: RightToLeft mirroring in WinForms only mirrors
  via `RightToLeftLayout` — set `RightToLeftLayout=true` on forms in FA
  mode (mirrors absolute coords automatically). Custom Paint handlers
  drawing at fixed coords (chip dot, mark glyph) need manual flip via
  `Theme.MirrorX(x, width, containerWidth)` when FA.
- Light Bg: slightly grayer per owner "خیلی کم خاکستری": `#E9ECF1`
  (from #EEF1F6). Dark Bg: warmer/deeper `#17191D` (from #1E1F22-ish
  current) so it stops reading white-adjacent/washed; audit dark
  Text2 contrast ≥ 4.5:1 on Bg/Card (current Text2 #A3A3A3 on #17191D
  ≈ 7:1 ✓; check chip/labels using Text2 on CardAlt — raise Text2
  dark to #B5B5B5 if any pair < 4.5).

## Root causes

- **Bilingual strings**: every UiText const is "FA · EN" (43 sites) —
  truncation everywhere, mixed direction rendering per label.
- **Light dark edge on rounded cards**: `DrawCardShadow` draws expanded
  rects with radius+ex but the TOP shadow layers peek above the card as
  a gray halo the owner reads as "سیاهی دور کادر". Plus 1px stroke
  `rgba(15,23,42,.08)` on white reads as dirty edge at small sizes.
  Fix: shadow only below/sides (offset y positive, no top expansion:
  ex asymmetric — expand bottom +6/+10/+14, sides +2/+3/+4, top 0),
  stroke alpha 0.05 light.
- **Accounts too big / box too small**: 52px rows in a 110px drawer +
  account card dominates Compact; in Dashboard sidebar cramped 184px.
  Owner: move them. Plan: Compact — account card shrinks (rows 44px,
  drawer height 98, card compacted ~ −40px); Dashboard — accounts move
  OUT of sidebar into a dedicated **Accounts card** in the middle row
  (replace/augment Session card area? No — add as its own FluentCard in
  bottom row right column replacing SessionTraffic card? Session traffic
  is small dup of Session card...). DECISION in plan: Dashboard gets
  Accounts card in bottom-right (replacing SessionTraffic card, whose
  data already lives in Session card), sidebar keeps only nav + status.
- **Dark text colors**: several paints use hard-coded dark-era colors
  or Text2 on CardAlt pairs below contrast; audit list in plan.

## Language architecture

- `UiText.IsFa` (static bool, set at startup from settings + switcher).
- Each const splits: `X` becomes property returning Fa or En variant:
  keep 43 names as `public static string Connect => IsFa ? "اتصال DNS" : "Connect";`
  (property, not const — call sites unchanged). MapServiceMessage +
  AccountLabelText + StatusFull/Short branch on IsFa (EN branch may
  return original service string nearly as-is).
- Switcher: `LangSwitch` chip control (theme.cs): two halves «فارسی»|EN,
  selected half AccentWeak+Accent text; click half → set lang, save
  settings, rebuild UI: simplest robust refresh = recreate forms:
  CompactForm owns children; implement `host.ApplyLanguage()`:
  set RightToLeft/RightToLeftLayout on all forms, re-run label text
  assignments (UpdateUi/UpdateFromState already assign from UiText —
  call them), and for ctor-static labels store refs and reassign via
  a registered refresh list (pattern like theme refreshers from polish3:
  forms register Action refreshers that set Text from UiText).
  Implementation detail in plan.
- Fonts: FA → FontAuto picks Vazirmatn (Persian detected); EN → Segoe.
  FontAuto already routes by content — after split, each string is
  single-language so routing is exact.

## Verification

- Screenshots FA + EN × Compact/Dashboard: sidebar side flips, no
  mixed strings, no truncation regressions, accounts card in Dashboard,
  light frames without dark halo, dark contrast spot-checks.
- Launch default = FA mirrored; switch to EN → left sidebar; restart
  persists choice.
- Build clean; grep: zero "·" bilingual separators left in UiText
  values (except intentional IP separators "  ·  " in service-derived
  strings).

## Non-goals

- No service-string changes (StateService English stays; EN mode shows
  them natively, FA mode maps via MapServiceMessage as today).
- No new features beyond settings lang key + switcher.
