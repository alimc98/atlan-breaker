using System;
using System.Threading.Tasks;
using System.Windows;
using AtlanBreaker.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.App.ViewModels
{
    public partial class AddAccountViewModel : ObservableObject
    {
        readonly CoreService core;
        string validatedToken;

        public AddAccountViewModel(CoreService coreService)
        {
            core = coreService;
            TitleText = UiText.AddAccount;
            LinkLabelText = UiText.AccountLink;
            PlaceholderText = UiText.LinkPlaceholder;
            PasteText = UiText.Paste;
            TestText = UiText.TestConn;
            AddText = UiText.AddAccount;
            CancelText = UiText.Cancel;
        }

        public event Action<bool> CloseRequested;

        [ObservableProperty] string titleText = "";
        [ObservableProperty] string linkLabelText = "";
        [ObservableProperty] string placeholderText = "";
        [ObservableProperty] string pasteText = "";
        [ObservableProperty] string testText = "";
        [ObservableProperty] string addText = "";
        [ObservableProperty] string cancelText = "";
        [ObservableProperty] string linkText = "";
        [ObservableProperty] string errorText = "";
        [ObservableProperty] bool errorVisible;
        [ObservableProperty] bool isTesting;
        [ObservableProperty] bool canAdd;

        partial void OnErrorTextChanged(string value)
        {
            ErrorVisible = !string.IsNullOrEmpty(value);
        }

        partial void OnLinkTextChanged(string value)
        {
            validatedToken = null;
            CanAdd = false;
            ErrorText = "";
            AddCommand.NotifyCanExecuteChanged();
        }

        partial void OnIsTestingChanged(bool value)
        {
            TestCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand]
        void Paste()
        {
            try
            {
                string t = Clipboard.GetText();
                if (!string.IsNullOrEmpty(t)) LinkText = t.Trim();
            }
            catch { }
        }

        [RelayCommand(CanExecute = nameof(CanTest))]
        async Task TestAsync()
        {
            IsTesting = true;
            ErrorText = "";
            string link = LinkText;
            string token = null;
            string err = null;
            await Task.Run(delegate { err = CoreService.ValidateLink(link, out token); });
            IsTesting = false;
            if (err == null)
            {
                validatedToken = token;
                CanAdd = true;
            }
            else
            {
                ErrorText = CoreService.LinkErrorText(err);
            }
            AddCommand.NotifyCanExecuteChanged();
        }

        bool CanTest() { return !IsTesting && !string.IsNullOrWhiteSpace(LinkText); }

        [RelayCommand(CanExecute = nameof(CanAddAccount))]
        void Add()
        {
            string msg;
            bool ok = core.AddAccountFrom(LinkText, out msg);
            if (ok)
            {
                if (CloseRequested != null) CloseRequested(true);
            }
            else
            {
                ErrorText = UiText.MapServiceMessage(msg ?? "");
            }
        }

        bool CanAddAccount() { return CanAdd && validatedToken != null; }

        [RelayCommand]
        void Cancel()
        {
            if (CloseRequested != null) CloseRequested(false);
        }
    }
}
