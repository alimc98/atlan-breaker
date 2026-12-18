using System.Windows.Input;
using AtlanBreaker.App.ViewModels;
using Wpf.Ui.Controls;

namespace AtlanBreaker.App.Views
{
    public partial class AddAccountWindow : FluentWindow
    {
        public AddAccountWindow(AddAccountViewModel vm)
        {
            InitializeComponent();
            DataContext = vm;
            vm.CloseRequested += delegate(bool ok) { DialogResult = ok; };
            // Enter = test the link (mirrors the WinForms dialog behavior).
            InputBindings.Add(new KeyBinding(vm.TestCommand, Key.Enter, ModifierKeys.None));
        }
    }
}
