using System;
using System.Windows;
using AtlanBreaker.App.Services;
using AtlanBreaker.App.ViewModels;
using AtlanBreaker.App.Views;
using AtlanBreaker.Core;

namespace AtlanBreaker.App
{
    public partial class App : Application
    {
        SettingsStore settings;
        ThemeService theme;
        LanguageService lang;
        CoreService core;
        CompactWindow compactWindow;
        CompactViewModel compactVm;
        MiniWindow miniWindow;
        MiniViewModel miniVm;
        ShellViewModel shellVm;
        MainWindow mainWindow;
        TrayService tray;

        // True only while the tray Exit path shuts the app down. Windows
        // intercept Close -> Hide (to tray) unless this is set.
        public bool IsExiting { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Registered in code: a local converter type cannot be
            // instantiated from App.xaml during markup pass 1 (MC3074).
            Resources["Multiply"] = new Converters.MultiplyConverter();

            settings = new SettingsStore();
            theme = new ThemeService(settings);
            lang = new LanguageService(settings);
            var dialogs = new DialogService();
            core = new CoreService(dialogs, settings);

            theme.Apply(theme.Mode);

            bool elevated = false, miniArg = false, dashArg = false, compactArg = false;
            foreach (string a in e.Args)
            {
                if (a == "--elevated") elevated = true;
                if (a == "--mini") miniArg = true;
                if (a == "--dashboard") dashArg = true;
                if (a == "--compact") compactArg = true;
            }
            _ = elevated; // elevation is detected live by StateService refresh

            // First run (no saved account): onboarding gate. Cancel = exit.
            // OK always lands on the Dashboard page of the shell.
            bool forceDash = false;
            if (AtlanCore.LoadAccounts().Count == 0)
            {
                var obVm = new OnboardingViewModel(lang, theme);
                var ob = new OnboardingWindow(obVm);
                lang.ApplyToWindows();
                if (ob.ShowDialog() != true)
                {
                    Shutdown();
                    return;
                }
                forceDash = true;
            }

            var shell = new ShellViewModel(core, theme, lang);
            var dash = new DashboardViewModel(core, lang);
            var setv = new SettingsViewModel(core, theme, lang, settings);

            var main = new MainWindow(shell, dash, setv);
            MainWindow = main;
            shellVm = shell;
            mainWindow = main;

            Func<bool> showAdd = delegate
            {
                var vm = new AddAccountViewModel(core);
                var dlg = new AddAccountWindow(vm);
                return dlg.ShowDialog() == true;
            };
            dash.ShowAddAccountDialog = showAdd;

            // Stage 3: Compact + Mini windows (created lazily).
            shell.CompactRequested += delegate { ShowCompact(); };
            shell.MiniRequested += delegate { ShowMini(); };

            lang.Changed += delegate { lang.ApplyToWindows(); };

            core.Start();

            // Start mode: explicit args win; otherwise honor last_mode
            // (unless start_last_mode is "0" -> always compact), exactly
            // like the WinForms host. Onboarding OK forces the dashboard.
            // Exactly one mode window is visible at a time: opening a mode
            // hides the others (they stay alive in the tray).
            string startMode = "dashboard";
            if (forceDash || dashArg) startMode = "dashboard";
            else if (miniArg) startMode = "mini";
            else if (compactArg) startMode = "compact";
            else if (settings.GetStr("start_last_mode", "1") != "0")
            {
                string last = settings.GetStr("last_mode", "compact");
                if (last == "mini" || last == "dashboard" || last == "compact") startMode = last;
            }
            else startMode = "compact";

            if (startMode == "compact") ShowCompact();
            else if (startMode == "mini") ShowMini();
            else ShowDashboard(false);
            lang.ApplyToWindows();

            tray = new TrayService(core, lang,
                delegate { ShowCompact(); },
                delegate { ShowDashboard(false); },
                delegate { ShowMini(); },
                delegate { ShowDashboard(true); },
                delegate
                {
                    IsExiting = true;
                    if (tray != null) tray.Dispose();
                    Shutdown();
                });
        }

        void SaveMainPos()
        {
            try
            {
                if (mainWindow != null && mainWindow.WindowState == WindowState.Normal)
                {
                    settings.Set("dashboard_x", (int)mainWindow.Left);
                    settings.Set("dashboard_y", (int)mainWindow.Top);
                }
            }
            catch { }
        }

        void HideMain()
        {
            if (mainWindow != null && mainWindow.IsVisible) { SaveMainPos(); mainWindow.Hide(); }
        }

        void HideCompact()
        {
            if (compactWindow != null && compactWindow.IsVisible) { compactWindow.SavePosition(); compactWindow.Hide(); }
        }

        void HideMini()
        {
            if (miniWindow != null && miniWindow.IsVisible) { miniWindow.SavePos(); miniWindow.Hide(); }
        }

        void ShowDashboard(bool settingsPage)
        {
            if (mainWindow == null) return;
            HideCompact();
            HideMini();
            shellVm.IsSettingsPage = settingsPage;
            mainWindow.Show();
            mainWindow.Activate();
        }

        void ShowMini()
        {
            if (miniWindow == null)
            {
                miniVm = new MiniViewModel(core, lang, theme);
                miniVm.CompactRequested += delegate { ShowCompact(); };
                miniWindow = new MiniWindow(miniVm, settings);
                lang.ApplyToWindows();
            }
            HideMain();
            HideCompact();
            miniWindow.Show();
            miniWindow.Activate();
        }

        void ShowCompact()
        {
            if (compactWindow == null)
            {
                compactVm = new CompactViewModel(core, theme, lang);
                compactVm.ShowAddAccountDialog = delegate
                {
                    var vm = new AddAccountViewModel(core);
                    var dlg = new AddAccountWindow(vm);
                    return dlg.ShowDialog() == true;
                };
                compactVm.DashboardRequested += delegate { ShowDashboard(false); };
                compactVm.SettingsRequested += delegate { ShowDashboard(true); };
                compactVm.MiniRequested += delegate { ShowMini(); };
                compactWindow = new CompactWindow(compactVm, settings);
                lang.ApplyToWindows();
            }
            HideMain();
            HideMini();
            compactWindow.Show();
            compactWindow.Activate();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                if (MainWindow != null && MainWindow.WindowState == WindowState.Normal)
                {
                    settings.Set("dashboard_x", (int)MainWindow.Left);
                    settings.Set("dashboard_y", (int)MainWindow.Top);
                }
                string last = "dashboard";
                if (compactWindow != null && compactWindow.IsVisible) last = "compact";
                else if (miniWindow != null && miniWindow.IsVisible && (mainWindow == null || !mainWindow.IsVisible)) last = "mini";
                settings.Set("last_mode", last);
                settings.Save();
            }
            catch { }
            try { if (tray != null) tray.Dispose(); } catch { }
            base.OnExit(e);
        }
    }
}
