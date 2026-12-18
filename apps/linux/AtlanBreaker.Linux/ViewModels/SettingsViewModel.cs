using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using AtlanBreaker.Core;
using AtlanBreaker.Linux.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.Linux.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        readonly StateService svc;
        readonly Action<bool> autoConnectChanged;
        readonly Action queueAnnounceRefresh;
        string accountsSignature = "";
        bool suppressSelection;

        [ObservableProperty] ObservableCollection<string> accounts = new ObservableCollection<string>();
        [ObservableProperty] int selectedAccountIndex = -1;
        [ObservableProperty] string newLinkText = "";
        [ObservableProperty] bool autoConnect;
        [ObservableProperty] string testResultText = "";
        [ObservableProperty] string feedbackText = "";

        public string AccountsTitle { get { return LinuxStrings.AccountsTitle; } }
        public string PasteLinkHint { get { return LinuxStrings.PasteLinkHint; } }
        public string AddButtonText { get { return LinuxStrings.AddAccount; } }
        public string RemoveButtonText { get { return LinuxStrings.RemoveAccount; } }
        public string AutoConnectText { get { return LinuxStrings.AutoConnect; } }
        public string TestButtonText { get { return LinuxStrings.TestConnection; } }
        public string RefreshServiceButtonText { get { return LinuxStrings.RefreshService; } }

        public SettingsViewModel(StateService service, Action<bool> onAutoConnectChanged, Action onAnnounceRefresh)
        {
            svc = service;
            autoConnectChanged = onAutoConnectChanged;
            queueAnnounceRefresh = onAnnounceRefresh;
            AutoConnect = AtlanCore.GetStr(AtlanCore.LoadSettings(), "auto_connect", "0") == "1";
            UpdateFromState();
        }

        partial void OnAutoConnectChanged(bool value)
        {
            try
            {
                Dictionary<string, object> s = AtlanCore.LoadSettings();
                s["auto_connect"] = value ? "1" : "0";
                AtlanCore.SaveSettings(s);
            }
            catch { }
            if (autoConnectChanged != null) autoConnectChanged(value);
        }

        partial void OnSelectedAccountIndexChanged(int value)
        {
            if (suppressSelection || value < 0) return;
            if (svc.SwitchAccount(value))
            {
                UpdateFromState();
                if (queueAnnounceRefresh != null) queueAnnounceRefresh();
            }
        }

        public void RefreshTexts()
        {
            OnPropertyChanged(nameof(AccountsTitle));
            OnPropertyChanged(nameof(PasteLinkHint));
            OnPropertyChanged(nameof(AddButtonText));
            OnPropertyChanged(nameof(RemoveButtonText));
            OnPropertyChanged(nameof(AutoConnectText));
            OnPropertyChanged(nameof(TestButtonText));
            OnPropertyChanged(nameof(RefreshServiceButtonText));
            UpdateFromState();
        }

        public void UpdateFromState()
        {
            string sig = svc.Accounts.Count + ":" + svc.ActiveAccount + ":" + string.Join(",", svc.Accounts.ToArray());
            if (sig == accountsSignature) return;
            accountsSignature = sig;
            suppressSelection = true;
            Accounts.Clear();
            for (int i = 0; i < svc.Accounts.Count; i++)
                Accounts.Add((i == svc.ActiveAccount ? "● " : "") + AtlanCore.ShortToken(svc.Accounts[i]));
            SelectedAccountIndex = svc.ActiveAccount;
            suppressSelection = false;
        }

        [RelayCommand]
        void AddAccount()
        {
            string msg;
            bool ok = svc.AddAccountByLink(NewLinkText ?? "", out msg);
            FeedbackText = msg ?? "";
            if (ok)
            {
                NewLinkText = "";
                UpdateFromState();
                if (queueAnnounceRefresh != null) queueAnnounceRefresh();
            }
        }

        [RelayCommand]
        void RemoveAccount()
        {
            int idx = SelectedAccountIndex;
            if (idx < 0) return;
            if (svc.RemoveAccountAt(idx))
            {
                FeedbackText = LinuxStrings.IsFa ? "حساب حذف شد." : "Account removed.";
                UpdateFromState();
                if (queueAnnounceRefresh != null) queueAnnounceRefresh();
            }
        }

        [RelayCommand]
        void RefreshService()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { svc.RefreshServiceInfo(true); } catch { }
                svc.S.Raise();
                Dispatcher.UIThread.Post(delegate { UpdateFromState(); });
            });
        }

        [RelayCommand]
        void TestConnection()
        {
            TestResultText = LinuxStrings.TestConnection + "...";
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = svc.RunConnectionTest();
                string msg = svc.S.TestMsg ?? "";
                Dispatcher.UIThread.Post(delegate { TestResultText = msg; });
            });
        }
    }
}
