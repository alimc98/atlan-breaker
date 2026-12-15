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
            core = new CoreService(dialogs);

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

            main.Show();
            lang.ApplyToWindows();
            core.Start();

            tray = new TrayService(core, lang,
                delegate { ShowCompact(); },
                delegate { shellVm.IsSettingsPage = false; mainWindow.Show(); mainWindow.Activate(); },
                delegate { ShowMini(); },
                delegate { shellVm.IsSettingsPage = true; mainWindow.Show(); mainWindow.Activate(); },
                delegate { if (tray != null) tray.Dispose(); Shutdown(); });

            // Start mode: explicit args win; otherwise honor last_mode
            // (unless start_last_mode is "0" -> always compact), exactly
            // like the WinForms host. Onboarding OK forces the dashboard.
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

            if (startMode == "compact")
            {
                ShowCompact();
                main.Hide();
            }
            else if (startMode == "mini")
            {
                ShowMini();
                main.Hide();
            }
        }

        void ShowMini()
        {
            if (miniWindow == null)
            {
                miniVm = new MiniViewModel(core, lang);
                miniVm.CompactRequested += delegate { ShowCompact(); };
                miniWindow = new MiniWindow(miniVm, settings);
                lang.ApplyToWindows();
            }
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
                compactVm.DashboardRequested += delegate
                {
                    shellVm.IsSettingsPage = false;
                    mainWindow.Show();
                    mainWindow.Activate();
                };
                compactVm.SettingsRequested += delegate
                {
                    shellVm.IsSettingsPage = true;
                    mainWindow.Show();
                    mainWindow.Activate();
                };
                compactVm.MiniRequested += delegate { ShowMini(); };
                compactWindow = new CompactWindow(compactVm, settings);
                lang.ApplyToWindows();
            }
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
