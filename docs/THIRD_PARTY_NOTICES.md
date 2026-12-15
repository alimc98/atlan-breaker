# Third-party notices & design references

Atlan Breaker (Windows) is original code. The shipping build is the WPF
app in `src/AtlanBreaker.App` (.NET 10, single-file self-contained publish
via `apps/wpf/build.ps1`); the earlier WinForms build was removed at the
S5 cutover. Linked third-party libraries are listed first; the design
references evaluated for the glassmorphism/brand pass follow (none of
their code or assets are linked into the binary).

## Linked libraries (WPF build, all MIT)

- WPF-UI 4.3.0 — https://github.com/lepoco/wpfui
  Fluent controls, Mica/Acrylic backdrop, `SymbolRegular` icons.
  Copyright (c) 2021-2025 Leszek Pomianowski and WPF UI Contributors.
- CommunityToolkit.Mvvm 8.4.2 — https://github.com/CommunityToolkit/dotnet
  MVVM source generators (`[ObservableProperty]`, `[RelayCommand]`).
  Copyright .NET Foundation and Contributors.
- Hardcodet.NotifyIcon.Wpf 2.0.1 — https://github.com/hardcodet/nwyt
  System tray icon + context menu.
  Copyright (c) Philipp Sumi.

All three are MIT-licensed; the full MIT permission text is reproduced in
the Iconoir section below (identical template, respective copyright lines
above). Package license files ship inside each NuGet package.

## Icon style reference — Iconoir (MIT)

- Project: https://github.com/iconoir-icons/iconoir
- License: MIT (verified in repo `LICENSE`, © 2021 Luca Burgio).
- Use: style reference for the stroke geometry of the code-drawn `Icons`
  set in the former WinForms `apps/win/theme.cs` (1.6–1.8px strokes,
  rounded caps/joins). Icon paths were redrawn in code; no SVG assets are
  shipped. The WPF build uses WPF-UI `SymbolRegular` (Fluent) icons.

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
