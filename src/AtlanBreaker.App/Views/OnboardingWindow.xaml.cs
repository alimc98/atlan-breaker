using System.Windows;
using System.Windows.Input;
using AtlanBreaker.App.ViewModels;
using Wpf.Ui.Controls;

namespace AtlanBreaker.App.Views
{
    // First-run gate: paste subscription link -> panel verify -> app.
    // DialogResult true only after a verified account is saved.
    public partial class OnboardingWindow : FluentWindow
    {
        readonly OnboardingViewModel vm;

        public OnboardingWindow(OnboardingViewModel viewModel)
        {
            vm = viewModel;
            InitializeComponent();
            DataContext = vm;
            vm.CloseRequested += delegate(bool ok) { DialogResult = ok; };

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape && !vm.IsChecking)
                {
                    DialogResult = false;
                    e.Handled = true;
                }
            };

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (vm.IsChecking) e.Cancel = true;
            };
        }
    }
}
