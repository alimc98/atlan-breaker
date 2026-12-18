using System.Windows;
using AtlanBreaker.App.ViewModels;
using Wpf.Ui.Controls;

namespace AtlanBreaker.App.Views
{
    public partial class MainWindow : FluentWindow
    {
        public MainWindow(ShellViewModel shell, DashboardViewModel dash, SettingsViewModel settings, ConnectionViewModel connection, LogViewModel log)
        {
            InitializeComponent();
            DataContext = shell;
            DashboardPage.DataContext = dash;
            SettingsPage.DataContext = settings;
            ConnectionPage.DataContext = connection;
            LogPage.DataContext = log;

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                // Close = hide to tray (mode switch shows it again); only a
                // real app exit (tray Exit) actually closes the window.
                App app = Application.Current as App;
                if (app == null || !app.IsExiting)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
        }
    }
}
