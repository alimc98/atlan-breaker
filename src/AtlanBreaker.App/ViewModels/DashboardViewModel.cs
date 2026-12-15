using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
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

        // Chart animation: displayed samples ease toward the sampled
        // targets on a 50ms timer instead of jumping every refresh.
        readonly List<double> dispDown = new List<double>();
        readonly List<double> dispUp = new List<double>();
        List<double> targetDown = new List<double>();
        List<double> targetUp = new List<double>();
        double dispMax = 0.01;
        double targetMax = 0.01;
        readonly DispatcherTimer chartTimer;

        public DashboardViewModel(CoreService coreService, LanguageService languageService)
        {
            core = coreService;
            core.StateChanged += Refresh;
            languageService.Changed += Refresh;
            chartTimer = new DispatcherTimer();
            chartTimer.Interval = TimeSpan.FromMilliseconds(50);
            chartTimer.Tick += delegate { TickChart(); };
            chartTimer.Start();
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
        [ObservableProperty] string chartDownFillPoints = "";
        [ObservableProperty] string chartUpFillPoints = "";
        [ObservableProperty] string serviceTitleText = "";
        [ObservableProperty] bool serviceVisible;
        [ObservableProperty] bool serviceUnknownVisible;
        [ObservableProperty] string serviceUnknownText = "";
        [ObservableProperty] string serviceVolumeCaption = "";
        [ObservableProperty] string serviceVolumeText = "";
        [ObservableProperty] string serviceVolumeSub = "";
        [ObservableProperty] double serviceVolumePct;
        [ObservableProperty] bool serviceVolumeBarVisible;
        [ObservableProperty] string serviceRequestsCaption = "";
        [ObservableProperty] string serviceRequestsText = "";
        [ObservableProperty] string serviceRequestsSub = "";
        [ObservableProperty] double serviceRequestsPct;
        [ObservableProperty] bool serviceRequestsBarVisible;
        [ObservableProperty] string serviceExpiryCaption = "";
        [ObservableProperty] string serviceExpiryText = "";
        [ObservableProperty] string serviceExpirySub = "";
        [ObservableProperty] Brush serviceExpiryBrush;
        [ObservableProperty] string serviceRefreshText = "";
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
            return Points(hist, w, h, max);
        }

        static string Points(List<double> hist, double w, double h, double max)
        {
            if (hist == null || hist.Count < 2) return "";
            if (max < 0.01) max = 0.01;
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

        static string FillPoints(string line, double w, double h)
        {
            if (string.IsNullOrEmpty(line)) return "";
            return line + " " + (w - 1).ToString("0.#") + "," + (h - 8).ToString("0.#")
                + " 0," + (h - 8).ToString("0.#");
        }

        void UpdateChartPoints()
        {
            ChartDownPoints = Points(dispDown, 464, 78, dispMax);
            ChartUpPoints = Points(dispUp, 464, 78, dispMax);
            ChartDownFillPoints = FillPoints(ChartDownPoints, 464, 78);
            ChartUpFillPoints = FillPoints(ChartUpPoints, 464, 78);
            OnPropertyChanged(nameof(ChartDownPoints));
            OnPropertyChanged(nameof(ChartUpPoints));
            OnPropertyChanged(nameof(ChartDownFillPoints));
            OnPropertyChanged(nameof(ChartUpFillPoints));
        }

        void SetChartTargets(List<double> down, List<double> up)
        {
            targetDown = down != null ? new List<double>(down) : new List<double>();
            targetUp = up != null ? new List<double>(up) : new List<double>();
            double mx = 0.01;
            foreach (double v in targetDown) if (v > mx) mx = v;
            foreach (double v in targetUp) if (v > mx) mx = v;
            targetMax = mx;
            if (dispDown.Count != targetDown.Count || dispUp.Count != targetUp.Count)
            {
                dispDown.Clear(); dispDown.AddRange(targetDown);
                dispUp.Clear(); dispUp.AddRange(targetUp);
                dispMax = targetMax;
            }
            UpdateChartPoints();
        }

        void TickChart()
        {
            bool moving = false;
            for (int i = 0; i < dispDown.Count && i < targetDown.Count; i++)
            {
                double d = targetDown[i] - dispDown[i];
                if (Math.Abs(d) > 0.005) { dispDown[i] += d * 0.22; moving = true; }
                else if (dispDown[i] != targetDown[i]) { dispDown[i] = targetDown[i]; moving = true; }
            }
            for (int i = 0; i < dispUp.Count && i < targetUp.Count; i++)
            {
                double d = targetUp[i] - dispUp[i];
                if (Math.Abs(d) > 0.005) { dispUp[i] += d * 0.22; moving = true; }
                else if (dispUp[i] != targetUp[i]) { dispUp[i] = targetUp[i]; moving = true; }
            }
            double dm = targetMax - dispMax;
            if (Math.Abs(dm) > 0.005) { dispMax += dm * 0.18; moving = true; }
            else if (dispMax != targetMax) { dispMax = targetMax; moving = true; }
            if (moving) UpdateChartPoints();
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
            SetChartTargets(s.HistDown, s.HistUp);
            double mx = 0;
            foreach (double v in s.HistDown) if (v > mx) mx = v;
            foreach (double v in s.HistUp) if (v > mx) mx = v;
            ChartMaxText = mx > 0 ? UiText.ChartMax + " " + mx.ToString("0.0") + " Mbps" : "";

            RefreshService(s);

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

        void RefreshService(AppState s)
        {
            ServiceTitleText = UiText.ServiceTitle;
            ServiceRefreshText = UiText.ReRegister;
            ServiceInfo si = s.ServiceInfo;
            bool has = si != null && si.HasData;
            ServiceVisible = has;
            ServiceUnknownVisible = !has;
            OnPropertyChanged(nameof(ServiceVisible));
            OnPropertyChanged(nameof(ServiceUnknownVisible));
            if (!has)
            {
                ServiceUnknownText = UiText.ServiceUnknown;
                ServiceVolumeCaption = UiText.ServiceVolumeLeft;
                ServiceRequestsCaption = UiText.ServiceRequestsLeft;
                ServiceExpiryCaption = UiText.ServiceExpiry;
                ServiceVolumeText = "-";
                ServiceRequestsText = "-";
                ServiceExpiryText = "-";
                ServiceVolumeSub = "";
                ServiceRequestsSub = "";
                ServiceExpirySub = "";
                ServiceVolumeBarVisible = false;
                ServiceRequestsBarVisible = false;
                ServiceExpiryBrush = Brush("ABText2");
                OnPropertyChanged(nameof(ServiceExpiryBrush));
                return;
            }

            ServiceVolumeCaption = UiText.ServiceVolumeLeft;
            if (si.VolumeLimited)
            {
                ServiceVolumeText = CoreService.FormatBytes(si.RemainingBytes);
                double pct = si.VolumeUsedPct >= 0 ? si.VolumeUsedPct
                    : (si.LimitBytes > 0 ? Math.Min(100.0, Math.Max(0.0, (si.LimitBytes - si.RemainingBytes) * 100.0 / si.LimitBytes)) : -1);
                ServiceVolumePct = pct >= 0 ? pct : 0;
                ServiceVolumeBarVisible = pct >= 0;
                string sub = "";
                if (si.LimitBytes > 0) sub = UiText.ServiceOfLimit("", CoreService.FormatBytes(si.LimitBytes));
                if (pct >= 0) sub += (sub.Length > 0 ? "  ·  " : "") + UiText.ServiceUsedPct((int)pct);
                if (si.HasDownUp) sub += (sub.Length > 0 ? "  ·  " : "") + UiText.ServiceDownUp(CoreService.FormatBytes(si.DownBytes), CoreService.FormatBytes(si.UpBytes));
                ServiceVolumeSub = sub;
            }
            else
            {
                ServiceVolumeText = UiText.ServiceUnlimited;
                ServiceVolumeBarVisible = false;
                ServiceVolumePct = 0;
                ServiceVolumeSub = si.HasDownUp
                    ? UiText.ServiceDownUp(CoreService.FormatBytes(si.DownBytes), CoreService.FormatBytes(si.UpBytes)) : "";
            }
            OnPropertyChanged(nameof(ServiceVolumePct));
            OnPropertyChanged(nameof(ServiceVolumeBarVisible));

            ServiceRequestsCaption = UiText.ServiceRequestsLeft;
            if (si.RequestsLimited)
            {
                ServiceRequestsText = si.HasReqToday ? UiText.ServiceTodayLeft(si.RemainingReqToday) : UiText.ServiceUnlimited;
                ServiceRequestsSub = si.HasReqToday
                    ? UiText.ServiceReqSub(si.UsedReqToday, si.DailyReqLimit)
                    : si.DailyReqLimit + " / day";
                ServiceRequestsPct = si.ReqUsedPct >= 0 ? si.ReqUsedPct : 0;
                ServiceRequestsBarVisible = si.ReqUsedPct >= 0;
            }
            else
            {
                ServiceRequestsText = si.HasReqToday ? UiText.ServiceReqToday(si.UsedReqToday) : UiText.ServiceUnlimited;
                ServiceRequestsSub = "";
                ServiceRequestsBarVisible = false;
                ServiceRequestsPct = 0;
            }
            OnPropertyChanged(nameof(ServiceRequestsPct));
            OnPropertyChanged(nameof(ServiceRequestsBarVisible));

            ServiceExpiryCaption = UiText.ServiceExpiry;
            ServiceExpiryText = !string.IsNullOrEmpty(si.ExpiresText) ? si.ExpiresText : UiText.ServiceNoExpiry;
            if (si.Blocked)
            {
                ServiceExpirySub = UiText.ServiceBlocked;
                ServiceExpiryBrush = Brush("ABErr");
            }
            else if (si.DaysLeft.HasValue && si.DaysLeft.Value < 0)
            {
                ServiceExpirySub = UiText.ServiceExpired;
                ServiceExpiryBrush = Brush("ABErr");
            }
            else if (si.DaysLeft.HasValue)
            {
                ServiceExpirySub = UiText.ServiceDaysLeft(si.DaysLeft.Value) + "  ·  " + UiText.ServiceActive;
                ServiceExpiryBrush = si.DaysLeft.Value <= 7 ? Brush("ABWarn") : Brush("ABOk");
            }
            else
            {
                ServiceExpirySub = UiText.ServiceActive;
                ServiceExpiryBrush = Brush("ABOk");
            }
            OnPropertyChanged(nameof(ServiceExpiryBrush));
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
        void RefreshService() { core.RefreshService(); }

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
