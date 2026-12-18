using System.Windows;
using AtlanBreaker.App.Services;
using Wpf.Ui.Controls;

namespace AtlanBreaker.App.Views
{
    // Explains why administrator access is needed before relaunching
    // elevated. OK = continue (caller calls AtlanCore.ElevateMe()),
    // Cancel = abort. Replaces the Stage 2 MessageBox gate.
    public partial class AdminGateWindow : FluentWindow
    {
        public AdminGateWindow()
        {
            InitializeComponent();
            TitleText.Text = UiText.AdminDialogTitle;
            BodyText.Text = UiText.AdminDialogBody;
            CancelText.Text = UiText.Cancel;
            OkText.Text = UiText.AdminDialogContinue;
        }

        void Ok_Click(object sender, RoutedEventArgs e) { DialogResult = true; }
        void Cancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; }
    }
}
