# Windows UI Polish 2 — Proportion, Depth, Motion

**Date:** 2026-12-12
**Status:** Owner feedback round 2 — approved direction, implementation next
**Scope:** `apps/win/theme.cs` + `apps/win/breaker.cs` presentation only. No logic changes.

## Owner complaints (verbatim essence)

1. Icon sizes don't fit (too small/large/misaligned).
2. Frames/boxes have defects; text renders badly inside them.
3. Very white and flat; fields/frames have NO rounding.
4. No background shadow/depth.
5. No animation; not attractive. Everything must be proportional.

## Root causes found in code

- `FluentButton` paints radius = `Theme.RadBtn` (4) but body rect is inset
  (2,2,W-4,H-4) and old DarkBtn-era code paths remain in places; several
  containers (plain `Panel` chips, mode cells, track panels) paint square
  corners or hard lines.
- Icon glyphs drawn at fixed 15pt regardless of button height/font —
  mismatched optical size vs text.
- Text clipping: fixed-size labels (`LabW` boxes) with AutoSize=false +
  bilingual long strings; `MeasureString` shrink in FluentButton uses
  Segoe metrics for Vazirmatn text → wrong fit.
- Light theme: Bg `#F3F3F3` + Card white + near-invisible shadow
  (alpha 6/9/12) → flat white-on-white.
- Motion: only hover color snaps + PulseDot/power animations from before;
  no press scale, no entrance, no animated transitions.

## Target system (ui-ux-pro-max principles adapted to WinForms)

### Elevation scale (light mode first-class)

- Page Bg light: warm off-white `#F5F6F8` (not pure gray-white).
- Card: white, radius **12**, shadow: 3 layered rounded rects
  (alpha 10/14/20 black, offsets y+2/+5/+9, blur-ish expansion) +
  1px `rgba(15,23,42,0.08)` stroke. Dark mode: keep subtle stroke lift.
- Nested/inner surfaces (inputs, tracks): `CardAlt` fill radius 8,
  inset look (no stroke, darker than card).
- Chips/pills: full radius, tinted semantic fills.

### Radius scale (every painted shape)

- Card 12 · input/button 8 · chip/pill 999 · segmented group 8 (inner
  cells 6) · nav item 8 · mini window 16 · progress track pill.
- Zero square painted corners anywhere (audit: every FillPath/DrawPath
  container gets Theme.RoundRect with scale radius).

### Icon sizing tokens

- `IconSm=14pt` (inline with caption), `IconMd=16pt` (buttons),
  `IconLg=20pt` (metric cards), glyph rendered in a fixed box
  (24px md) vertically centered vs text line; optical offset tuned by
  screenshot (glyph fonts sit high — nudge +1px at md).
- One rule: icon box = max(text height, icon pt) centered; never
  free-floating offsets like old `-15`.

### Text fit (frame ↔ font proportion)

- Labels: measured fit — create with `AutoSize=true` wherever free;
  fixed boxes get `AutoEllipsis` + tooltip-less full text is gone:
  widen known tight boxes (lblAccD, stat columns, mode cells) within
  existing form bounds BEFORE shrinking fonts.
- FluentButton shrink-fit uses `FontAuto(Text)` metrics (same font that
  paints) — measure with the painting font, not Segoe default.
- Line height: Persian text needs taller line boxes (Vazirmatn ascents)
  — label heights min = font height × 1.35.

### Motion (WinForms-feasible, 150-300ms)

- Press feedback: button body shifts +1px and darkens (state layer)
  on MouseDown, restored on MouseUp (already partial; unify in
  FluentButton paint from hover/down state with 120ms timer blend —
  simple lerp steps at 16ms ticks).
- Hover elevation: cards/buttons gain shadow alpha step on hover
  (animated 3 steps ~48ms — cheap paint lerp).
- Entrance: forms fade/slide-in children staggered? WinForms: animate
  form opacity 0→100 over 200ms on show (TransparencyKey-safe: use
  Opacity property) + power button scale pulse on state change.
- Mode switch: segmented selection animates (thumb slide via timer
  lerp position 150ms) instead of snap.
- Respect reduced motion: if `SystemParameters.MenuAnimation` off or
  `SPI_GETANIMATION` disabled → instant states (try/catch, default on).

### Color presence (kill the white flatness)

- Light Bg slightly tinted blue-gray `#EEF1F6`; Card white pops via
  shadow; accent `#2563EB` used for: primary buttons (keep), selected
  nav/segmented, icon tints on metric cards, chart series, status.
- Metric card icons in tinted rounded squares (accent/wash bg) —
  colored tiles instead of bare glyphs.
- Sidebar: gradient-less but two-tone (Bg #E9EDF3 vs content Bg) so
  regions read apart without lines.

## Verification

- Screenshots: compact/dashboard/mini light (host) — owner judges
  proportion/rounding/depth/motion feel. Dark spot-check by owner.
- Grep audits: zero square-corner paints (list every FillRectangle on
  containers — only inner fills allowed), every glyph site uses size
  tokens, every fixed label has AutoEllipsis or measured fit.
- Build clean; all logic paths untouched (diff audit).

## Non-goals

- No layout restructuring beyond fit fixes; no new screens/features.
- No theme.cs public API breaks (additions only where needed).
