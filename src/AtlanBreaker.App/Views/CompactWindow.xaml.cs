using System;
using System.Windows;
using AtlanBreaker.App.Services;
using AtlanBreaker.App.ViewModels;
using Wpf.Ui.Controls;

namespace AtlanBreaker.App.Views
{
    public partial class CompactWindow : FluentWindow
    {
        readonly SettingsStore settings;

        public CompactWindow(CompactViewModel vm, SettingsStore settingsStore)
        {
            settings = settingsStore;
            InitializeComponent();
            DataContext = vm;

            int sx = settings.GetInt("compact_x", -1);
            int sy = settings.GetInt("compact_y", -1);
            if (sx >= 0 && sy >= 0)
            {
                Rect wa = SystemParameters.WorkArea;
                sx = (int)Math.Max(wa.Left, Math.Min(sx, Math.Max(wa.Left, wa.Right - 404)));
                sy = (int)Math.Max(wa.Top, Math.Min(sy, Math.Max(wa.Top, wa.Bottom - 680)));
                Left = sx;
                Top = sy;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            StateChanged += delegate
            {
                if (WindowState == WindowState.Minimized)
                {
                    // Minimizing hides to tray (WinForms behavior); the
                    // shell nav / tray entries bring it back.
                    WindowState = WindowState.Normal;
                    Hide();
                }
            };

            Closing += delegate
            {
                try
                {
                    if (WindowState == WindowState.Normal)
                    {
                        settings.Set("compact_x", (int)Left);
                        settings.Set("compact_y", (int)Top);
                        settings.Save();
                    }
                }
                catch { }
            };
        }
    }
}
