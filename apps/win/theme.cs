using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Windows.Forms;

// Fluent Theme tokens for Atlan Breaker (Windows).
// Presentation only: palette + fonts. No service logic lives here.
// Mode is resolved once at startup from HKCU AppsUseLightTheme
// (1 = light, 0 = dark); any failure falls back to dark. A static
// constructor applies the dark palette so tokens are valid before
// Load() runs; Load() re-applies the palette by registry value.

enum ThemeMode { Auto, Light, Dark, Oled }

// Vazirmatn weights. Bold maps to the base family with a real Bold face;
// the others are separate family names in the embedded collection.
enum FontWeight { Thin, ExtraLight, Light, Regular, Medium, SemiBold, Bold, ExtraBold, Black }

static class Theme
{
    public static bool IsDark = true;
    // Selected mode (Auto = follow the OS setting). Set by Load/ApplyMode.
    public static ThemeMode Mode { get; private set; }

    // Dark palette applied eagerly so tokens are valid before Load()
    // runs (and if Load() is never called). Load() re-applies by registry.
    static Theme()
    {
        Apply(true);
    }

    // ---- active palette (swapped atomically by Load) ----
    public static Color Bg, Card, CardAlt, CardAlt2, Stroke, StrokeStrong, SideBg;
    public static Color Text, Text2, Accent, AccentHover, OnAccent, AccentText;
    public static Color Ok, OkWeak, Warn, WarnWeak, Err, ErrWeak, Info, Bar;
    // Extra series/UI tokens shared by painters + controls (Task 2+).
    public static Color Violet, AccentWeak, CardGradTop, CardGradBottom;

    // ---- shape / spacing (Fluent) ----
    public const int RadCard = 14;
    public const int RadBtn = 10;
    public const int RadInput = 10;
    public const int RadTile = 8;     // icon tiles
    public const int RadChip = 999; // pill
    public const int RadNav = 8;
    public const int RadMini = 16;
    public const int RadSegCell = 6;  // segmented inner cell
    public const int RadRow = 10;     // account row
    // Shadow extent reserved inside FluentCard bounds (fill inset).
    // Bottom must exceed the largest bottom expansion (14) or the
    // shadow clips at the card edge as a hard line.
    public const int ShadowPadX = 10;
    public const int ShadowPadTop = 2;
    public const int ShadowPadBottom = 16;
    // Card stroke in light ("rgba(15,23,42,0.05)") — derived from Stroke token.
    internal static readonly Color CardEdgeLight = Color.FromArgb(12, 15, 23, 42);
    public const int SpacingSm = 8;
    public const int CardPadding = 16;
    // Icon sizes (px). FluentButton uses a 16px icon; metric tiles are
    // 32px boxes with an 18px icon centered inside.
    public const float IconSm = 14f;
    public const float IconMd = 16f;
    public const float IconLg = 20f;
    public const int IconBoxMd = 24;  // fixed glyph box in buttons/nav (px)
    public const int IconTile = 32;   // metric card tinted tile (px)

    static FontFamily _fontFa;
    static bool _fontFaTried;
    // Retained for process lifetime: Families[0] stays valid only while
    // its owning PrivateFontCollection is alive (never disposed).
    static PrivateFontCollection _fontPfc;
    // Vazirmatn weight -> family, resolved once from the embedded
    // collection. Null until FaFamilies() has run (or if the font failed
    // to load entirely, in which case callers use GenericSansSerif).
    static readonly Dictionary<FontWeight, FontFamily> _fontWeights = new Dictionary<FontWeight, FontFamily>();
    static readonly object _fontLock = new object();
    // Cached fonts (process lifetime, never disposed): Font/FontFa/
    // FontAuto/Type return shared instances keyed by family|size|style.
    // Callers must NOT dispose returned fonts.
    static readonly Dictionary<string, Font> _fontCache = new Dictionary<string, Font>();
    // Embedded logo bitmaps (process lifetime, never disposed). Both theme
    // variants cached lazily so a theme switch needs no reload.
    static Bitmap _logoDark, _logoLight, _logoMonoDark, _logoMonoLight;
    static bool _logoTried, _logoMonoTried;
    static Bitmap LoadLogoRes(string resName)
    {
        try
        {
            using (Stream s = typeof(Theme).Assembly.GetManifestResourceStream(resName))
            {
                if (s == null) return null;
                return new Bitmap(s);
            }
        }
        catch { return null; }
    }
    public static Bitmap LogoBitmap
    {
        get
        {
            if (!_logoTried)
            {
                _logoDark = LoadLogoRes("LogoOnDark.png");
                _logoLight = LoadLogoRes("LogoOnLight.png");
                _logoTried = true;
            }
            return IsDark ? _logoDark : _logoLight;
        }
    }
    public static Bitmap LogoMonoBitmap
    {
        get
        {
            if (!_logoMonoTried)
            {
                _logoMonoDark = LoadLogoRes("LogoMonoOnDark.png");
                _logoMonoLight = LoadLogoRes("LogoMonoOnLight.png");
                _logoMonoTried = true;
            }
            return IsDark ? _logoMonoDark : _logoMonoLight;
        }
    }

    public static void Load()
    {
        Load("auto");
    }

    // modeKey: settings value - "auto" | "light" | "dark" | "oled" (default auto).
    // Auto follows the OS AppsUseLightTheme registry value.
    public static void Load(string modeKey)
    {
        ApplyMode(ParseModeKey(modeKey));
    }

    public static ThemeMode ParseModeKey(string modeKey)
    {
        if (string.Equals(modeKey, "light", StringComparison.OrdinalIgnoreCase)) return ThemeMode.Light;
        if (string.Equals(modeKey, "dark", StringComparison.OrdinalIgnoreCase)) return ThemeMode.Dark;
        if (string.Equals(modeKey, "oled", StringComparison.OrdinalIgnoreCase)) return ThemeMode.Oled;
        return ThemeMode.Auto;
    }

    public static string ModeKey(ThemeMode mode)
    {
        if (mode == ThemeMode.Light) return "light";
        if (mode == ThemeMode.Dark) return "dark";
        if (mode == ThemeMode.Oled) return "oled";
        return "auto";
    }

    static bool RegistryDark()
    {
        bool dark = true;
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (k != null)
                {
                    object v = k.GetValue("AppsUseLightTheme");
                    if (v != null) dark = Convert.ToInt32(v) != 1;
                }
            }
        }
        catch { dark = true; }
        return dark;
    }

    // Switches palette live. Callers refresh static Back/ForeColors via a
    // control-tree walk (Theme cannot know the forms).
    public static void ApplyMode(ThemeMode mode)
    {
        Mode = mode;
        bool dark = mode == ThemeMode.Dark || mode == ThemeMode.Oled
            || (mode == ThemeMode.Auto && RegistryDark());
        IsDark = dark;
        Apply(dark);
        if (mode == ThemeMode.Oled) ApplyOled();
    }

    // Semantic old->new color map by field name, for control-tree walks:
    // after ApplyMode, controls whose BackColor/ForeColor was captured
    // from a palette token can be re-set to the mapped new value.
    // Palettes share values across tokens (dark SideBg == CardAlt,
    // dark Bar == CardAlt2), so first-wins needs an explicit priority:
    // SideBg/Bar are registered first, so a control painted with the
    // shared old value maps to the priority token's new value. Remaining
    // collisions map first-wins; identical colors are interchangeable.
    static readonly string[] ColorMapPriority = new string[] { "SideBg", "Bar" };

    public static Dictionary<Color, Color> SnapshotColorMap(Dictionary<string, Color> before)
    {
        Dictionary<Color, Color> map = new Dictionary<Color, Color>();
        if (before == null) return map;
        FieldInfo[] fields = ColorFieldInfos();
        foreach (string name in ColorMapPriority)
            foreach (FieldInfo f in fields)
                if (f.Name == name) AddColorMapEntry(map, before, f);
        foreach (FieldInfo f in fields)
            AddColorMapEntry(map, before, f);
        return map;
    }

    static void AddColorMapEntry(Dictionary<Color, Color> map, Dictionary<string, Color> before, FieldInfo f)
    {
        Color oldCol;
        if (!before.TryGetValue(f.Name, out oldCol)) return;
        if (!map.ContainsKey(oldCol)) map[oldCol] = (Color)f.GetValue(null);
    }

    public static Dictionary<string, Color> SnapshotColors()
    {
        Dictionary<string, Color> snap = new Dictionary<string, Color>();
        foreach (FieldInfo f in ColorFieldInfos())
            snap[f.Name] = (Color)f.GetValue(null);
        return snap;
    }

    static FieldInfo[] ColorFieldInfos()
    {
        List<FieldInfo> list = new List<FieldInfo>();
        foreach (FieldInfo f in typeof(Theme).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (f.FieldType == typeof(Color)) list.Add(f);
        return list.ToArray();
    }

    static void Apply(bool dark)
    {
        if (dark)
        {
            Bg = C("#17191D");
            Card = C("#2B2B2B");      // Fluent Layer
            CardAlt = C("#323232");
            CardAlt2 = C("#3B3B3B");
            SideBg = CardAlt;
            Stroke = Color.FromArgb(23, 255, 255, 255);
            StrokeStrong = Color.FromArgb(46, 255, 255, 255);
            Text = C("#FFFFFF");
            Text2 = C("#B5B5B5");
            Accent = C("#0E7490");
            AccentHover = C("#155E75");
            OnAccent = C("#FFFFFF");
            AccentText = C("#22D3EE"); // Accent as text on Card/AccentWeak (dark pale cyan)
            Ok = C("#6CCB5F");
            OkWeak = Color.FromArgb(41, 108, 203, 95); // rgba(108,203,95,.16)
            Warn = C("#F7B500");
            WarnWeak = Color.FromArgb(38, 247, 181, 0); // rgba(247,181,0,.15)
            Err = C("#FF99A4");
            ErrWeak = C("#44272A");
            Info = C("#38BDF8");
            Bar = C("#3B3B3B");
            Violet = C("#B394FF"); // lightened for >=4.5:1 text on dark Card (was #9A6BF5 ~3.9:1)
            AccentWeak = Color.FromArgb(56, 14, 116, 144); // rgba(14,116,144,.22)
            // Dark: CardAlt lighter than Card -> top lighter, bottom one step deeper.
            CardGradTop = CardAlt; CardGradBottom = Card;
        }
        else
        {
            Bg = C("#E9ECF1");
            Card = C("#FFFFFF");
            CardAlt = C("#F5F7FB");
            CardAlt2 = C("#EFEFEF");
            SideBg = C("#E6EBF2");
            Stroke = Color.FromArgb(20, 0, 0, 0);
            StrokeStrong = Color.FromArgb(38, 0, 0, 0);
            Text = C("#1B1B1B");
            Text2 = C("#5D5D5D");
            Accent = C("#0E7490");
            AccentHover = C("#155E75");
            OnAccent = C("#FFFFFF");
            AccentText = C("#0E7490"); // Accent as text on AccentWeak fill
            Ok = C("#107C10");
            OkWeak = C("#E6F4EA");
            Warn = C("#9D5D00");
            WarnWeak = C("#FFF4CE");
            Err = C("#C50F1F");
            ErrWeak = C("#FDE7E9");
            Info = C("#0284C7");
            Bar = C("#E6E6E6");
            Violet = C("#7C4DDB"); // darkened for >=4.5:1 text value on light Card (was #9A6BF5 ~3.6:1)
            AccentWeak = C("#D9F0F7");
            // Light: Card white lighter than CardAlt -> top lighter, bottom one step deeper.
            CardGradTop = Card; CardGradBottom = CardAlt;
        }
    }

    // OLED palette: true-black surfaces for OLED panels (dark text/stroke
    // tokens stay at dark-mode values for contrast on black).
    static void ApplyOled()
    {
        Bg = C("#000000");
        Card = C("#0B0B0D");
        CardAlt = C("#121214");
        CardAlt2 = C("#1B1B1E");
        SideBg = C("#000000");
        Stroke = Color.FromArgb(35, 255, 255, 255);
        StrokeStrong = Color.FromArgb(61, 255, 255, 255);
        Text2 = C("#A8A8AD");
        Bar = C("#1B1B1E");
        CardGradTop = CardAlt;
        CardGradBottom = Card;
    }

    public static Color WithAlpha(Color c, int a)
    {
        return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B);
    }

    // Frosted-glass backdrop: Bg fill + two soft brand glows (teal top-right,
    // cyan bottom-left) with radial falloff. Painted via OnPaintBackground;
    // translucent cards/sidebar over it read as frosted glass.
    public static void PaintBackdrop(Graphics g, Rectangle rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        using (SolidBrush b = new SolidBrush(Bg)) g.FillRectangle(b, rect);
        int a = Mode == ThemeMode.Oled ? 18 : (IsDark ? 30 : 20);
        Glow(g, new RectangleF(rect.Right - rect.Width * 0.55f, -rect.Height * 0.30f, rect.Width * 0.85f, rect.Height * 0.75f), Color.FromArgb(a, 13, 148, 136));
        Glow(g, new RectangleF(-rect.Width * 0.30f, rect.Height * 0.55f, rect.Width * 0.70f, rect.Height * 0.65f), Color.FromArgb(Math.Max(0, a - 6), 34, 211, 238));
    }

    static void Glow(Graphics g, RectangleF r, Color c)
    {
        if (c.A <= 0) return;
        using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
        {
            p.AddEllipse(r);
            using (System.Drawing.Drawing2D.PathGradientBrush pb = new System.Drawing.Drawing2D.PathGradientBrush(p))
            {
                pb.CenterColor = c;
                pb.SurroundColors = new Color[] { Color.FromArgb(0, c.R, c.G, c.B) };
                g.FillPath(pb, p);
            }
        }
    }

    // Hex helper, e.g. C("#2B2B2B"). Invalid input -> transparent.
    public static Color C(string hex)
    {
        try { return ColorTranslator.FromHtml(hex); }
        catch { return Color.Transparent; }
    }

    // Rounded-rect path helper for controls/painters (radius in px).
    public static System.Drawing.Drawing2D.GraphicsPath RoundRect(int x, int y, int w, int h, int r)
    {
        if (r < 0) r = 0;
        if (r > w / 2) r = w / 2;
        if (r > h / 2) r = h / 2;
        System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
        if (r <= 0) { p.AddRectangle(new Rectangle(x, y, w, h)); return p; }
        int d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // Light-mode card elevation: 3 layered asymmetric rounded rects
    // drawn BEFORE the card fill. No top expansion (a top halo reads as
    // a dirty dark edge); shadow falls below (+y) and slightly to the
    // sides. Bottom expansion needs ShadowPadBottom margin in the
    // caller (FluentCard insets its painted body by the pads).
    // Dark mode: no-op.
    public static void DrawCardShadow(Graphics g, Rectangle r, int radius)
    {
        if (g == null || IsDark) return;
        int[] al = new int[] { 18, 12, 8 };
        int[] side = new int[] { 2, 3, 4 };
        int[] bottom = new int[] { 6, 10, 14 };
        int[] yoff = new int[] { 3, 7, 12 };
        for (int i = 2; i >= 0; i--)
        {
            Rectangle s = new Rectangle(r.X - side[i], r.Y + yoff[i], r.Width + side[i] * 2, r.Height + bottom[i] - yoff[i]);
            using (System.Drawing.Drawing2D.GraphicsPath sp = RoundRect(s.X, s.Y, s.Width, s.Height, radius + side[i]))
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(al[i], 0, 0, 0))) g.FillPath(sb, sp);
        }
    }

    // Violet tint derived by alpha from Violet token (upload tile).
    public static Color Tint(Color c, int alpha) { return Color.FromArgb(alpha, c.R, c.G, c.B); }

    // Reduced motion: true = user prefers less animation. Default animate.
    struct AnimInfo { public uint cbSize; public int iAnimate; }
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern bool SystemParametersInfo(uint action, uint param, ref AnimInfo v, uint winIni);
    static bool? _reducedMotion;
    public static bool ReducedMotion()
    {
        if (_reducedMotion.HasValue) return _reducedMotion.Value;
        bool reduced = false;
        try
        {
            AnimInfo ai = new AnimInfo();
            ai.cbSize = (uint)Marshal.SizeOf(typeof(AnimInfo));
            // SPI_GETANIMATION (0x0048); iAnimate=1 if animations on.
            if (SystemParametersInfo(0x48, ai.cbSize, ref ai, 0)) reduced = ai.iAnimate == 0;
        }
        catch { reduced = false; }
        _reducedMotion = reduced;
        return reduced;
    }

    // Starts opacity 0->1 over ~200ms (12 steps, 16ms) on `form`.
    // No-op when reduced motion. Timer disposed on finish/dispose.
    public static void FadeIn(Form form)
    {
        if (form == null || ReducedMotion()) return;
        int step = 0;
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
        t.Interval = 16;
        try { form.Opacity = 0; } catch { t.Dispose(); return; }
        t.Tick += delegate
        {
            step++;
            try { form.Opacity = Math.Min(1.0, step / 12.0); } catch { }
            if (step >= 12)
            {
                t.Stop(); t.Dispose();
                try { form.Opacity = 1.0; } catch { }
            }
        };
        form.Disposed += delegate { try { t.Stop(); t.Dispose(); } catch { } };
        t.Start();
    }

    // ---- fonts ----

    // Vazirmatn family for a weight. The embedded file exposes every
    // weight as its own family except Bold (base family + FontStyle.Bold).
    static FontFamily WeightFamily(FontWeight w)
    {
        FontFamily ff;
        if (_fontWeights.TryGetValue(w, out ff) && ff != null) return ff;
        if (_fontWeights.TryGetValue(FontWeight.Regular, out ff) && ff != null) return ff;
        return FontFamily.GenericSansSerif;
    }

    // Vazirmatn-only font at size/weight (cached; do not dispose).
    public static Font Type(float size, FontWeight weight)
    {
        FontStyle style = weight == FontWeight.Bold ? FontStyle.Bold : FontStyle.Regular;
        FontFamily fam = weight == FontWeight.Bold ? WeightFamily(FontWeight.Regular) : WeightFamily(weight);
        return CachedFont(fam, size, style);
    }

    // ---- type scale (sizes in pt) ----
    public const float DisplayPt = 22f, H1Pt = 17f, H2Pt = 13f, H3Pt = 11f,
        BodyPt = 10f, CaptionPt = 9f, MicroPt = 8f;

    public static Font Display(float size) { return Type(size, FontWeight.Bold); }
    public static Font Title(float size) { return Type(size, FontWeight.Bold); }
    public static Font Heading(float size) { return Type(size, FontWeight.SemiBold); }
    public static Font BodyStrong(float size) { return Type(size, FontWeight.SemiBold); }
    public static Font Body(float size) { return Type(size, FontWeight.Regular); }
    public static Font CaptionStrong(float size) { return Type(size, FontWeight.Medium); }
    public static Font Caption(float size) { return Type(size, FontWeight.Regular); }
    public static Font Value(float size) { return Type(size, FontWeight.Bold); }
    public const float MinTextPt = 8f;

    // Cached font lookup: one Font per family|size|style, process
    // lifetime, never disposed. Callers must NOT dispose the result.
    static Font CachedFont(FontFamily fam, float size, FontStyle style)
    {
        string key = (fam != null ? fam.Name : "?") + "|" + size.ToString("R", CultureInfo.InvariantCulture) + "|" + (int)style;
        lock (_fontLock)
        {
            Font f;
            if (_fontCache.TryGetValue(key, out f)) return f;
            f = new Font(fam, size, style, GraphicsUnit.Point);
            _fontCache[key] = f;
            return f;
        }
    }

    // Legacy shims (migration): every text surface is Vazirmatn now, for
    // Persian and Latin alike. (cached; do not dispose)
    public static Font Font(float size, FontStyle style)
    {
        return Type(size, style == FontStyle.Bold ? FontWeight.Bold : FontWeight.Regular);
    }

    // Legacy shim kept for existing call sites; identical to Font().
    public static Font FontFa(float size, FontStyle style)
    {
        return Font(size, style);
    }

    public static bool HasFa(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        foreach (char ch in s) { if (ch >= '؀' && ch <= 'ۿ') return true; }
        return false;
    }

    // Legacy shim: the text argument is ignored — the app is Vazirmatn-only.
    public static Font FontAuto(string text, float size, FontStyle style)
    {
        return Font(size, style);
    }

    static FontFamily FaFamily()
    {
        lock (_fontLock)
        {
            if (_fontFaTried) return _fontFa;
            _fontFaTried = true;
            // 1) Embedded resource (build.ps1: /resource:Vazirmatn.ttf,AtlanFont.ttf)
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("AtlanFont.ttf"))
                {
                    if (s != null)
                    {
                        byte[] bytes;
                        using (MemoryStream ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            bytes = ms.ToArray();
                        }
                        IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
                        Marshal.Copy(bytes, 0, ptr, bytes.Length);
                        try
                        {
                            PrivateFontCollection pfc = new PrivateFontCollection();
                            pfc.AddMemoryFont(ptr, bytes.Length);
                            if (pfc.Families.Length > 0)
                            {
                                _fontPfc = pfc; // retained: keeps family valid
                                _fontFa = pfc.Families[0];
                                RegisterWeightFamilies(pfc);
                                return _fontFa;
                            }
                            pfc.Dispose();
                        }
                        finally { Marshal.FreeHGlobal(ptr); }
                    }
                }
            }
            catch { }
            // 2) Vazirmatn.ttf next to the exe (dev runs without the resource).
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string path = Path.Combine(string.IsNullOrEmpty(dir) ? "." : dir, "Vazirmatn.ttf");
                if (File.Exists(path))
                {
                    PrivateFontCollection pfc = new PrivateFontCollection();
                    pfc.AddFontFile(path);
                    if (pfc.Families.Length > 0)
                    {
                        _fontPfc = pfc; // retained: keeps family valid
                        _fontFa = pfc.Families[0];
                        RegisterWeightFamilies(pfc);
                        return _fontFa;
                    }
                    pfc.Dispose();
                }
            }
            catch { }
            _fontFa = null;
            return null;
        }
    }

    // Maps each named weight family in the collection to its FontWeight.
    // Called under _fontLock. Families[0] ("Vazirmatn") is Regular; Bold
    // is the same family with FontStyle.Bold (handled in Type()).
    static void RegisterWeightFamilies(PrivateFontCollection pfc)
    {
        _fontWeights.Clear();
        foreach (FontFamily f in pfc.Families)
        {
            string n = f.Name;
            if (EqualsIgnoreCase(n, "Vazirmatn Thin")) _fontWeights[FontWeight.Thin] = f;
            else if (EqualsIgnoreCase(n, "Vazirmatn ExtraLight")) _fontWeights[FontWeight.ExtraLight] = f;
            else if (EqualsIgnoreCase(n, "Vazirmatn Light")) _fontWeights[FontWeight.Light] = f;
            else if (EqualsIgnoreCase(n, "Vazirmatn Medium")) _fontWeights[FontWeight.Medium] = f;
            else if (EqualsIgnoreCase(n, "Vazirmatn SemiBold")) _fontWeights[FontWeight.SemiBold] = f;
            else if (EqualsIgnoreCase(n, "Vazirmatn ExtraBold")) _fontWeights[FontWeight.ExtraBold] = f;
            else if (EqualsIgnoreCase(n, "Vazirmatn Black")) _fontWeights[FontWeight.Black] = f;
        }
        if (_fontFa != null) _fontWeights[FontWeight.Regular] = _fontFa;
        if (!_fontWeights.ContainsKey(FontWeight.Bold)) _fontWeights[FontWeight.Bold] = _fontFa;
    }

    static bool EqualsIgnoreCase(string a, string b)
    {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}

// ------------------------------------------------------------------
// DWM window rounding (Win11): best-effort, no-op on older Windows.
// ------------------------------------------------------------------
static class ThemeDwm
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void RoundWindowCorners(Form form)
    {
        if (form == null) return;
        try
        {
            if (!form.IsHandleCreated) return;
            int v = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(form.Handle, 33, ref v, 4);
        }
        catch { }
    }
}

// ------------------------------------------------------------------
// Shared Fluent controls. Presentation only; colors from Theme.
// Flat fills, no gradients (Fluent). Radius: button/input 8, card 12.
// ------------------------------------------------------------------

enum FluentButtonVariant { Accent, Standard, Subtle }

class FluentButton : Button
{
    FluentButtonVariant variant = FluentButtonVariant.Standard;
    string iconKind = "";
    public FluentButtonVariant Variant
    {
        get { return variant; }
        set { variant = value; Invalidate(); }
    }
    public string IconKind
    {
        get { return iconKind; }
        set { iconKind = value ?? ""; Invalidate(); }
    }
    bool hover, down, focused;
    int pressStep; // 0..3 lerp toward down state (state-layer tint)
    System.Windows.Forms.Timer pressTimer;

    public FluentButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = BackColor;
        FlatAppearance.MouseDownBackColor = BackColor;
        BackColor = Color.Transparent;
        Font = Theme.BodyStrong(10f);
        Cursor = Cursors.Hand;
        Height = 36;
        TabStop = true;
        MouseEnter += delegate { hover = true; Invalidate(); };
        MouseLeave += delegate { hover = false; down = false; StartPressLerp(); };
        MouseDown += delegate { down = true; StartPressLerp(); };
        MouseUp += delegate { down = false; StartPressLerp(); };
        GotFocus += delegate { focused = true; Invalidate(); };
        LostFocus += delegate { focused = false; Invalidate(); };
        pressTimer = new System.Windows.Forms.Timer();
        pressTimer.Interval = 16;
        pressTimer.Tick += delegate
        {
            int target = (down && Enabled && !Theme.ReducedMotion()) ? 3 : 0;
            if (pressStep < target) pressStep++;
            else if (pressStep > target) pressStep--;
            else { pressTimer.Stop(); return; }
            Invalidate();
            if (pressStep == target) pressTimer.Stop();
        };
    }

    void StartPressLerp()
    {
        Invalidate();
        if (Theme.ReducedMotion()) { pressStep = (down && Enabled) ? 3 : 0; Invalidate(); return; }
        if (pressTimer != null && !pressTimer.Enabled) pressTimer.Start();
    }
    protected override void Dispose(bool d) { if (d && pressTimer != null) pressTimer.Dispose(); base.Dispose(d); }

    // State-layer tint: lerp fill toward target by t (0..1).
    internal static Color LerpColor(Color a, Color b, double t)
    {
        return Color.FromArgb(a.A,
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        // Erase to parent bg first: base Button paint (system button face)
        // leaks as a black line along the bottom under the transparent
        // BackColor gap below the body rect.
        Color parentBg = Parent != null ? Parent.BackColor : Theme.Card;
        if (parentBg.A == 0) parentBg = Theme.Card;
        using (SolidBrush b = new SolidBrush(parentBg)) g.FillRectangle(b, ClientRectangle);
        int rad = Theme.RadBtn;
        Rectangle body = new Rectangle(2, 2, Width - 4, Height - 4);
        if (down && Enabled) body.Y += 1;

        Color fill, edge, txc;
        if (!Enabled)
        {
            if (Variant == FluentButtonVariant.Accent) { fill = Theme.Bar; edge = Theme.Bar; txc = Theme.Text2; }
            else if (Variant == FluentButtonVariant.Subtle) { fill = Color.Transparent; edge = Color.Transparent; txc = Theme.Text2; }
            else { fill = Theme.CardAlt; edge = Theme.Stroke; txc = Theme.Text2; }
        }
        else if (Variant == FluentButtonVariant.Accent)
        {
            fill = down ? Theme.AccentHover : (hover ? Theme.AccentHover : Theme.Accent);
            edge = Theme.AccentHover;
            txc = Theme.OnAccent;
        }
        else if (Variant == FluentButtonVariant.Subtle)
        {
            fill = down ? Theme.CardAlt2 : (hover ? Theme.CardAlt : Color.Transparent);
            edge = Color.Transparent;
            txc = Theme.Text;
        }
        else
        {
            // Flat standard button: hover = ~6% state-layer toward Text,
            // down-press lerp below adds the press tint. No outside shadow.
            fill = Theme.CardAlt;
            if (hover) fill = LerpColor(fill, Theme.Text, 0.06);
            if (down) fill = Theme.Card;
            edge = Theme.Stroke;
            txc = Theme.Text;
        }
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(body.X, body.Y, body.Width, body.Height, rad))
        {
            if (fill.A > 0)
            {
                // Vertical gradient: accent Accent->AccentHover (flat at hover/down),
                // standard CardGradTop->CardGradBottom. Press tint overlays after.
                Color gTop = fill, gBot = fill;
                if (Enabled && Variant == FluentButtonVariant.Accent && !hover && !down) { gTop = Theme.Accent; gBot = Theme.AccentHover; }
                else if (Enabled && Variant == FluentButtonVariant.Standard && !down) { gTop = Theme.CardGradTop; gBot = Theme.CardGradBottom; if (hover) { gTop = LerpColor(gTop, Theme.Text, 0.06); gBot = LerpColor(gBot, Theme.Text, 0.06); } }
                if (gTop == gBot) { using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p); }
                else using (System.Drawing.Drawing2D.LinearGradientBrush gb = new System.Drawing.Drawing2D.LinearGradientBrush(body, gTop, gBot, System.Drawing.Drawing2D.LinearGradientMode.Vertical)) g.FillPath(gb, p);
            }
            if (Enabled && pressStep > 0)
            {
                Color dark = Variant == FluentButtonVariant.Accent ? Theme.AccentHover : Color.Black;
                int a = Variant == FluentButtonVariant.Accent ? pressStep * 8 : pressStep * 10;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(a, dark))) g.FillPath(b, p);
            }
            if (edge.A > 0) { using (Pen pen = new Pen(edge)) g.DrawPath(pen, p); }
        }
        if (focused && Enabled)
        {
            // Focus ring +2 radius vs body, inset inside bounds (body at 2,2).
            Rectangle fr = new Rectangle(1, 1 + (down ? 1 : 0), Width - 2, Height - 2);
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(fr.X, fr.Y, fr.Width, fr.Height, rad + 2))
            using (Pen pen = new Pen(Theme.Accent, 2f)) g.DrawPath(pen, p);
        }
        bool hasIcon = IconKind != null && IconKind.Length > 0;
        float fsize = Font.Size;
        {
            float tw = g.MeasureString(Text ?? "", Font).Width;
            float availW = Width - 4 - (hasIcon ? 16f + 6f + 8f : 12f);
            if (tw > availW && tw > 0) fsize = Math.Max(Theme.MinTextPt, fsize * availW / tw);
        }
        Font f = fsize == Font.Size ? Font : Theme.Type(fsize, Font.Style == FontStyle.Bold ? FontWeight.Bold : FontWeight.Regular);
        {
        using (SolidBrush b = new SolidBrush(txc))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
            sf.FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap;
            sf.Trimming = StringTrimming.EllipsisCharacter;
            if (UiText.IsFa) sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
            bool rtl = UiText.IsFa;
            if (hasIcon && Text != null && Text.Length > 0)
            {
                // Group-centered icon + text: 16px icon, 6px gap, icon on the
                // leading edge (left in LTR, right in RTL).
                int tw = (int)g.MeasureString(Text, f).Width;
                int total = tw + 22;
                int gx = body.X + (body.Width - total) / 2;
                int iy = body.Y + (body.Height - 16) / 2 + (down ? 1 : 0);
                RectangleF iconBox;
                Rectangle tr;
                if (rtl)
                {
                    iconBox = new RectangleF(gx + tw + 6, iy, 16, 16);
                    tr = new Rectangle(body.X, body.Y, body.Width - 13, body.Height);
                }
                else
                {
                    iconBox = new RectangleF(gx, iy, 16, 16);
                    tr = new Rectangle(body.X + 13, body.Y, body.Width - 13, body.Height);
                }
                Icons.Draw(g, IconKind, iconBox, txc, 1.8f);
                g.DrawString(Text, f, b, tr, sf);
            }
            else if (hasIcon)
            {
                // Icon-only button: centered 18px icon in the body.
                int box = 18;
                RectangleF ib = new RectangleF(body.X + (body.Width - box) / 2f, body.Y + (body.Height - box) / 2f + (down ? 1 : 0), box, box);
                Icons.Draw(g, IconKind, ib, txc, 1.8f);
            }
            else
            {
                g.DrawString(Text, f, b, body, sf);
            }
        }
        }
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

// Fluent switch: pill track 44x24, knob 18px slides between ends.
// On = Accent fill, white knob. Off = CardAlt + Stroke, Text2 knob.
class FluentSwitch : Control
{
    bool isChecked;
    bool hover;
    double knobT; // 0 = off position, 1 = on position (slide progress)
    System.Windows.Forms.Timer slideTimer;
    public event EventHandler CheckedChanged;

    public bool Checked
    {
        get { return isChecked; }
        set
        {
            bool changed = isChecked != value;
            isChecked = value;
            if (changed)
            {
                StartSlide();
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
            Invalidate();
        }
    }

    public FluentSwitch()
    {
        Size = new Size(44, 24);
        TabStop = true;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        knobT = 0;
        slideTimer = new System.Windows.Forms.Timer();
        slideTimer.Interval = 16;
        slideTimer.Tick += delegate
        {
            double target = isChecked ? 1.0 : 0.0;
            double step = 1.0 / 8.0;
            if (knobT < target) knobT = Math.Min(target, knobT + step);
            else if (knobT > target) knobT = Math.Max(target, knobT - step);
            else { slideTimer.Stop(); return; }
            Invalidate();
            if (knobT == target) slideTimer.Stop();
        };
        MouseEnter += delegate { hover = true; Invalidate(); };
        MouseLeave += delegate { hover = false; Invalidate(); };
    }

    void StartSlide()
    {
        if (Theme.ReducedMotion())
        {
            knobT = isChecked ? 1.0 : 0.0;
            if (slideTimer != null) slideTimer.Stop();
            Invalidate();
            return;
        }
        if (slideTimer != null && !slideTimer.Enabled) slideTimer.Start();
    }

    void Toggle()
    {
        Checked = !isChecked;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled) { Focus(); Toggle(); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && Enabled)
        {
            Toggle();
            e.Handled = true;
        }
        else base.OnKeyDown(e);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        if (keyData == Keys.Space || keyData == Keys.Enter) return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        // Erase to parent bg first: base Control paint leaks under the
        // transparent BackColor, flashing a light box in dark mode.
        Color parentBg = Parent != null ? Parent.BackColor : Theme.Card;
        if (parentBg.A == 0) parentBg = Theme.Card;
        using (SolidBrush b = new SolidBrush(parentBg)) g.FillRectangle(b, ClientRectangle);
        Rectangle track = new Rectangle(1, 1, Width - 2, Height - 2);
        Color fill = isChecked ? Theme.Accent : Theme.CardAlt;
        if (hover && Enabled && !isChecked) fill = FluentButton.LerpColor(fill, Theme.Text, 0.06);
        if (hover && Enabled && isChecked) fill = Theme.AccentHover;
        Color edge = isChecked ? Theme.AccentHover : Theme.StrokeStrong;
        int rad = track.Height / 2;
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(track.X, track.Y, track.Width, track.Height, rad))
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
            using (Pen pen = new Pen(edge)) g.DrawPath(pen, p);
        }
        int knobD = 18;
        int minX = track.X + 3;
        int maxX = track.X + track.Width - knobD - 3;
        int kx = UiText.IsFa
            ? maxX - (int)Math.Round((maxX - minX) * knobT)
            : minX + (int)Math.Round((maxX - minX) * knobT);
        int ky = track.Y + (track.Height - knobD) / 2;
        Color knobCol = isChecked ? Color.White : Theme.Text2;
        using (SolidBrush b = new SolidBrush(knobCol))
            g.FillEllipse(b, kx, ky, knobD, knobD);
        if (Focused && Enabled)
        {
            Rectangle fr = new Rectangle(0, 0, Width - 1, Height - 1);
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(fr.X, fr.Y, fr.Width, fr.Height, rad + 1))
            using (Pen pen = new Pen(Theme.Accent, 2f)) g.DrawPath(pen, p);
        }
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
    protected override void Dispose(bool d) { if (d && slideTimer != null) slideTimer.Dispose(); base.Dispose(d); }
}

// Logo image control: paints Theme logo bitmap (full lockup or monogram)
// per-paint by theme, aspect-preserved Zoom into client rect. Never disposes
// cached bitmap. Invalidate via tree walk on theme/lang switch repaints.
class LogoPicture : Control
{
    public bool Mono;
    public LogoPicture() { TabStop = false; SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true); BackColor = Color.Transparent; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Bitmap bmp = Mono ? Theme.LogoMonoBitmap : Theme.LogoBitmap;
        if (bmp == null) return;
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        Rectangle cr = ClientRectangle;
        float scale = Math.Min((float)cr.Width / bmp.Width, (float)cr.Height / bmp.Height);
        int dw = Math.Max(1, (int)(bmp.Width * scale));
        int dh = Math.Max(1, (int)(bmp.Height * scale));
        Rectangle dst = new Rectangle((cr.Width - dw) / 2, (cr.Height - dh) / 2, dw, dh);
        g.DrawImage(bmp, dst);
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

// ------------------------------------------------------------------
// Vector icon set: every icon drawn in code on a 24x24 grid.
// No icon font, no image files. Stroke weight is in logical px.
// ------------------------------------------------------------------
static class Icons
{
    // Legacy kind aliases from the old icon-font API; new code uses the
    // canonical names (plus, check, settings, trash, gauge, dashboard).
    static string Alias(string name)
    {
        if (name == "add") return "plus";
        if (name == "test") return "check";
        if (name == "gear") return "settings";
        if (name == "delete") return "trash";
        if (name == "latency") return "gauge";
        if (name == "home") return "dashboard";
        return name;
    }

    public static void Draw(Graphics g, string name, RectangleF box, Color color, float stroke)
    {
        if (g == null || string.IsNullOrEmpty(name)) return;
        if (box.Width <= 0 || box.Height <= 0) return;
        name = Alias(name);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float sc = Math.Min(box.Width, box.Height) / 24f;
        float ox = box.X + (box.Width - 24f * sc) / 2f;
        float oy = box.Y + (box.Height - 24f * sc) / 2f;
        float w = Math.Max(0.6f, stroke * sc);
        using (Pen pen = new Pen(color, w))
        {
            pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
            pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
            pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
            switch (name)
            {
                case "power":
                    g.DrawArc(pen, R(ox, oy, sc, 4, 6, 16, 16), -55f, 250f);
                    g.DrawLine(pen, P(ox, oy, sc, 12, 2.5f), P(ox, oy, sc, 12, 8.5f));
                    break;
                case "dashboard":
                    Round(g, pen, ox, oy, sc, 3, 3, 7.5f, 7.5f, 1.8f); Round(g, pen, ox, oy, sc, 13.5f, 3, 7.5f, 7.5f, 1.8f);
                    Round(g, pen, ox, oy, sc, 3, 13.5f, 7.5f, 7.5f, 1.8f); Round(g, pen, ox, oy, sc, 13.5f, 13.5f, 7.5f, 7.5f, 1.8f);
                    break;
                case "compact":
                    Round(g, pen, ox, oy, sc, 3, 5, 18, 14, 2f);
                    g.DrawLine(pen, P(ox, oy, sc, 8.5f, 5), P(ox, oy, sc, 8.5f, 19));
                    break;
                case "mini":
                    Round(g, pen, ox, oy, sc, 3, 6, 18, 12, 2f);
                    using (SolidBrush b = new SolidBrush(color)) g.FillRectangle(b, R(ox, oy, sc, 13.5f, 12, 5, 4));
                    break;
                case "settings":
                    g.DrawEllipse(pen, R(ox, oy, sc, 5.5f, 5.5f, 13, 13));
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4.0;
                        float x1 = 12f + (float)(8.2 * Math.Cos(a)), y1 = 12f + (float)(8.2 * Math.Sin(a));
                        float x2 = 12f + (float)(10.6 * Math.Cos(a)), y2 = 12f + (float)(10.6 * Math.Sin(a));
                        g.DrawLine(pen, P(ox, oy, sc, x1, y1), P(ox, oy, sc, x2, y2));
                    }
                    g.DrawEllipse(pen, R(ox, oy, sc, 9.8f, 9.8f, 4.4f, 4.4f));
                    break;
                case "plus":
                    g.DrawLine(pen, P(ox, oy, sc, 12, 4), P(ox, oy, sc, 12, 20));
                    g.DrawLine(pen, P(ox, oy, sc, 4, 12), P(ox, oy, sc, 20, 12));
                    break;
                case "link":
                    Round(g, pen, ox, oy, sc, 2.5f, 9, 11, 6, 3f);
                    Round(g, pen, ox, oy, sc, 10.5f, 9, 11, 6, 3f);
                    break;
                case "check":
                    Poly(g, pen, ox, oy, sc, new float[] { 4, 13, 10, 19, 20, 5 });
                    break;
                case "check-circle":
                    g.DrawEllipse(pen, R(ox, oy, sc, 3, 3, 18, 18));
                    Poly(g, pen, ox, oy, sc, new float[] { 8, 12.5f, 11, 15.5f, 16.5f, 8.5f });
                    break;
                case "refresh":
                    g.DrawArc(pen, R(ox, oy, sc, 4, 5, 16, 16), 30f, 300f);
                    Poly(g, pen, ox, oy, sc, new float[] { 17.8f, 3.2f, 17.8f, 9, 11.8f, 9 });
                    break;
                case "restore":
                    g.DrawArc(pen, R(ox, oy, sc, 4, 5, 16, 16), 60f, -300f);
                    Poly(g, pen, ox, oy, sc, new float[] { 6.2f, 3.2f, 6.2f, 9, 12.2f, 9 });
                    break;
                case "trash":
                    g.DrawLine(pen, P(ox, oy, sc, 4, 7), P(ox, oy, sc, 20, 7));
                    Poly(g, pen, ox, oy, sc, new float[] { 9, 7, 9, 4.5f, 15, 4.5f, 15, 7 });
                    Round(g, pen, ox, oy, sc, 6, 8.5f, 12, 11.5f, 2f);
                    g.DrawLine(pen, P(ox, oy, sc, 10, 12), P(ox, oy, sc, 10, 16.5f));
                    g.DrawLine(pen, P(ox, oy, sc, 14, 12), P(ox, oy, sc, 14, 16.5f));
                    break;
                case "close":
                    g.DrawLine(pen, P(ox, oy, sc, 6, 6), P(ox, oy, sc, 18, 18));
                    g.DrawLine(pen, P(ox, oy, sc, 18, 6), P(ox, oy, sc, 6, 18));
                    break;
                case "chevron-up":
                    Poly(g, pen, ox, oy, sc, new float[] { 6, 15, 12, 9, 18, 15 });
                    break;
                case "chevron-down":
                    Poly(g, pen, ox, oy, sc, new float[] { 6, 9, 12, 15, 18, 9 });
                    break;
                case "chevron-left":
                    Poly(g, pen, ox, oy, sc, new float[] { 15, 6, 9, 12, 15, 18 });
                    break;
                case "chevron-right":
                    Poly(g, pen, ox, oy, sc, new float[] { 9, 6, 15, 12, 9, 18 });
                    break;
                case "expand":
                    Poly(g, pen, ox, oy, sc, new float[] { 12, 4, 20, 4, 20, 12 });
                    g.DrawLine(pen, P(ox, oy, sc, 20, 4), P(ox, oy, sc, 12, 12));
                    Poly(g, pen, ox, oy, sc, new float[] { 12, 20, 4, 20, 4, 12 });
                    g.DrawLine(pen, P(ox, oy, sc, 4, 20), P(ox, oy, sc, 12, 12));
                    break;
                case "paste":
                    Round(g, pen, ox, oy, sc, 6, 4, 12, 17, 2.2f);
                    Round(g, pen, ox, oy, sc, 9.8f, 2, 4.4f, 4, 1.2f);
                    g.DrawLine(pen, P(ox, oy, sc, 9.5f, 11), P(ox, oy, sc, 14.5f, 11));
                    g.DrawLine(pen, P(ox, oy, sc, 9.5f, 15), P(ox, oy, sc, 14.5f, 15));
                    break;
                case "shield":
                    using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        p.AddBezier(P(ox, oy, sc, 12, 2.8f), P(ox, oy, sc, 15.5f, 4.6f), P(ox, oy, sc, 18.6f, 5.4f), P(ox, oy, sc, 19, 5.8f));
                        p.AddLine(P(ox, oy, sc, 19, 5.8f), P(ox, oy, sc, 19, 11.5f));
                        p.AddBezier(P(ox, oy, sc, 19, 11.5f), P(ox, oy, sc, 18.8f, 17f), P(ox, oy, sc, 15.6f, 19.4f), P(ox, oy, sc, 12, 21.2f));
                        p.AddBezier(P(ox, oy, sc, 12, 21.2f), P(ox, oy, sc, 8.4f, 19.4f), P(ox, oy, sc, 5.2f, 17f), P(ox, oy, sc, 5, 11.5f));
                        p.AddLine(P(ox, oy, sc, 5, 11.5f), P(ox, oy, sc, 5, 5.8f));
                        p.AddBezier(P(ox, oy, sc, 5, 5.8f), P(ox, oy, sc, 5.4f, 5.4f), P(ox, oy, sc, 8.5f, 4.6f), P(ox, oy, sc, 12, 2.8f));
                        p.CloseFigure();
                        g.DrawPath(pen, p);
                    }
                    Poly(g, pen, ox, oy, sc, new float[] { 9, 12, 11.2f, 14.2f, 15.2f, 9.4f });
                    break;
                case "sun":
                    g.DrawEllipse(pen, R(ox, oy, sc, 7.5f, 7.5f, 9, 9));
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4.0 + Math.PI / 8.0;
                        float x1 = 12f + (float)(6.3 * Math.Cos(a)), y1 = 12f + (float)(6.3 * Math.Sin(a));
                        float x2 = 12f + (float)(9.2 * Math.Cos(a)), y2 = 12f + (float)(9.2 * Math.Sin(a));
                        g.DrawLine(pen, P(ox, oy, sc, x1, y1), P(ox, oy, sc, x2, y2));
                    }
                    break;
                case "moon":
                    using (System.Drawing.Drawing2D.GraphicsPath outer = new System.Drawing.Drawing2D.GraphicsPath())
                    using (System.Drawing.Drawing2D.GraphicsPath cut = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        outer.AddEllipse(R(ox, oy, sc, 4, 3, 16, 18));
                        cut.AddEllipse(R(ox, oy, sc, 9.5f, 2, 12.5f, 14.5f));
                        using (Region region = new Region(outer)) { region.Exclude(cut); using (SolidBrush b = new SolidBrush(color)) g.FillRegion(b, region); }
                    }
                    break;
                case "warning":
                    using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        p.AddLine(P(ox, oy, sc, 12, 4.5f), P(ox, oy, sc, 20.5f, 19));
                        p.AddLine(P(ox, oy, sc, 20.5f, 19), P(ox, oy, sc, 3.5f, 19));
                        p.CloseFigure();
                        g.DrawPath(pen, p);
                    }
                    g.DrawLine(pen, P(ox, oy, sc, 12, 10.5f), P(ox, oy, sc, 12, 14.5f));
                    using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, R(ox, oy, sc, 11.1f, 16.3f, 1.8f, 1.8f));
                    break;
                case "info":
                    g.DrawEllipse(pen, R(ox, oy, sc, 3, 3, 18, 18));
                    using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, R(ox, oy, sc, 11, 7, 2, 2));
                    g.DrawLine(pen, P(ox, oy, sc, 12, 11), P(ox, oy, sc, 12, 16));
                    break;
                case "download":
                    g.DrawLine(pen, P(ox, oy, sc, 12, 3.5f), P(ox, oy, sc, 12, 14.5f));
                    Poly(g, pen, ox, oy, sc, new float[] { 7, 9.5f, 12, 14.5f, 17, 9.5f });
                    Poly(g, pen, ox, oy, sc, new float[] { 4, 13.5f, 4, 20, 20, 20, 20, 13.5f });
                    break;
                case "upload":
                    g.DrawLine(pen, P(ox, oy, sc, 12, 20.5f), P(ox, oy, sc, 12, 9.5f));
                    Poly(g, pen, ox, oy, sc, new float[] { 7, 14.5f, 12, 9.5f, 17, 14.5f });
                    Poly(g, pen, ox, oy, sc, new float[] { 4, 10.5f, 4, 20, 20, 20, 20, 10.5f });
                    break;
                case "gauge":
                    g.DrawArc(pen, R(ox, oy, sc, 4, 5, 16, 14), 180f, 180f);
                    g.DrawLine(pen, P(ox, oy, sc, 12, 12), P(ox, oy, sc, 16.5f, 8));
                    using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, R(ox, oy, sc, 10.7f, 10.7f, 2.6f, 2.6f));
                    break;
                case "globe":
                    g.DrawEllipse(pen, R(ox, oy, sc, 3, 3, 18, 18));
                    g.DrawEllipse(pen, R(ox, oy, sc, 8, 3, 8, 18));
                    g.DrawLine(pen, P(ox, oy, sc, 3, 12), P(ox, oy, sc, 21, 12));
                    break;
                case "user":
                    g.DrawEllipse(pen, R(ox, oy, sc, 8.5f, 3.5f, 7, 7));
                    g.DrawArc(pen, R(ox, oy, sc, 5, 12, 14, 11), 195f, 150f);
                    break;
                case "eye":
                    EyeOutline(g, pen, ox, oy, sc);
                    g.DrawEllipse(pen, R(ox, oy, sc, 9, 9, 6, 6));
                    break;
                case "eye-off":
                    EyeOutline(g, pen, ox, oy, sc);
                    g.DrawEllipse(pen, R(ox, oy, sc, 9, 9, 6, 6));
                    g.DrawLine(pen, P(ox, oy, sc, 4, 20), P(ox, oy, sc, 20, 4));
                    break;
                case "auto":
                    Round(g, pen, ox, oy, sc, 3, 4.5f, 18, 12, 2f);
                    g.DrawLine(pen, P(ox, oy, sc, 12, 16.5f), P(ox, oy, sc, 12, 20));
                    g.DrawLine(pen, P(ox, oy, sc, 8, 20), P(ox, oy, sc, 16, 20));
                    break;
                case "dot":
                    using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, R(ox, oy, sc, 8.5f, 8.5f, 7, 7));
                    break;
                default:
                    break;
            }
        }
    }

    public static void Draw(Graphics g, string name, RectangleF box, Color color)
    {
        Draw(g, name, box, color, 1.75f);
    }

    static PointF P(float ox, float oy, float sc, float x, float y)
    {
        return new PointF(ox + x * sc, oy + y * sc);
    }

    static RectangleF R(float ox, float oy, float sc, float x, float y, float w, float h)
    {
        return new RectangleF(ox + x * sc, oy + y * sc, w * sc, h * sc);
    }

    static void Round(Graphics g, Pen pen, float ox, float oy, float sc, float x, float y, float w, float h, float r)
    {
        RectangleF rr = R(ox, oy, sc, x, y, w, h);
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect((int)rr.X, (int)rr.Y, (int)rr.Width, (int)rr.Height, Math.Max(1, (int)(r * sc))))
            g.DrawPath(pen, p);
    }

    static void Poly(Graphics g, Pen pen, float ox, float oy, float sc, float[] xy)
    {
        int n = xy.Length / 2;
        PointF[] pts = new PointF[n];
        for (int i = 0; i < n; i++) pts[i] = P(ox, oy, sc, xy[i * 2], xy[i * 2 + 1]);
        if (n == 2) g.DrawLine(pen, pts[0], pts[1]);
        else if (n > 2) g.DrawLines(pen, pts);
    }

    static void EyeOutline(Graphics g, Pen pen, float ox, float oy, float sc)
    {
        using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
        {
            p.AddBezier(P(ox, oy, sc, 2.5f, 12), P(ox, oy, sc, 5.5f, 6.2f), P(ox, oy, sc, 8.5f, 4.2f), P(ox, oy, sc, 12, 4.2f));
            p.AddBezier(P(ox, oy, sc, 12, 4.2f), P(ox, oy, sc, 15.5f, 4.2f), P(ox, oy, sc, 18.5f, 6.2f), P(ox, oy, sc, 21.5f, 12));
            p.AddBezier(P(ox, oy, sc, 21.5f, 12), P(ox, oy, sc, 18.5f, 17.8f), P(ox, oy, sc, 15.5f, 19.8f), P(ox, oy, sc, 12, 19.8f));
            p.AddBezier(P(ox, oy, sc, 12, 19.8f), P(ox, oy, sc, 8.5f, 19.8f), P(ox, oy, sc, 5.5f, 17.8f), P(ox, oy, sc, 2.5f, 12));
            p.CloseFigure();
            g.DrawPath(pen, p);
        }
    }
}

// Theme quick toggle: sun (Light) left, moon (Dark) right; visual order
// fixed in both languages. PendingMode is set before ThemeChanged fires.
class ThemeToggle : Control
{
    public event EventHandler ThemeChanged;
    public ThemeMode PendingMode;
    bool hoverSun, hoverMoon, focusedHalfDark;
    public ThemeToggle()
    {
        Size = new Size(76, 28);
        TabStop = true;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        MouseMove += delegate(object ss, MouseEventArgs e)
        {
            Rectangle l, r; CellRects(out l, out r);
            bool hs = l.Contains(e.Location), hm = r.Contains(e.Location);
            if (hs != hoverSun || hm != hoverMoon) { hoverSun = hs; hoverMoon = hm; Invalidate(); }
        };
        MouseLeave += delegate { hoverSun = hoverMoon = false; Invalidate(); };
        GotFocus += delegate { focusedHalfDark = Theme.IsDark; Invalidate(); };
        LostFocus += delegate { Invalidate(); };
    }

    void CellRects(out Rectangle left, out Rectangle right)
    {
        int hw = Width / 2;
        left = new Rectangle(1, 1, hw - 1, Height - 2);
        right = new Rectangle(hw, 1, Width - hw - 1, Height - 2);
    }

    void SetMode(ThemeMode mode)
    {
        bool dark = mode == ThemeMode.Dark;
        if (Theme.IsDark == dark && Theme.Mode == mode) { Invalidate(); return; }
        PendingMode = mode;
        EventHandler h = ThemeChanged;
        if (h != null) h(this, EventArgs.Empty);
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (!Enabled) return;
        Focus();
        Rectangle left, right; CellRects(out left, out right);
        if (right.Contains(e.Location)) SetMode(ThemeMode.Dark);
        else if (left.Contains(e.Location)) SetMode(ThemeMode.Light);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        if (keyData == Keys.Space || keyData == Keys.Enter || keyData == Keys.Left || keyData == Keys.Right) return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled) { base.OnKeyDown(e); return; }
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
        {
            focusedHalfDark = !focusedHalfDark;
            Invalidate();
            e.Handled = true;
            return;
        }
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
        {
            SetMode(focusedHalfDark ? ThemeMode.Dark : ThemeMode.Light);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color parentBg = Parent != null ? Parent.BackColor : Theme.Card;
        if (parentBg.A == 0) parentBg = Theme.Card;
        using (SolidBrush b = new SolidBrush(parentBg)) g.FillRectangle(b, ClientRectangle);
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        int rad = Height / 2;
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(r.X, r.Y, r.Width, r.Height, rad))
        {
            using (SolidBrush b = new SolidBrush(Theme.CardAlt)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Stroke)) g.DrawPath(pen, p);
        }
        Rectangle left, right; CellRects(out left, out right);
        PaintCell(g, left, "sun", !Theme.IsDark, hoverSun);
        PaintCell(g, right, "moon", Theme.IsDark, hoverMoon);
        if (Focused && Enabled)
        {
            Rectangle fr = focusedHalfDark ? right : left;
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(fr.X + 1, fr.Y + 1, fr.Width - 2, fr.Height - 2, Theme.RadSegCell))
            using (Pen pen = new Pen(Theme.Accent, 1.6f)) g.DrawPath(pen, p);
        }
    }

    void PaintCell(Graphics g, Rectangle cell, string icon, bool sel, bool hover)
    {
        if (sel)
        {
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(cell.X, cell.Y, cell.Width, cell.Height, Theme.RadSegCell))
            using (SolidBrush b = new SolidBrush(Theme.AccentWeak)) g.FillPath(b, p);
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(cell.X, cell.Y, cell.Width, cell.Height, Theme.RadSegCell))
            using (Pen pen = new Pen(Theme.Accent)) g.DrawPath(pen, p);
        }
        else if (hover)
        {
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(cell.X, cell.Y, cell.Width, cell.Height, Theme.RadSegCell))
            using (SolidBrush b = new SolidBrush(Theme.CardAlt2)) g.FillPath(b, p);
        }
        int isz = Math.Min(cell.Width - 14, cell.Height - 6);
        RectangleF ib = new RectangleF(cell.X + (cell.Width - isz) / 2f, cell.Y + (cell.Height - isz) / 2f, isz, isz);
        Icons.Draw(g, icon, ib, sel ? Theme.AccentText : Theme.Text2, 1.9f);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

// Small rotating arc used for checking/working states.
class Spinner : Control
{
    int phase = 0;
    System.Windows.Forms.Timer timer;
    public Spinner()
    {
        Size = new Size(18, 18);
        TabStop = false;
        DoubleBuffered = true;
        timer = new System.Windows.Forms.Timer();
        timer.Interval = 50;
        timer.Tick +=delegate { phase = (phase + 1) % 40; Invalidate(); };
    }
    public void Start()
    {
        if (Theme.ReducedMotion()) { Invalidate(); return; }
        if (!timer.Enabled) timer.Start();
    }
    public void Stop()
    {
        timer.Stop();
        phase = 0;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int d = Math.Min(Width, Height) - 4;
        if (d <= 0) return;
        Rectangle r = new Rectangle((Width - d) / 2, (Height - d) / 2, d, d);
        float start = (phase * 9) % 360;
        using (Pen pen = new Pen(Theme.Accent, 2.2f))
        {
            pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
            pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
            g.DrawArc(pen, r, start, 270f);
        }
    }
    protected override void Dispose(bool d) { if (d && timer != null) timer.Dispose(); base.Dispose(d); }
}

class FluentCard : Panel
{
    string title = "";
    public string Title
    {
        get { return title; }
        set
        {
            title = value ?? "";
            ApplyPadding();
            Invalidate();
        }
    }
    public FluentCard()
    {
        // Transparent so base paint does not fill square corners outside
        // the rounded path; parent bg shows through corners.
        BackColor = Color.Transparent;
        ApplyPadding();
    }
    void ApplyPadding()
    {
        // Reserve title band (title y=10..30) so children start below it.
        // Body is painted inset by the shadow pads, so children need the
        // same left/top offset to stay visually inside the card face.
        Padding = new Padding(Theme.ShadowPadX + Theme.CardPadding,
                               Theme.ShadowPadTop + ((title != null && title.Length > 0) ? 36 : Theme.CardPadding),
                               Theme.ShadowPadX + Theme.CardPadding, Theme.ShadowPadBottom + Theme.CardPadding);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        // Painted body inset by shadow pads: shadow (DrawCardShadow)
        // expands past the face but stays inside client bounds — no
        // clipping at card edges. Children keep their coords; Padding
        // above adds the same pads so layout is unchanged visually.
        Rectangle r = new Rectangle(Theme.ShadowPadX, Theme.ShadowPadTop,
                            Width - Theme.ShadowPadX * 2 - 1, Height - Theme.ShadowPadTop - Theme.ShadowPadBottom - 1);
        if (!Theme.IsDark)
            Theme.DrawCardShadow(g, r, Theme.RadCard);
        Color edgeCol = Theme.IsDark ? Theme.Stroke : Theme.CardEdgeLight;
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(r.X, r.Y, r.Width, r.Height, Theme.RadCard))
        {
            using (System.Drawing.Drawing2D.LinearGradientBrush gb = new System.Drawing.Drawing2D.LinearGradientBrush(r, Theme.CardGradTop, Theme.CardGradBottom, System.Drawing.Drawing2D.LinearGradientMode.Vertical)) g.FillPath(gb, p);
            // glass sheen: faint diagonal sweep over the card face
            Color sheen = Theme.IsDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(16, 13, 148, 136);
            using (System.Drawing.Drawing2D.LinearGradientBrush sb = new System.Drawing.Drawing2D.LinearGradientBrush(r, sheen, Color.FromArgb(0, sheen.R, sheen.G, sheen.B), System.Drawing.Drawing2D.LinearGradientMode.ForwardDiagonal)) g.FillPath(sb, p);
            using (Pen pen = new Pen(edgeCol)) g.DrawPath(pen, p);
        }
        if (Title != null && Title.Length > 0)
        {
            Font f = Theme.Heading(13f); // cached, not owned
            using (SolidBrush b = new SolidBrush(Theme.Text))
            using (StringFormat sf = new StringFormat())
            {
                if (UiText.IsFa)
                {
                    sf.Alignment = StringAlignment.Far; sf.LineAlignment = StringAlignment.Near;
                    sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
                }
                else { sf.Alignment = StringAlignment.Near; sf.LineAlignment = StringAlignment.Near; }
                sf.Trimming = StringTrimming.EllipsisCharacter; sf.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawString(Title, f, b, new RectangleF(r.X + Theme.CardPadding, r.Y + Theme.SpacingSm + 2, r.Width - Theme.CardPadding * 2, 20), sf);
            }
        }
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

class StatusChip : Control
{
    bool on, any, has;
    string text = "";
    public StatusChip()
    {
        Size = new Size(150, 28);
        TabStop = false;
        SetState(false, false, false);
    }
    public void SetState(bool onState, bool anyState, bool hasAdapters)
    {
        on = onState; any = anyState; has = hasAdapters;
        text = UiText.StatusFull(on, any, has);
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color dot;
        if (!has) dot = Theme.Err;
        else if (on) dot = Theme.Ok;
        else if (any) dot = Theme.Warn;
        else dot = Theme.Text2;
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        int rad = Math.Min(Theme.RadChip, Height / 2);
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(r.X, r.Y, r.Width, r.Height, rad))
        {
            using (SolidBrush b = new SolidBrush(Theme.CardAlt)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Stroke)) g.DrawPath(pen, p);
        }
        int cx = UiText.IsFa ? Width - 16 : 16, cy = Height / 2;
        using (SolidBrush b = new SolidBrush(dot)) g.FillEllipse(b, cx - 3, cy - 3, 7, 7);
        Font f = Theme.BodyStrong(9.5f); // cached, not owned
        using (SolidBrush b = new SolidBrush(Theme.Text))
        using (StringFormat sf = new StringFormat())
        {
            sf.LineAlignment = StringAlignment.Center;
            sf.Trimming = StringTrimming.EllipsisCharacter; sf.FormatFlags = StringFormatFlags.NoWrap;
            if (UiText.IsFa)
            {
                sf.Alignment = StringAlignment.Far;
                sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
                g.DrawString(text, f, b, new RectangleF(8, 0, Width - 36, Height), sf);
            }
            else
            {
                sf.Alignment = StringAlignment.Near;
                g.DrawString(text, f, b, new RectangleF(28, 0, Width - 36, Height), sf);
            }
        }
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

class InfoBar : Panel
{
    enum BarKind { None, Error, Warn, Ok }
    BarKind kind = BarKind.None;
    string msg = "";
    public event EventHandler Dismissed;
    public InfoBar()
    {
        Height = 36;
        Visible = false;
        TabStop = false;
        Cursor = Cursors.Hand;
    }
    void Set(BarKind k, string m)
    {
        kind = k; msg = m ?? "";
        Visible = msg.Length > 0;
        Invalidate();
    }
    public void ShowError(string m) { Set(BarKind.Error, m); }
    public void ShowWarn(string m) { Set(BarKind.Warn, m); }
    public void ShowOk(string m) { Set(BarKind.Ok, m); }
    public void Clear() { kind = BarKind.None; msg = ""; Visible = false; Invalidate(); }

    Rectangle CloseRect()
    {
        int x = UiText.IsFa ? 2 : Width - 22;
        return new Rectangle(x, (Height - 20) / 2, 20, 20);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (kind == BarKind.None) return;
        if (CloseRect().Contains(e.Location))
        {
            EventHandler h = Dismissed;
            if (h != null) h(this, EventArgs.Empty);
            else Clear();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (kind == BarKind.None) return;
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color bg, fg, iconCol;
        string icon;
        if (kind == BarKind.Error) { bg = Theme.ErrWeak; fg = Theme.Err; iconCol = Theme.Err; icon = "warning"; }
        else if (kind == BarKind.Warn) { bg = Theme.WarnWeak; fg = Theme.Warn; iconCol = Theme.Warn; icon = "warning"; }
        else { bg = Theme.OkWeak; fg = Theme.Text; iconCol = Theme.Ok; icon = "info"; }
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(r.X, r.Y, r.Width, r.Height, Theme.RadBtn))
        {
            using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Stroke)) g.DrawPath(pen, p);
        }
        bool rtl = UiText.IsFa;
        int iconCx = rtl ? Width - 20 : 20;
        Icons.Draw(g, icon, new RectangleF(iconCx - 8, Height / 2f - 8, 16, 16), iconCol, 1.8f);
        Rectangle closeR = CloseRect();
        Icons.Draw(g, "close", new RectangleF(closeR.X + 3, closeR.Y + 3, 14, 14), Theme.Text2, 1.8f);
        Font f = Theme.Caption(9.5f); // cached, not owned
        float tx = rtl ? 30 : 36;
        float tw = Math.Max(10, Width - tx - 30);
        using (SolidBrush b = new SolidBrush(fg))
        using (StringFormat sf = new StringFormat())
        {
            sf.LineAlignment = StringAlignment.Center;
            sf.Trimming = StringTrimming.EllipsisCharacter; sf.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            if (rtl)
            {
                sf.Alignment = StringAlignment.Far;
                sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
            }
            else sf.Alignment = StringAlignment.Near;
            g.DrawString(msg, f, b, new RectangleF(tx, 0, tw, Height), sf);
        }
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

class PowerToggle : Control
{
    bool isOn;
    bool busy;
    bool pulse = true;
    int pulseStep = -1; // toggle overshoot ring, -1 = idle; 0..12 decay over ~600ms (13 ticks x 50ms)
    public bool IsOn
    {
        get { return isOn; }
        set
        {
            bool changed = isOn != value;
            isOn = value;
            if (changed && !Theme.ReducedMotion()) { pulseStep = 0; if (timer != null && !timer.Enabled) timer.Start(); }
            UpdateTimerState(); Invalidate();
        }
    }
    public bool Busy { get { return busy; } set { busy = value; UpdateTimerState(); Invalidate(); } }
    bool showText = true;
    // false = power glyph only (compact/shell/mini); true = ON/OFF caption.
    public bool ShowText
    {
        get { return showText; }
        set { showText = value; Invalidate(); }
    }
    bool hover;
    int phase = 0;
    System.Windows.Forms.Timer timer;
    public PowerToggle()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        BackColor = Color.Transparent;
        Size = new Size(120, 120);
        Cursor = Cursors.Hand;
        TabStop = false;
        timer = new System.Windows.Forms.Timer();
        timer.Interval = 50;
        timer.Tick += delegate
        {
            phase = (phase + 1) % 40;
            if (pulseStep >= 0) { pulseStep++; if (pulseStep > 12) { pulseStep = -1; UpdateTimerState(); } }
            Invalidate();
        };
    }
    // Single timer helper. Pulse halo animates only when IsOn && !Busy && pulse
    // (SetPulse(true) while off/busy no longer spins timer needlessly for halo).
    // Busy ring is the one other animation sharing phase, so timer also runs
    // while Busy; halo paint below stays gated to IsOn && pulse && !Busy.
    public void SetPulse(bool on)
    {
        pulse = on;
        UpdateTimerState();
        if (!on && !busy) { phase = 0; Invalidate(); }
    }
    void UpdateTimerState()
    {
        if (timer == null) return;
        bool shouldRun = Busy || pulseStep >= 0 || (IsOn && !Busy && pulse);
        if (shouldRun) { if (!timer.Enabled) timer.Start(); }
        else timer.Stop();
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (!Busy) OnClick(EventArgs.Empty); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int cx = Width / 2, cy = Height / 2;
        int lift = hover && !Busy ? 1 : 0;
        int d = Math.Min(Width, Height);
        if (d > 120) d = 120;
        int r = d / 2;
        Rectangle disc = new Rectangle(cx - r, cy - r - lift, d, d);

        if (pulseStep >= 0 && Width > 0)
        {
            // Toggle pulse: ring starts +6px overshoot, decays to 0 over 12 ticks.
            float t = pulseStep / 12f;
            int rr = r + (int)Math.Round(6 * (1 - t)) + 2;
            if (rr > Math.Min(Width, Height) / 2 - 1) rr = Math.Min(Width, Height) / 2 - 1;
            if (rr > r)
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(90 * (1 - t) * (1 - t)), Theme.Accent)))
                    g.FillEllipse(b, cx - rr, cy - rr - lift, rr * 2, rr * 2);
        }
        if (IsOn && pulse && !Busy && timer.Enabled)
        {
            float t = phase / 40f;
            int rr = r + (int)(8 * t);
            if (Math.Min(Width, Height) < 60) rr = Math.Min(rr, Math.Min(Width, Height) / 2 - 1);
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(50 * (1 - t)), Theme.Accent)))
                g.FillEllipse(b, cx - rr, cy - rr - lift, rr * 2, rr * 2);
        }
        Color fill = IsOn ? Theme.Accent : Theme.CardAlt;
        Color edge = IsOn ? Theme.AccentHover : Theme.StrokeStrong;
        Color glyph = IsOn ? Theme.OnAccent : Theme.Text2;
        using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
        {
            p.AddEllipse(disc);
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
            using (Pen pen = new Pen(edge)) g.DrawPath(pen, p);
        }
        // power glyph (vector Icons set)
        float s = d / 120f;
        int gw = (int)(46 * s);
        Icons.Draw(g, "power", new RectangleF(cx - gw / 2f, cy - gw / 2f - lift, gw, gw), glyph, Math.Max(1.5f, 3.4f * s));
        if (showText && Math.Min(Width, Height) >= 60)
        {
            Font f = Theme.Value(Math.Max(8f, 10f * s)); // cached, not owned
            using (SolidBrush b = new SolidBrush(glyph))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(Busy ? "..." : (IsOn ? "ON" : "OFF"), f, b, new RectangleF(0, cy + (int)(30 * s) - lift, Width, 20), sf);
            }
        }
        if (Busy)
        {
            int bd = d + 10;
            Rectangle ring = new Rectangle(cx - bd / 2, cy - bd / 2 - lift, bd, bd);
            using (Pen pen = new Pen(Theme.Accent, 3f))
            {
                pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                g.DrawArc(pen, ring, phase * 9, 200);
            }
        }
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
    protected override void Dispose(bool d) { if (d && timer != null) timer.Dispose(); base.Dispose(d); }
}

class NavItemPanel : Panel
{
    string itemText = "";
    string iconKind = "";
    bool selected;
    bool hover;
    public NavItemPanel()
    {
        Height = 36;
        Cursor = Cursors.Hand;
        TabStop = false;
        MouseEnter += delegate { hover = true; Invalidate(); };
        MouseLeave += delegate { hover = false; Invalidate(); };
    }
    public new string Text
    {
        get { return itemText; }
        set { itemText = value ?? ""; Invalidate(); }
    }
    public bool Selected
    {
        get { return selected; }
        set { selected = value; Invalidate(); }
    }
    public string IconKind
    {
        get { return iconKind; }
        set { iconKind = value ?? ""; Invalidate(); }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color fill = selected ? Theme.CardAlt : (hover ? Color.FromArgb(120, Theme.CardAlt) : Color.Transparent);
        if (fill.A > 0)
        {
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(r.X, r.Y, r.Width, r.Height, Theme.RadNav))
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
        }
        if (selected)
        {
            // Left accent bar, clipped to the rounded nav outline.
            using (System.Drawing.Drawing2D.GraphicsPath clip = Theme.RoundRect(0, 0, Width - 1, Height - 1, Theme.RadNav))
            {
                Region old = g.Clip;
                try
                {
                    g.SetClip(clip);
                    using (SolidBrush b = new SolidBrush(Theme.Accent))
                        g.FillRectangle(b, UiText.IsFa ? new Rectangle(Width - 3, 0, 3, Height) : new Rectangle(0, 0, 3, Height));
                }
                finally { g.Clip = old; }
            }
        }
        Color txc = selected ? Theme.Text : Theme.Text2;
        bool rtl = UiText.IsFa;
        int iconBox = 18;
        int iconX = rtl ? Width - 12 - iconBox : 12;
        int textX = 12;
        bool hasIcon = !string.IsNullOrEmpty(iconKind);
        if (hasIcon)
        {
            Color iconCol = selected ? Theme.AccentText : txc;
            Icons.Draw(g, iconKind, new RectangleF(iconX, (Height - iconBox) / 2f, iconBox, iconBox), iconCol, 1.8f);
            textX = rtl ? 12 : 12 + iconBox + 8;
        }
        Font f = selected ? Theme.BodyStrong(10f) : Theme.Body(10f); // cached, not owned
        using (SolidBrush b = new SolidBrush(txc))
        using (StringFormat sf = new StringFormat())
        {
            sf.LineAlignment = StringAlignment.Center;
            sf.Trimming = StringTrimming.EllipsisCharacter; sf.FormatFlags = StringFormatFlags.NoWrap;
            if (rtl)
            {
                sf.Alignment = StringAlignment.Far;
                sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
                g.DrawString(itemText, f, b, new RectangleF(6, 0, Width - textX - 6, Height), sf);
            }
            else
            {
                sf.Alignment = StringAlignment.Near;
                g.DrawString(itemText, f, b, new RectangleF(textX, 0, Width - textX - 6, Height), sf);
            }
        }
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

// Language pill: two own-language halves. FA mode: فارسی right, EN left.
// EN mode: EN left, فارسی right. Selected half = AccentWeak fill, Accent
// bold text; unselected = Text2 regular. Click half or Enter/Space toggles.
class LangSwitch : Control
{
    public event EventHandler LangChanged;
    bool focusedHalfFa; // keyboard focus side; init from IsFa on GotFocus

    public LangSwitch()
    {
        Size = new Size(92, 28);
        TabStop = true;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        GotFocus += delegate { focusedHalfFa = UiText.IsFa; Invalidate(); };
        LostFocus += delegate { Invalidate(); };
    }

    // Visual order fixed in both modes: left cell always EN, right cell always FA.
    // FaOnRight no longer used for hit mapping (was UiText.IsFa: inverted in EN mode).

    void SetFa(bool fa)
    {
        if (UiText.IsFa == fa) { Invalidate(); return; }
        UiText.IsFa = fa;
        focusedHalfFa = fa;
        Invalidate();
        EventHandler h = LangChanged;
        if (h != null) h(this, EventArgs.Empty);
    }

    void CellRects(out Rectangle left, out Rectangle right)
    {
        int hw = Width / 2;
        left = new Rectangle(1, 1, hw - 1, Height - 2);
        right = new Rectangle(hw, 1, Width - hw - 1, Height - 2);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (!Enabled) return;
        Focus();
        Rectangle left, right;
        CellRects(out left, out right);
        if (right.Contains(e.Location)) SetFa(true); // right cell always = FA
        else if (left.Contains(e.Location)) SetFa(false); // left cell always = EN
    }

    protected override bool IsInputKey(Keys keyData)
    {
        if (keyData == Keys.Space || keyData == Keys.Enter || keyData == Keys.Left || keyData == Keys.Right) return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Enabled) { base.OnKeyDown(e); return; }
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
        {
            // Left/right move the keyboard focus half (wrap toggle).
            focusedHalfFa = !focusedHalfFa;
            Invalidate();
            e.Handled = true;
            return;
        }
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
        {
            SetFa(focusedHalfFa);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color parentBg = Parent != null ? Parent.BackColor : Theme.Card;
        if (parentBg.A == 0) parentBg = Theme.Card;
        using (SolidBrush b = new SolidBrush(parentBg)) g.FillRectangle(b, ClientRectangle);
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        int rad = Height / 2;
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(r.X, r.Y, r.Width, r.Height, rad))
        {
            using (SolidBrush b = new SolidBrush(Theme.CardAlt)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Stroke)) g.DrawPath(pen, p);
        }
        Rectangle left, right;
        CellRects(out left, out right);
        // right cell = فارسی, left cell = EN (both modes)
        PaintCell(g, left, "EN", !UiText.IsFa, false);
        PaintCell(g, right, "فارسی", UiText.IsFa, true);
        if (Focused && Enabled)
        {
            Rectangle fr = UiText.IsFa || focusedHalfFa ? right : left;
            if (focusedHalfFa != UiText.IsFa) fr = focusedHalfFa ? right : left;
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(fr.X + 1, fr.Y + 1, fr.Width - 2, fr.Height - 2, Theme.RadSegCell))
            using (Pen pen = new Pen(Theme.Accent, 1.6f)) g.DrawPath(pen, p);
        }
    }

    void PaintCell(Graphics g, Rectangle cell, string text, bool sel, bool isFaHalf)
    {
        if (sel)
        {
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(cell.X, cell.Y, cell.Width, cell.Height, Theme.RadSegCell))
            using (SolidBrush b = new SolidBrush(Theme.AccentWeak)) g.FillPath(b, p);
            using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(cell.X, cell.Y, cell.Width, cell.Height, Theme.RadSegCell))
            using (Pen pen = new Pen(Theme.Accent)) g.DrawPath(pen, p);
        }
        Font f = sel ? Theme.BodyStrong(9.5f) : Theme.CaptionStrong(9f); // cached, not owned
        Color col = sel ? Theme.AccentText : Theme.Text2;
        using (SolidBrush b = new SolidBrush(col))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
            sf.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            if (isFaHalf) sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
            g.DrawString(text, f, b, cell, sf);
        }
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

class FluentTextBox : TextBox
{
    string placeholder = "";
    bool focused;
    bool syncing;
    bool placeholderShown;
    public string Placeholder
    {
        get { return placeholder; }
        set
        {
            placeholder = value ?? "";
            Font = Theme.Body(Font.Size);
            // Show immediately on first display (empty + unfocused), not only
            // after LostFocus. Keeps RealText == "" while shown.
            if (!focused && !syncing && placeholder.Length > 0 && Text.Trim().Length == 0)
                ShowPlaceholder();
            else if (placeholderShown && !syncing)
                ShowPlaceholder();
            Invalidate();
        }
    }
    void ShowPlaceholder()
    {
        if (syncing || placeholder.Length == 0) return;
        syncing = true;
        placeholderShown = true;
        Font = Theme.Body(Font.Size);
        Text = placeholder;
        syncing = false;
        ForeColor = Theme.Text2;
    }
    void HidePlaceholder()
    {
        if (syncing) return;
        syncing = true;
        Text = "";
        syncing = false;
        placeholderShown = false;
        ForeColor = Theme.Text;
    }
    public FluentTextBox()
    {
        BorderStyle = BorderStyle.None;
        BackColor = Theme.CardAlt;
        ForeColor = Theme.Text;
        Font = Theme.Body(10f);
        Height = 36;
        GotFocus += delegate
        {
            focused = true;
            if (!syncing && placeholderShown) HidePlaceholder();
            Invalidate();
        };
        LostFocus += delegate
        {
            focused = false;
            if (!syncing && !placeholderShown && Text.Trim().Length == 0 && Placeholder.Length > 0)
                ShowPlaceholder();
            Invalidate();
        };
        TextChanged += delegate { if (!syncing) { ForeColor = placeholderShown ? Theme.Text2 : Theme.Text; Font = Theme.Body(Font.Size); } };
    }
    public string RealText { get { return placeholderShown ? "" : Text; } }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(r.X, r.Y, r.Width, r.Height, Theme.RadInput))
        {
            // Erase the TextBox square corners outside the rounded path so
            // no square corner pixels remain. Erase color = what is BEHIND
            // the textbox: walk parents; FluentCard face is Theme.Card even
            // though its BackColor is Transparent; else first opaque
            // BackColor; fallback Theme.Card.
            Region oldClip = g.Clip;
            Region pathRegion = new Region(p);
            try
            {
                g.SetClip(pathRegion, System.Drawing.Drawing2D.CombineMode.Complement);
                        using (SolidBrush eb = new SolidBrush(CornerEraseColor())) g.FillRectangle(eb, ClientRectangle);
            }
            finally { g.Clip = oldClip; pathRegion.Dispose(); }
        }
        using (System.Drawing.Drawing2D.GraphicsPath p = Theme.RoundRect(r.X, r.Y, r.Width, r.Height, Theme.RadInput))
        using (Pen pen = new Pen(focused ? Theme.Accent : Theme.StrokeStrong, focused ? 2f : 1f)) g.DrawPath(pen, p);
    }
    Color CornerEraseColor()
    {
        for (Control c = Parent; c != null; c = c.Parent)
        {
            if (c is FluentCard) return Theme.Card;
            if (c.BackColor != Color.Transparent) return c.BackColor;
        }
        return Theme.Card;
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

// UI strings: FA (default) / EN selected by IsFa (settings "lang").
// Every string is single-language (never "FA · EN"); the vocabulary is
// fixed in docs/superpowers/specs/2026-12-15-windows-modern-shell-design.md.
static class UiText
{
    public static bool IsFa = true;

    public static string StatusFull(bool on, bool any, bool has)
    {
        if (IsFa)
        {
            if (!has) return "بدون شبکه";
            if (on) return "وصل";
            if (any) return "نیمه‌وصل";
            return "قطع";
        }
        if (!has) return "No network";
        if (on) return "Connected";
        if (any) return "Partial";
        return "Disconnected";
    }

    // Short status: same words as StatusFull (mini widget, tray).
    public static string StatusShort(bool on, bool any, bool has)
    {
        return StatusFull(on, any, has);
    }

    public static string HeroHeadline(bool on, bool any, bool has)
    {
        if (IsFa)
        {
            if (!has) return "آداپتور شبکه پیدا نشد";
            if (on) return "DNS فعال است";
            if (any) return "DNS نیمه‌فعال است";
            return "DNS غیرفعال است";
        }
        if (!has) return "No network adapter found";
        if (on) return "DNS is active";
        if (any) return "DNS is partially active";
        return "DNS is off";
    }

    public static string TurnOn { get { return IsFa ? "فعال کردن" : "Turn on"; } }
    public static string TurnOff { get { return IsFa ? "خاموش کردن" : "Turn off"; } }
    public static string OffHint { get { return IsFa ? "برای فعال شدن، روی «فعال کردن» بزنید" : "Press \"Turn on\" to activate DNS"; } }
    public static string Restore { get { return IsFa ? "بازگردانی DNS قبلی" : "Restore previous DNS"; } }
    public static string ReRegister { get { return IsFa ? "ثبت دوباره IP" : "Register IP again"; } }
    public static string TestConn { get { return IsFa ? "تست اتصال" : "Test connection"; } }
    public static string AddAccount { get { return IsFa ? "افزودن حساب" : "Add account"; } }
    public static string Cancel { get { return IsFa ? "انصراف" : "Cancel"; } }
    public static string Paste { get { return IsFa ? "چسباندن" : "Paste"; } }
    public static string AccountLink { get { return IsFa ? "لینک حساب" : "Account link"; } }
    public static string Accounts { get { return IsFa ? "حساب‌ها" : "Accounts"; } }
    public static string PublicIP { get { return IsFa ? "IP عمومی" : "Public IP"; } }
    public static string Download { get { return IsFa ? "دانلود" : "Download"; } }
    public static string Upload { get { return IsFa ? "آپلود" : "Upload"; } }
    public static string Latency { get { return IsFa ? "تأخیر" : "Latency"; } }
    public static string Server { get { return IsFa ? "سرور" : "Server"; } }
    public static string Traffic { get { return IsFa ? "نمای ترافیک" : "Traffic"; } }
    public static string Dashboard { get { return IsFa ? "داشبورد" : "Dashboard"; } }
    public static string Compact { get { return IsFa ? "فشرده" : "Compact"; } }
    public static string Mini { get { return IsFa ? "مینی" : "Mini"; } }
    public static string NoAccountYet { get { return IsFa ? "حسابی ثبت نشده" : "No account yet"; } }
    public static string ServerReplying { get { return IsFa ? "سرور پاسخ می‌دهد" : "Server is replying"; } }
    public static string ServerNoReply { get { return IsFa ? "سرور پاسخی نداد" : "Server did not reply"; } }
    public static string Tagline { get { return "BREAK THE LIMITS"; } }
    public static string AppTitle { get { return "Atlan Breaker"; } }
    public static string SettingsTitle { get { return IsFa ? "تنظیمات" : "Settings"; } }
    public static string Appearance { get { return IsFa ? "ظاهر" : "Appearance"; } }
    public static string ThemeAuto { get { return IsFa ? "خودکار" : "Auto"; } }
    public static string ThemeLight { get { return IsFa ? "روشن" : "Light"; } }
    public static string ThemeDark { get { return IsFa ? "تیره" : "Dark"; } }
    public static string ThemeOled { get { return "OLED"; } }
    public static string Startup { get { return IsFa ? "شروع برنامه" : "Startup"; } }
    public static string RememberWindow { get { return IsFa ? "حفظ مد پنجره" : "Remember window"; } }
    public static string VersionText { get { return "v2.2"; } }
    public static string Exit { get { return IsFa ? "خروج" : "Exit"; } }
    public static string ChartMax { get { return IsFa ? "بیشترین" : "max"; } }
    public static string NotFound { get { return IsFa ? "یافت نشد" : "not found"; } }
    public static string AccountRowLabel(int n) { return IsFa ? "حساب " + n : "Account " + n; }

    // --- administrator hint / gate ---
    public static string AdminHint { get { return IsFa ? "برای تغییر DNS دسترسی مدیر لازم است" : "Changing DNS requires administrator access"; } }
    public static string AdminAction { get { return IsFa ? "اجرای مجدد با دسترسی مدیر" : "Restart as administrator"; } }
    public static string AdminDialogTitle { get { return IsFa ? "دسترسی مدیر لازم است" : "Administrator access needed"; } }
    public static string AdminDialogBody { get { return IsFa ? "برای تغییر DNS ویندوز، برنامه باید با دسترسی مدیر اجرا شود." : "Changing Windows DNS requires administrator access."; } }
    public static string AdminDialogContinue { get { return IsFa ? "ادامه" : "Continue"; } }
    public static string AdminStatusOn { get { return IsFa ? "فعال" : "Enabled"; } }
    public static string AdminStatusOff { get { return IsFa ? "غیرفعال" : "Disabled"; } }
    public static string AdminRow { get { return IsFa ? "دسترسی مدیر" : "Administrator access"; } }
    public static string About { get { return IsFa ? "درباره" : "About"; } }

    // --- onboarding (first run) ---
    public static string WelcomeTitle { get { return IsFa ? "به Atlan Breaker خوش آمدید" : "Welcome to Atlan Breaker"; } }
    public static string WelcomeBody { get { return IsFa ? "برای شروع، حساب کاربری خود را اضافه کنید." : "Add your account to get started."; } }
    public static string AddAccountCta { get { return IsFa ? "افزودن حساب کاربری" : "Add account"; } }
    public static string Quit { get { return IsFa ? "خروج" : "Quit"; } }
    public static string ConnectTitle { get { return IsFa ? "حساب خود را وصل کنید" : "Connect your account"; } }
    public static string ConnectCaption { get { return IsFa ? "لینک حساب را از پنل بگیرید و اینجا بچسبانید." : "Copy your account link from the panel and paste it here."; } }
    public static string LinkPlaceholder { get { return IsFa ? "لینک پنل یا توکن" : "Panel link or token"; } }
    public static string VerifyContinue { get { return IsFa ? "بررسی و ورود" : "Verify and continue"; } }
    public static string Back { get { return IsFa ? "بازگشت" : "Back"; } }
    public static string Checking { get { return IsFa ? "در حال بررسی لینک…" : "Checking your link…"; } }
    public static string VerifiedOpening { get { return IsFa ? "حساب تأیید شد؛ در حال ورود…" : "Account verified. Opening…"; } }
    public static string ErrLinkInvalid { get { return IsFa ? "این لینک معتبر نیست. لینک پنل یا توکن را وارد کنید." : "This link isn't valid. Paste your panel link or token."; } }
    public static string ErrNoPublicIp { get { return IsFa ? "آدرس عمومی اینترنت پیدا نشد. اتصال را بررسی و دوباره تلاش کنید." : "Couldn't find your public IP. Check your connection and try again."; } }
    public static string ErrPanelRejected { get { return IsFa ? "پنل این لینک را نپذیرفت. درست بودن لینک را بررسی کنید." : "The panel didn't accept this link. Check that it's correct."; } }
    public static string Bullet1 { get { return IsFa ? "اتصال امن DNS" : "Secure DNS access"; } }
    public static string Bullet2 { get { return IsFa ? "مدیریت چند حساب" : "Multiple accounts"; } }
    public static string Bullet3 { get { return IsFa ? "تست واقعی اتصال" : "Real connection test"; } }

    // Maps a service-owned AccountLabel ("No account linked" / "Account N of M · token")
    // to single-language display text. FA drops the token fragment.
    public static string AccountLabelText(string label)
    {
        if (string.IsNullOrEmpty(label)) return label;
        if (!IsFa) return label;
        if (label == "No account linked") return "حسابی ثبت نشده";
        const string pfx = "Account ";
        const string mid = " of ";
        if (label.StartsWith(pfx, StringComparison.Ordinal))
        {
            int dotIx = label.IndexOf("  ·  ", StringComparison.Ordinal);
            int midIx = label.IndexOf(mid, StringComparison.Ordinal);
            if (midIx > pfx.Length && dotIx > midIx + mid.Length)
            {
                string n = label.Substring(pfx.Length, midIx - pfx.Length);
                string m = label.Substring(midIx + mid.Length, dotIx - midIx - mid.Length);
                return "حساب " + n + " از " + m;
            }
        }
        return "حسابی ثبت نشده";
    }

    // Line-based mapping: TestMsg is multi-line ("\r\n" chunks), each line maps on its
    // own prefix, lines are re-joined with '\n'. Unknown lines pass through unchanged.
    public static string MapServiceMessage(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return msg;
        if (!IsFa) return msg;
        string[] lines = msg.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++) lines[i] = MapLineFa(lines[i]);
        return string.Join("\n", lines);
    }

    static string MapLineFa(string line)
    {
        if (string.IsNullOrEmpty(line)) return line;
        // longest prefixes first so every branch stays reachable
        if (Prefix(line, "No account linked yet")) return "حسابی ثبت نشده";
        if (Prefix(line, "No account linked")) return "حسابی ثبت نشده";
        if (Prefix(line, "That account is already saved")) return "این حساب قبلاً ذخیره شده است";
        if (Prefix(line, "Account switched")) return "حساب عوض شد";
        if (Prefix(line, "Account removed")) return "حساب حذف شد";
        if (Prefix(line, "Account added")) return "حساب ذخیره شد";
        if (Prefix(line, "IP registration failed")) return "ثبت IP ناموفق بود؛ دوباره تلاش کنید";
        if (Prefix(line, "IP registered")) return "IP ثبت شد";
        if (Prefix(line, "Public IP not found")) return "آدرس عمومی پیدا نشد";
        if (Prefix(line, "Public IP:")) return "آدرس عمومی: " + line.Substring("Public IP:".Length).Trim();
        if (Prefix(line, "Panel register:")) return "ثبت در پنل: " + line.Substring("Panel register:".Length).Trim();
        if (Prefix(line, "DNS server ")) return "سرور DNS: " + line.Substring("DNS server ".Length);
        if (Prefix(line, "Result:")) return "نتیجه: " + line.Substring("Result:".Length).Trim();
        if (Prefix(line, "Link not recognized")) return "این لینک معتبر نیست";
        if (Prefix(line, "Administrator approval")) return "دسترسی مدیر داده نشد؛ DNS تغییر نکرد";
        if (Prefix(line, "DNS was not set")) return "DNS تنظیم نشد؛ دوباره تلاش کنید";
        return line;
    }

    static bool Prefix(string s, string p) { return s != null && s.StartsWith(p, StringComparison.Ordinal); }
}
