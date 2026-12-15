using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using AtlanBreaker.App.Services;
using AtlanBreaker.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.App.ViewModels
{
    // Compact (404x680) view model: mirrors the WinForms CompactForm host
    // (chip, power disc, headline, admin block, IP row, stats, accounts,
    // notice bar, Dashboard/Mini footer).
    public partial class CompactViewModel : ObservableObject
    {
        readonly CoreService core;
        readonly ThemeService theme;
        string accountsSignature = "";

        public CompactViewModel(CoreService coreService, ThemeService themeService, LanguageService languageService)
        {
            core = coreService;
            theme = themeService;
            core.StateChanged += Refresh;
            core.Tick += delegate { TimerText = core.S.DurationText; };
            theme.Changed += Refresh;
            languageService.Changed += Refresh;
            Refresh();
        }

        public Func<bool> ShowAddAccountDialog { get; set; }
        public event Action DashboardRequested;
        public event Action MiniRequested;
        public event Action SettingsRequested;

        [ObservableProperty] string appTitleText = "";
        [ObservableProperty] string hostText = "";
        [ObservableProperty] string chipText = "";
        [ObservableProperty] Brush chipDotBrush;
        [ObservableProperty] string timerText = "00:00:00";
        [ObservableProperty] bool powerIsOn;
        [ObservableProperty] Brush powerDiscBrush;
        [ObservableProperty] Brush powerDiscForeground;
        [ObservableProperty] double haloOpacity;
        [ObservableProperty] bool actionsEnabled = true;
        [ObservableProperty] string headline = "";
        [ObservableProperty] bool adminRowVisible;
        [ObservableProperty] string adminHintText = "";
        [ObservableProperty] string adminActionText = "";
        [ObservableProperty] string publicIpCaption = "";
        [ObservableProperty] string publicIpText = "";
        [ObservableProperty] string regText = "";
        [ObservableProperty] string downCaption = "";
        [ObservableProperty] string upCaption = "";
        [ObservableProperty] string pingCaption = "";
        [ObservableProperty] string downText = "-";
        [ObservableProperty] string upText = "-";
        [ObservableProperty] string pingText = "-";
        [ObservableProperty] string accountsTitle = "";
        [ObservableProperty] string accountLabelText = "";
        [ObservableProperty] string addAccountText = "";
        [ObservableProperty] string testConnectionText = "";
        [ObservableProperty] bool isTesting;
        [ObservableProperty] string noAccountText = "";
        [ObservableProperty] bool noticeVisible;
        [ObservableProperty] string noticeText = "";
        [ObservableProperty] bool noticeIsError;
        [ObservableProperty] string footerDashboardText = "";
        [ObservableProperty] string settingsTitleText = "";
        [ObservableProperty] string footerMiniText = "";
        [ObservableProperty] bool isSunSelected;
        [ObservableProperty] bool isMoonSelected;
        [ObservableProperty] bool logoOnDarkVisible;
        [ObservableProperty] string serviceSummaryText = "";
        [ObservableProperty] bool serviceVisible;

        public ObservableCollection<AccountRowVm> Accounts { get; } = new ObservableCollection<AccountRowVm>();

        static Brush Brush(string key)
        {
            object v = Application.Current.TryFindResource(key);
            return v as Brush;
        }

        void Refresh()
        {
            AppState s = core.S;

            AppTitleText = UiText.AppTitle;
            HostText = AtlanCore.ServerIP;
            ChipText = UiText.StatusFull(s.IsOn, s.AnyOn, s.HasAdapters);
            ChipDotBrush = Brush(!s.HasAdapters ? "ABErr" : (s.IsOn ? "ABOk" : (s.AnyOn ? "ABWarn" : "ABText2")));
            OnPropertyChanged(nameof(ChipDotBrush));
            TimerText = s.DurationText;
            PowerIsOn = s.IsOn;
            PowerDiscBrush = Brush(s.IsOn ? "ABAccent" : "ABCardAlt");
            PowerDiscForeground = Brush(s.IsOn ? "ABOnAccent" : "ABText2");
            HaloOpacity = s.IsOn ? 0.2 : 0.0;
            OnPropertyChanged(nameof(PowerIsOn));
            OnPropertyChanged(nameof(PowerDiscBrush));
            OnPropertyChanged(nameof(PowerDiscForeground));
            OnPropertyChanged(nameof(HaloOpacity));
            ActionsEnabled = !core.IsBusy;
            OnPropertyChanged(nameof(ActionsEnabled));

            Headline = UiText.HeroHeadline(s.IsOn, s.AnyOn, s.HasAdapters);
            AdminRowVisible = !s.Elevated;
            AdminHintText = UiText.AdminHint;
            AdminActionText = UiText.AdminAction;

            PublicIpCaption = UiText.PublicIP;
            PublicIpText = s.PublicIP ?? UiText.NotFound;
            RegText = UiText.MapServiceMessage(s.RegMsg);

            DownCaption = UiText.Download;
            UpCaption = UiText.Upload;
            PingCaption = UiText.Latency;
            DownText = s.DownMbps < 0 ? "-" : s.DownMbps.ToString("0.0") + " Mbps";
            UpText = s.UpMbps < 0 ? "-" : s.UpMbps.ToString("0.0") + " Mbps";
            PingText = s.Ping < 0 ? "-" : s.Ping + " ms";
            IsTesting = core.IsTesting;
            OnPropertyChanged(nameof(IsTesting));

            AccountsTitle = UiText.Accounts;
            AccountLabelText = UiText.AccountLabelText(s.AccountLabel);
            AddAccountText = UiText.AddAccount;
            TestConnectionText = UiText.TestConn;
            NoAccountText = UiText.NoAccountYet;

            bool has = core.HasNotice;
            NoticeVisible = has;
            NoticeText = has ? core.NoticeMessage : "";
            NoticeIsError = core.NoticeKind == "err";
            OnPropertyChanged(nameof(NoticeIsError));

            RefreshServiceSummary(s);
            SettingsTitleText = UiText.SettingsTitle;
            FooterDashboardText = UiText.Dashboard;
            FooterMiniText = UiText.Mini;
            IsSunSelected = !theme.IsDark;
            IsMoonSelected = theme.IsDark;
            LogoOnDarkVisible = theme.IsDark;
            OnPropertyChanged(nameof(IsSunSelected));
            OnPropertyChanged(nameof(IsMoonSelected));
            OnPropertyChanged(nameof(LogoOnDarkVisible));

            string sig = core.Service.Accounts.Count + ":" + core.Service.ActiveAccount + ":"
                + string.Join("|", core.Service.Accounts.ToArray());
            if (sig != accountsSignature)
            {
                accountsSignature = sig;
                Accounts.Clear();
                for (int i = 0; i < core.Service.Accounts.Count; i++)
                {
                    int idx = i;
                    AccountRowVm row = new AccountRowVm();
                    row.Label = UiText.AccountRowLabel(idx + 1);
                    row.Initial = row.Label.Length > 0 ? row.Label.Substring(0, 1).ToUpperInvariant() : "A";
                    row.Sub = AtlanCore.ShortToken(core.Service.Accounts[idx]);
                    row.Selected = idx == core.Service.ActiveAccount;
                    row.PickCommand = new RelayCommand(delegate { core.SwitchAccountFrom(idx); });
                    row.DeleteCommand = new RelayCommand(delegate { core.RemoveAccountFrom(idx); });
                    Accounts.Add(row);
                }
            }
            else
            {
                for (int i = 0; i < Accounts.Count; i++)
                {
                    Accounts[i].Label = UiText.AccountRowLabel(i + 1);
                    Accounts[i].Initial = Accounts[i].Label.Length > 0 ? Accounts[i].Label.Substring(0, 1).ToUpperInvariant() : "A";
                    Accounts[i].Selected = i == core.Service.ActiveAccount;
                }
            }
        }

        void RefreshServiceSummary(AppState s)
        {
            ServiceInfo si = s.ServiceInfo;
            bool has = si != null && si.HasData;
            ServiceVisible = has;
            OnPropertyChanged(nameof(ServiceVisible));
            if (!has) { ServiceSummaryText = ""; return; }
            string part1 = si.VolumeLimited
                ? UiText.ServiceVolumeLeft + ": " + CoreService.FormatBytes(si.RemainingBytes)
                : UiText.ServiceVolumeLeft + ": " + UiText.ServiceUnlimited;
            string part2 = si.RequestsLimited && si.HasReqToday
                ? UiText.ServiceTodayLeft(si.RemainingReqToday)
                : (si.HasReqToday ? UiText.ServiceReqToday(si.UsedReqToday) : UiText.ServiceRequestsLeft + ": " + UiText.ServiceUnlimited);
            string part3;
            if (si.Blocked) part3 = UiText.ServiceBlocked;
            else if (!string.IsNullOrEmpty(si.ExpiresText)) part3 = UiText.ServiceExpiry + " " + si.ExpiresText
                + (si.DaysLeft.HasValue ? " (" + (si.DaysLeft.Value < 0 ? UiText.ServiceExpired : UiText.ServiceDaysLeft(si.DaysLeft.Value)) + ")" : "");
            else part3 = UiText.ServiceExpiry + ": " + UiText.ServiceNoExpiry;
            ServiceSummaryText = UiText.FaDigits(UiText.ServiceTitle + "  ·  " + part1 + "  ·  " + part2 + "  ·  " + part3);
        }

        static Window Owner() { return Application.Current.MainWindow; }

        [RelayCommand]
        void TogglePower() { core.TogglePower(Owner()); }

        [RelayCommand]
        void Elevate() { core.TryElevate(Owner()); }

        [RelayCommand]
        void ReRegister() { core.ClearFeedback(); core.QueueRefresh(true); }

        [RelayCommand]
        void TestConnection() { core.RunTest(); }

        [RelayCommand]
        void AddAccount()
        {
            if (ShowAddAccountDialog != null && ShowAddAccountDialog())
            {
                core.ClearFeedback();
                core.SetFeedback(UiText.MapServiceMessage("Account added and selected."), "ok");
                core.QueueRefresh(true);
            }
        }

        [RelayCommand]
        void ShowDashboard() { if (DashboardRequested != null) DashboardRequested(); }

        [RelayCommand]
        void ShowMini() { if (MiniRequested != null) MiniRequested(); }

        [RelayCommand]
        void ShowSettings() { if (SettingsRequested != null) SettingsRequested(); }

        [RelayCommand]
        void SetThemeLight() { theme.SetMode(AppThemeMode.Light); }

        [RelayCommand]
        void SetThemeDark() { theme.SetMode(AppThemeMode.Dark); }

        [RelayCommand]
        void DismissNotice() { core.ClearFeedback(); }
    }
}
