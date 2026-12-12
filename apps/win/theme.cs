using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// Fluent Theme tokens for Atlan Breaker (Windows).
// Presentation only: palette + fonts. No service logic lives here.
// Mode is resolved once at startup from HKCU AppsUseLightTheme
// (1 = light, 0 = dark); any failure falls back to dark. A static
// constructor applies the dark palette so tokens are valid before
// Load() runs; Load() re-applies the palette by registry value.

static class Theme
{
    public static bool IsDark = true;

    // Dark palette applied eagerly so tokens are valid before Load()
    // runs (and if Load() is never called). Load() re-applies by registry.
    static Theme()
    {
        Apply(true);
    }

    // ---- active palette (swapped atomically by Load) ----
    public static Color Bg, Card, CardAlt, CardAlt2, Stroke, StrokeStrong;
    public static Color Text, Text2, Accent, AccentHover, OnAccent;
    public static Color Ok, OkWeak, Warn, WarnWeak, Err, ErrWeak, Info, Bar;
    // Extra series/UI tokens shared by painters + controls (Task 2+).
    public static Color Violet, AccentWeak;

    // ---- shape / spacing (Fluent) ----
    public const int RadCard = 8;
    public const int RadBtn = 4;
    public const int RadInput = 4;
    public const int RadChip = 999; // pill
    public const int SpacingXs = 4;
    public const int SpacingSm = 8;
    public const int SpacingMd = 12;
    public const int SpacingLg = 16;
    public const int SpacingXl = 20;
    public const int SpacingXxl = 24;
    public const int CardPadding = 16;
    public const int Gap = 12;

    static FontFamily _fontFa;
    static bool _fontFaTried;
    // Retained for process lifetime: Families[0] stays valid only while
    // its owning PrivateFontCollection is alive (never disposed).
    static PrivateFontCollection _fontPfc;
    static readonly object _fontLock = new object();
    static FontFamily _fontLatin;

    public static void Load()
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
        IsDark = dark;
        Apply(dark);
    }

    static void Apply(bool dark)
    {
        if (dark)
        {
            Bg = C("#202020");
            Card = C("#2B2B2B");      // Fluent Layer
            CardAlt = C("#323232");
            CardAlt2 = C("#3B3B3B");
            Stroke = Color.FromArgb(23, 255, 255, 255);
            StrokeStrong = Color.FromArgb(46, 255, 255, 255);
            Text = C("#FFFFFF");
            Text2 = C("#A3A3A3");
            Accent = C("#2563EB");
            AccentHover = C("#1D4ED8");
            OnAccent = C("#FFFFFF");
            Ok = C("#6CCB5F");
            OkWeak = Color.FromArgb(41, 108, 203, 95); // rgba(108,203,95,.16)
            Warn = C("#F7B500");
            WarnWeak = Color.FromArgb(38, 247, 181, 0); // rgba(247,181,0,.15)
            Err = C("#FF99A4");
            ErrWeak = C("#44272A");
            Info = C("#60A5FA");
            Bar = C("#3B3B3B");
            Violet = C("#9A6BF5");
            AccentWeak = Color.FromArgb(38, 37, 99, 235); // rgba(37,99,235,.15)
        }
        else
        {
            Bg = C("#F3F3F3");
            Card = C("#FFFFFF");
            CardAlt = C("#F9F9F9");
            CardAlt2 = C("#EFEFEF");
            Stroke = Color.FromArgb(20, 0, 0, 0);
            StrokeStrong = Color.FromArgb(38, 0, 0, 0);
            Text = C("#1B1B1B");
            Text2 = C("#5D5D5D");
            Accent = C("#2563EB");
            AccentHover = C("#1D4ED8");
            OnAccent = C("#FFFFFF");
            Ok = C("#107C10");
            OkWeak = C("#E6F4EA");
            Warn = C("#9D5D00");
            WarnWeak = C("#FFF4CE");
            Err = C("#C50F1F");
            ErrWeak = C("#FDE7E9");
            Info = C("#2563EB");
            Bar = C("#E6E6E6");
            Violet = C("#9A6BF5");
            AccentWeak = C("#E8EFFD");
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

    // ---- fonts ----

    static FontFamily LatinFamily()
    {
        // "Segoe UI Variable Text" ships with Win11; older Windows falls
        // back to plain Segoe UI. Resolved once here and cached in
        // _fontLatin for the process lifetime (never disposed).
        if (_fontLatin != null) return _fontLatin;
        lock (_fontLock)
        {
            if (_fontLatin != null) return _fontLatin;
            FontFamily resolved = null;
            try
            {
                FontFamily f = new FontFamily("Segoe UI Variable Text");
                using (Font probe = new Font(f, 9f)) { GC.KeepAlive(probe); }
                resolved = f;
            }
            catch
            {
                if (resolved != null) resolved.Dispose();
                try { resolved = new FontFamily("Segoe UI"); }
                catch { resolved = FontFamily.GenericSansSerif; }
            }
            _fontLatin = resolved;
            return _fontLatin;
        }
    }

    // Latin/UI font: Segoe UI Variable Text -> Segoe UI.
    public static Font Font(float size, FontStyle style)
    {
        return new Font(LatinFamily(), size, style, GraphicsUnit.Point);
    }

    // Persian font: embedded/side-by-side Vazirmatn when available,
    // otherwise the same Latin fallback chain as Font().
    public static Font FontFa(float size, FontStyle style)
    {
        FontFamily ff = FaFamily();
        if (ff != null) return new Font(ff, size, style, GraphicsUnit.Point);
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
}
