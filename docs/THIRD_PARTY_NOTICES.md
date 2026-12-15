# Third-party notices & design references

Atlan Breaker (Windows, WinForms, single-exe `csc` build) is original code.
The resources below were evaluated for the glassmorphism/brand pass; none of
their code or assets are linked into the binary (the app stays a single
self-contained exe with code-drawn vector icons and painted surfaces).

## Icon style reference — Iconoir (MIT)

- Project: https://github.com/iconoir-icons/iconoir
- License: MIT (verified in repo `LICENSE`, © 2021 Luca Burgio).
- Use: style reference for the stroke geometry of the code-drawn `Icons`
  set in `apps/win/theme.cs` (1.6–1.8px strokes, rounded caps/joins).
  Icon paths are redrawn in code; no SVG assets are shipped.

Full MIT text:

> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to
> deal in the Software without restriction, including without limitation the
> rights to use, copy, modify, merge, publish, distribute, sublicense, and/or
> sell copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in
> all copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
> FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
> IN THE SOFTWARE.

## Design references (no code/assets copied)

- fluent_ui — https://github.com/bdlukaa/fluent_ui (BSD-3-Clause, verified).
  Flutter/Dart only; compatibility evaluated, design language only adopted.
- flutter_animate — https://github.com/gskinner/flutter_animate (BSD-3-Clause,
  verified). Flutter/Dart only; implicit-animation techniques (fade/pulse)
  are natively implemented in the existing `Theme.FadeIn`/`PowerToggle` paint.
- Glassmorphism moodboards (ui.glass, Dribbble, Behance): inspiration only.

## Evaluated and not adopted

- Rive (runtime MIT; free-plan exports carry a splash screen) and Lottie:
  require native runtime DLLs / a JSON player, which breaks the single-exe
  `csc` build model. Vector animation needs are covered by code-drawn
  `Icons.Draw` + timer-driven pulse/spinner paint.
- Lordicon / LottieFiles assets: no permissive license verified for
  redistribution in a shipped desktop binary; not used.
- `shimmer` / `animations` Flutter packages: Flutter-only; loading feedback
  is covered natively by `Spinner` and the `PowerToggle` busy ring.
