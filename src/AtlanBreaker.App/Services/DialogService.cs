using System;
using System.Windows;
using AtlanBreaker.App.Views;
using Wpf.Ui.Controls;

namespace AtlanBreaker.App.Services
{
    // UI dialogs needed by CoreService. The admin gate is the dedicated
    // AdminGateWindow (same contract as the WinForms AdminGateDialog).
    public interface IDialogService
    {
        // True when the user accepts elevation (relaunch as admin).
        bool ConfirmAdminGate(Window owner);
        void ShowMessage(Window owner, string title, string text);
    }

    public class DialogService : IDialogService
    {
        public bool ConfirmAdminGate(Window owner)
        {
            var gate = new AdminGateWindow();
            if (owner != null && owner.IsVisible) gate.Owner = owner;
            return gate.ShowDialog() == true;
        }

        public void ShowMessage(Window owner, string title, string text)
        {
            System.Windows.MessageBox.Show(owner, text, title, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        }
    }
}
