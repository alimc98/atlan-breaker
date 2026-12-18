# Windows UI Polish 3 — Dashboard accounts, dark edges, settings

**Date:** 2026-12-12
**Status:** Owner feedback round 3 — approved items below
**Scope:** `apps/win/breaker.cs` + `apps/win/theme.cs` presentation + settings plumbing. No behavior change except: (a) no auto IP announce on launch (owner-approved), (b) user-selectable theme.

## Owner complaints (round 3)

1. Dashboard account rows: sizes wrong, rounded frame broken, trash icon too big.
2. Dashboard paste-link field too small; Add button size wrong.
3. Quick Actions card buttons have black edges ("دورش سیاهی داره") — also in other modes.
4. No dark/light mode switch and no settings page.
5. App auto-connects/announces on open — must not.

## Root causes (verified in code)

- `AccountRow` drawn at 176px width in the 208px sidebar: body inset 3px,
  avatar 30px, text width starved; trash glyph hand-drawn with 1.9px pens
  spanning ~20×20px inside a 44px hit zone — optically huge. Focus rect
  (+2) overflows the row bounds at narrow width.
- `txtLinkD` is 84×36; `bAddD` 92×36 — both cramped vs their bilingual
  labels (measured by shrink-fit → tiny text).
- FluentButton hover shadow (Part A) draws OUTSIDE the button body on
  all sides → reads as black fringe around buttons inside cards in both
  themes. Card shadow inset (10px pads) also pushes inner content.
- `CompactForm` Load handler calls `QueueRefresh(true)` → announceIP on
  every launch.
- Theme resolved once from registry at startup; no UI override; no
  settings surface (settings JSON exists: `atlan-breaker.json`).

## Fixes

### 1. AccountRow redesign (shared, both forms)

- Height 52 (from 48). Body inset 4px, radius `RadRow` 10 (keep), stroke 1.
- Avatar 32px circle at x+12, glyph 12pt.
- Trash: Fluent glyph (Delete E74D / TrashCan) at 14pt IconSm in a 28px
  hit zone at right edge, vertically centered; hover tint ErrWeak pill
  radius 8. Hand-drawn pen trash deleted.
- Selected check: 20px circle accent (from 24), glyph 10pt.
- Text: label 11pt at y+8 (h 20), sub 9pt at y+29 (h 16) — Persian line
  heights respected. Narrow mode (<220px): check hidden (already),
  trash zone 32px.
- Focus ring: inset inside body (x+1) instead of overflowing.

### 2. Dashboard sidebar sizing

- Sidebar stays 208px. `lblAccD` width 176 (x16) keep, height 44 wrap 2 lines.
- `accListD` rows: width 184 → keep 184 (x12), row height 52 + 6 gap = 58 pitch.
- Link row rework: `txtLinkD` full width 176×40 at (16,418); `bAddD`
  full width 176×40 below it at (16,466) with Add glyph; help label
  moves under (16,512); Test button stays (16,540,176,40); `lblTestD`
  below. Sidebar bottom status caption shifts/clips — verify no overlap
  with `lblSideStatus` at y742; if tight, test-result label height shrinks to 48.

### 3. Button dark fringe

- FluentButton hover: remove outside shadow rect; replace with inner
  state-layer tint (hover: lighten/darken fill 6%) + 1px stroke boost.
  Press tint exists (Part B lerp) — keep.
- FluentCard shadow: keep, but inner-content shadow bleed: buttons at
  card edges get their own subtle bottom shadow only (2px alpha 12,
  inside card) — implement via button paint when parent is FluentCard?
  Simpler: no button shadow at all (flat Fluent buttons); depth lives
  on cards only. Owner complaint targets fringe — flat is correct Fluent.

### 4. No auto-announce on launch

- `CompactForm.Load`: `QueueRefresh(false)` (status read only).
- IP announce happens on: Connect (TogglePower flow already refreshes),
  Register button, account add/switch (existing QueueRefresh(true) there
  stays — intentional user actions).
- Settings toggle `announce_on_start` default **false**, in settings UI
  (below) — when true, Load uses QueueRefresh(true). Default off per owner.

### 5. Theme setting + Settings page

- `Theme` gains `Mode` enum: Auto (registry), Light, Dark. `Theme.Load()`
  reads `settings["theme"]` ("auto"|"light"|"dark", default auto) from
  AtlanCore settings BEFORE first token read; `ApplyMode(mode)` switches
  palette live. Live switch: since all paints read Theme tokens
  dynamically, switching = set mode + invalidate all open forms +
  recolor static BackColors (forms/cards cached colors problem!):
  mitigation — walk control tree setting BackColor from a role tag?
  Simpler robust path: apply mode, then close-and-reopen? Ugly.
  Pragmatic: store-wide Invalidate(true) + explicit BackColor refresh
  pass for known container types (Panel/Form/FluentCard children labels
  use Transparent mostly; labels with explicit BackColor=Theme.Card/SideBg
  need refresh — tag them via control Tag string "tb:Card" set at
  creation... too invasive).
  ALTERNATIVE (chosen): mode change takes effect on next launch +
  immediate repaint attempt via Invalidate(true) on all forms (static
  BackColors refresh where handlers re-read Theme; remaining stale
  surfaces noted). Hmm — half-broken is worse than restart-required.
  DECISION: settings page shows theme choice; changing it applies
  immediately to token-driven paints AND forces a full control-tree
  BackColor refresh using existing UiFix-style walk: controls whose
  BackColor was set from Theme at construction get re-set by re-running
  a registered refresh list. Implementation: Theme keeps a static
  `List<Action>` refreshers; forms register delegates that re-apply
  their BackColors/fonts. Compact/Dashboard/Mini each register one
  refresher that walks their tree: if control.BackColor equals ANY old
  palette color → map to new palette counterpart (color-mapping table
  old→new built at switch). Color-map approach is contained: enumerate
  distinct Theme colors before/after; walk trees replacing exact matches.
  Labels with Transparent unaffected. ForeColor same treatment.
- Settings UI: new `SettingsForm` (watch/agent style): FluentCard
  sections — Appearance (segmented Auto/Light/Dark), Startup
  (announce_on_start toggle, remember last mode toggle exists already —
  expose `start_last_mode` bool default true feeding Program2), About
  (version). Entry points: sidebar nav item «تنظیمات · Settings» in
  Dashboard + Compact header gear glyph button (E713) + tray menu item.
  Toggle = Fluent switch paint (pill + knob) — small custom control in
  theme.cs (FluentSwitch).

### 6. Verification

- Screenshots: dashboard sidebar accounts/link/add, quick actions
  (no fringe), compact accounts; settings page + theme switch dark↔light
  live check by owner; launch = no announce (RegMsg shows
  "not announced" state — verify text path: RefreshAll(false) leaves
  RegMsg stale/empty → UI shows empty — acceptable, register button
  remains).
- Grep audits: QueueRefresh(true) call sites list (only user actions),
  TrashCan glyph site, Theme.Mode sites.
- Build clean; logic audit (TogglePower etc. untouched except Load flag).

## Non-goals

- No window-size changes except sidebar internal layout shifts.
- No new accounts features.
