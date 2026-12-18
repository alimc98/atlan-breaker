using System;
using System.Windows;
using System.Windows.Input;
using AtlanBreaker.App.Services;
using AtlanBreaker.App.ViewModels;

namespace AtlanBreaker.App.Views
{
    public partial class MiniWindow : Window
    {
        readonly SettingsStore settings;

        public MiniWindow(MiniViewModel vm, SettingsStore settingsStore)
        {
            settings = settingsStore;
            InitializeComponent();
            DataContext = vm;

            int sx = settings.GetInt("mini_x", -1);
            int sy = settings.GetInt("mini_y", -1);
            if (sx >= 0 && sy >= 0)
            {
                Rect wa = SystemParameters.WorkArea;
                sx = (int)Math.Max(wa.Left, Math.Min(sx, Math.Max(wa.Left, wa.Right - Width)));
                sy = (int)Math.Max(wa.Top, Math.Min(sy, Math.Max(wa.Top, wa.Bottom - Height)));
                Left = sx;
                Top = sy;
            }
            else
            {
                Rect wa = SystemParameters.WorkArea;
                Left = wa.Right - Width - 16;
                Top = wa.Bottom - Height - 16;
            }

            // Drag by background areas (mirrors Mini_DragDown).
            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Left || e.ClickCount != 1) return;
                DependencyObject src = e.Source as DependencyObject;
                while (src != null)
                {
                    if (src is System.Windows.Controls.Button) return;
                    src = System.Windows.Media.VisualTreeHelper.GetParent(src);
                }
                try { DragMove(); } catch { }
            };
        }

        void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            SavePos();
            Hide();
        }

        public void SavePos()
        {
            try
            {
                settings.Set("mini_x", (int)Left);
                settings.Set("mini_y", (int)Top);
                settings.Save();
            }
            catch { }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Mini never exits the app; hide instead (tray/shell reopen).
            // Only a real app exit (tray Exit) actually closes it.
            App app = Application.Current as App;
            if (app != null && app.IsExiting) return;
            e.Cancel = true;
            SavePos();
            Hide();
        }
    }
}
