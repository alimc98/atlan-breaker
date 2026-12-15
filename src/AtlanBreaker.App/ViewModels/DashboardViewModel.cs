using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using AtlanBreaker.App.Services;
using AtlanBreaker.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.App.ViewModels
{
    public partial class AccountRowVm : ObservableObject
    {
        [ObservableProperty] string label = "";
        [ObservableProperty] string sub = "";
        [ObservableProperty] bool selected;
        [ObservableProperty] string initial = "A";
    }

    public partial class DashboardViewModel : ObservableObject
    {
        readonly CoreService core;
        string accountsSignature = "";

        public DashboardViewModel(CoreService coreService, LanguageService languageService)
        {
            core = coreService;
            core.StateChanged += Refresh;
            languageService.Changed += Refresh;
            Refresh();
        }

        // Set by App composition: shows the add-account dialog, true on OK.
        public Func<bool> ShowAddAccountDialog { get; set; }

        [ObservableProperty] string headline = "";
        [ObservableProperty] string heroSubText = "";
        [ObservableProperty] bool heroSubVisible;
        [ObservableProperty] bool adminRowVisible;
        [ObservableProperty] string adminHintText = "";
        [ObservableProperty] string adminActionText = "";
        [ObservableProperty] string powerButtonText = "";
        [ObservableProperty] bool powerIsOn;
        [ObservableProperty] Brush powerDiscBrush;
        [ObservableProperty] Brush powerDiscForeground;
        [ObservableProperty] double haloOpacity;
        [ObservableProperty] bool actionsEnabled = true;
        [ObservableProperty] string publicIpCaption = "";
        [ObservableProperty] string publicIpText = "";
        [ObservableProperty] string regText = "";
        [ObservableProperty] string restoreText = "";
        [ObservableProperty] string reRegisterText = "";
        [ObservableProperty] string trafficTitle = "";
        [ObservableProperty] string legendDownText = "";
        [ObservableProperty] string legendUpText = "";
        [ObservableProperty] string chartMaxText = "";
        [ObservableProperty] string chartDownPoints = "";
        [ObservableProperty] string chartUpPoints = "";
        [ObservableProperty] string downCaption = "";
        [ObservableProperty] string upCaption = "";
        [ObservableProperty] string pingCaption = "";
        [ObservableProperty] string downText = "-";
        [ObservableProperty] string upText = "-";
        [ObservableProperty] string pingText = "-";
        [ObservableProperty] string serverTitle = "";
        [ObservableProperty] string serverHostText = "";
        [ObservableProperty] string serverIpText = "";
        [ObservableProperty] string serverPingText = "";
        [ObservableProperty] string serverStateText = "";
        [ObservableProperty] Brush serverStateBrush;
        [ObservableProperty] bool serverBarVisible;
        [ObservableProperty] double serverBarFraction;
        [ObservableProperty] double serverBarPercent;
        [ObservableProperty] string serverDetailText = "";
        [ObservableProperty] string accountsTitle = "";
        [ObservableProperty] string accountLabelText = "";
        [ObservableProperty] string addAccountText = "";
        [ObservableProperty] string testConnectionText = "";
        [ObservableProperty] bool isTesting;

        public ObservableCollection<AccountRowVm> Accounts { get; } = new ObservableCollection<AccountRowVm>();

        static Brush Brush(string key)
        {
            object v = Application.Current.TryFindResource(key);
            return v as Brush;
        }

        static string Points(List<double> hist, double w, double h)
        {
            if (hist == null || hist.Count < 2) return "";
            double max = 0.01;
            foreach (double v in hist) if (v > max) max = v;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < hist.Count; i++)
            {
                double x = (w - 1) * i / (hist.Count - 1);
                double y = h - 8 - (hist[i] / max) * (h - 18);
                if (i > 0) sb.Append(' ');
                sb.Append(x.ToString("0.#")).Append(',').Append(y.ToString("0.#"));
            }
            return sb.ToString();
        }

        void Refresh()
        {
            AppState s = core.S;

            Headline = UiText.HeroHeadline(s.IsOn, s.AnyOn, s.HasAdapters);
            AdminRowVisible = !s.Elevated;
            HeroSubVisible = s.Elevated;
            HeroSubText = s.IsOn || s.AnyOn
                ? s.DurationText + "  ·  " + CoreService.FormatBytes(s.SessionBytes)
                : UiText.OffHint;
            AdminHintText = UiText.AdminHint;
            AdminActionText = UiText.AdminAction;
            PowerButtonText = s.IsOn ? UiText.TurnOff : UiText.TurnOn;
            PowerIsOn = s.IsOn;
            PowerDiscBrush = Brush(s.IsOn ? "ABAccent" : "ABCardAlt");
            PowerDiscForeground = Brush(s.IsOn ? "ABOnAccent" : "ABText2");
            HaloOpacity = s.IsOn ? 0.2 : 0.0;
            OnPropertyChanged(nameof(PowerDiscBrush));
            OnPropertyChanged(nameof(PowerDiscForeground));
            OnPropertyChanged(nameof(HaloOpacity));
            ActionsEnabled = !core.IsBusy;
            OnPropertyChanged(nameof(ActionsEnabled));

            PublicIpCaption = UiText.PublicIP;
            PublicIpText = s.PublicIP ?? UiText.NotFound;
            RegText = UiText.MapServiceMessage(s.RegMsg);
            RestoreText = UiText.Restore;
            ReRegisterText = UiText.ReRegister;

            DownCaption = UiText.Download;
            UpCaption = UiText.Upload;
            PingCaption = UiText.Latency;
            DownText = s.DownMbps < 0 ? "-" : s.DownMbps.ToString("0.0") + " Mbps";
            UpText = s.UpMbps < 0 ? "-" : s.UpMbps.ToString("0.0") + " Mbps";
            PingText = s.Ping < 0 ? "-" : s.Ping + " ms";
            IsTesting = core.IsTesting;
            OnPropertyChanged(nameof(IsTesting));

            TrafficTitle = UiText.Traffic;
            LegendDownText = UiText.Download;
            LegendUpText = UiText.Upload;
            ChartDownPoints = Points(s.HistDown, 464, 78);
            ChartUpPoints = Points(s.HistUp, 464, 78);
            double mx = 0;
            foreach (double v in s.HistDown) if (v > mx) mx = v;
            foreach (double v in s.HistUp) if (v > mx) mx = v;
            ChartMaxText = mx > 0 ? UiText.ChartMax + " " + mx.ToString("0.0") + " Mbps" : "";
            OnPropertyChanged(nameof(ChartDownPoints));
            OnPropertyChanged(nameof(ChartUpPoints));

            ServerTitle = UiText.Server;
            ServerHostText = AtlanCore.DnsHost;
            ServerIpText = AtlanCore.ServerIP;
            ServerPingText = s.Ping < 0 ? UiText.NotFound : s.Ping + " ms";
            ServerStateText = s.Ping < 0 ? UiText.ServerNoReply : UiText.ServerReplying;
            ServerStateBrush = Brush(s.Ping < 0 ? "ABErr" : "ABOk");
            ServerBarVisible = s.Ping >= 0;
            ServerBarFraction = s.Ping >= 0 ? 1.0 : 0.0;
            ServerBarPercent = s.Ping >= 0 ? 100.0 : 0.0;
            OnPropertyChanged(nameof(ServerBarFraction));
            OnPropertyChanged(nameof(ServerBarPercent));
            ServerDetailText = s.Detail;
            OnPropertyChanged(nameof(ServerStateBrush));

            AccountsTitle = UiText.Accounts;
            AccountLabelText = UiText.AccountLabelText(s.AccountLabel);
            AddAccountText = UiText.AddAccount;
            TestConnectionText = UiText.TestConn;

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

        static Window Owner() { return Application.Current.MainWindow; }

        [RelayCommand(CanExecute = nameof(CanAct))]
        void TogglePower() { core.TogglePower(Owner()); }

        bool CanAct() { return !core.IsBusy; }

        partial void OnActionsEnabledChanged(bool value) { TogglePowerCommand.NotifyCanExecuteChanged(); }

        [RelayCommand]
        void RestoreDns() { core.RestoreDns(Owner()); }

        [RelayCommand]
        void ReRegister() { core.ClearFeedback(); core.QueueRefresh(true); }

        [RelayCommand]
        void TestConnection() { core.RunTest(); }

        [RelayCommand]
        void Elevate() { core.TryElevate(Owner()); }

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
    }

    // Pick/Delete commands are created per-row in Refresh; declared here
    // via partial members on AccountRowVm.
    public partial class AccountRowVm
    {
        public IRelayCommand PickCommand { get; set; }
        public IRelayCommand DeleteCommand { get; set; }
    }
}
