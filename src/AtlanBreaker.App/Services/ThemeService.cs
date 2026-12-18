using System;
using System.Collections.Generic;
using System.Windows;
using AtlanBreaker.Core;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace AtlanBreaker.App.Services
{
    public enum AppThemeMode { Auto, Light, Dark, Oled }

    // Theme modes auto/light/dark/oled (SettingsStore key "theme"),
    // applied live: WPF-UI application theme (Light/Dark) + Atlan custom
    // brush dictionary (Light/Dark/Oled). OLED = WPF-UI Dark + true-black
    // custom brushes. Backdrop: Mica (Windows 11; WPF-UI falls back on
    // Windows 10).
    public class ThemeService
    {
        readonly SettingsStore settings;
        ResourceDictionary customDict;

        public AppThemeMode Mode { get; private set; }
        public bool IsDark { get; private set; }
        public bool IsOled { get { return Mode == AppThemeMode.Oled; } }

        public event Action Changed;

        public ThemeService(SettingsStore settingsStore)
        {
            settings = settingsStore;
            Mode = ParseModeKey(settings.GetStr("theme", "auto"));
        }

        public static AppThemeMode ParseModeKey(string key)
        {
            if (string.Equals(key, "light", StringComparison.OrdinalIgnoreCase)) return AppThemeMode.Light;
            if (string.Equals(key, "dark", StringComparison.OrdinalIgnoreCase)) return AppThemeMode.Dark;
            if (string.Equals(key, "oled", StringComparison.OrdinalIgnoreCase)) return AppThemeMode.Oled;
            return AppThemeMode.Auto;
        }

        public static string ModeKey(AppThemeMode mode)
        {
            if (mode == AppThemeMode.Light) return "light";
            if (mode == AppThemeMode.Dark) return "dark";
            if (mode == AppThemeMode.Oled) return "oled";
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

        public void Apply(AppThemeMode mode)
        {
            Mode = mode;
            IsDark = mode == AppThemeMode.Dark || mode == AppThemeMode.Oled
                || (mode == AppThemeMode.Auto && RegistryDark());

            ApplicationThemeManager.Apply(IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light,
                WindowBackdropType.Mica, true);

            try
            {
                ApplicationAccentColorManager.Apply(
                    System.Windows.Media.Color.FromRgb(0x0E, 0x74, 0x90),
                    IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light, true);
            }
            catch { }

            string dictName = mode == AppThemeMode.Oled ? "Oled.xaml" : (IsDark ? "Dark.xaml" : "Light.xaml");
            ResourceDictionary dict = new ResourceDictionary
            {
                Source = new Uri("Themes/" + dictName, UriKind.Relative)
            };
            Application.Current.Resources.MergedDictionaries.Remove(customDict);
            customDict = dict;
            Application.Current.Resources.MergedDictionaries.Add(customDict);

            if (Changed != null) Changed();
        }

        // Persist + apply (mirrors CompactForm.ToggleThemeTo).
        public void SetMode(AppThemeMode mode)
        {
            settings.Set("theme", ModeKey(mode));
            Apply(mode);
            settings.Save();
            if (Changed != null) Changed();
        }
    }
}
