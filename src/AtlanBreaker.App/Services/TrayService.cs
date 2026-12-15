using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using AtlanBreaker.Core;
using Hardcodet.Wpf.TaskbarNotification;

namespace AtlanBreaker.App.Services
{
    // System tray icon + menu (mirrors the WinForms CompactForm tray):
    // Compact / Dashboard / Mini / Settings / Power toggle / Exit.
    // Double-click opens Compact. The app lifetime is owned by explicit
    // shutdown (ShutdownMode=OnExplicitShutdown) so hiding windows to
    // the tray never kills the process.
    public class TrayService
    {
        readonly TaskbarIcon tray;
        readonly MenuItem miToggle;
        readonly MenuItem miCompact;
        readonly MenuItem miDash;
        readonly MenuItem miMini;
        readonly MenuItem miSettings;
        readonly MenuItem miExit;
        readonly CoreService core;

        public TrayService(CoreService coreService, LanguageService languageService,
            Action showCompact, Action showDashboard, Action showMini, Action showSettings, Action exitApp)
        {
            core = coreService;

            var menu = new ContextMenu();
            miCompact = new MenuItem { Header = UiText.Compact };
            miCompact.Click += delegate { if (showCompact != null) showCompact(); };
            miDash = new MenuItem { Header = UiText.Dashboard };
            miDash.Click += delegate { if (showDashboard != null) showDashboard(); };
            miMini = new MenuItem { Header = UiText.Mini };
            miMini.Click += delegate { if (showMini != null) showMini(); };
            miSettings = new MenuItem { Header = UiText.SettingsTitle };
            miSettings.Click += delegate { if (showSettings != null) showSettings(); };
            miToggle = new MenuItem { Header = UiText.TurnOn };
            miToggle.Click += delegate { core.TogglePower(Application.Current.MainWindow); };
            miExit = new MenuItem { Header = UiText.Exit };
            miExit.Click += delegate { if (exitApp != null) exitApp(); };
            menu.Items.Add(miCompact);
            menu.Items.Add(miDash);
            menu.Items.Add(miMini);
            menu.Items.Add(miSettings);
            menu.Items.Add(miToggle);
            menu.Items.Add(new Separator());
            menu.Items.Add(miExit);

            tray = new TaskbarIcon();
            try
            {
                tray.IconSource = new BitmapImage(new Uri("pack://application:,,,/Assets/emblem-on-dark.png"));
            }
            catch { }
            tray.ToolTipText = "Atlan Breaker";
            tray.ContextMenu = menu;
            tray.MenuActivation = PopupActivationMode.RightClick;
            tray.TrayMouseDoubleClick += delegate { if (showCompact != null) showCompact(); };

            core.StateChanged += RefreshTexts;
            languageService.Changed += RefreshTexts;
            RefreshTexts();
        }

        void RefreshTexts()
        {
            AppState s = core.S;
            miCompact.Header = UiText.Compact;
            miDash.Header = UiText.Dashboard;
            miMini.Header = UiText.Mini;
            miSettings.Header = UiText.SettingsTitle;
            miToggle.Header = s.IsOn ? UiText.TurnOff : UiText.TurnOn;
            miExit.Header = UiText.Exit;
            tray.ToolTipText = "Atlan Breaker - " + UiText.StatusFull(s.IsOn, s.AnyOn, s.HasAdapters);
        }

        public void ShowBalloon(string title, string message)
        {
            try { tray.ShowBalloonTip(title, message, BalloonIcon.Info); }
            catch { }
        }

        public void Dispose()
        {
            try { tray.Dispose(); } catch { }
        }
    }
}
