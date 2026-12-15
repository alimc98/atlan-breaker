using AtlanBreaker.App.ViewModels;
using Wpf.Ui.Controls;

namespace AtlanBreaker.App.Views
{
    public partial class MainWindow : FluentWindow
    {
        public MainWindow(ShellViewModel shell, DashboardViewModel dash, SettingsViewModel settings)
        {
            InitializeComponent();
            DataContext = shell;
            DashboardPage.DataContext = dash;
            SettingsPage.DataContext = settings;
        }
    }
}
