using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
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

        // Live scrolling chart: samples every 500ms (EMA-smoothed) from the
        // fast counter pair; between samples a 16ms frame timer pans left
        // by one sample spacing and Catmull-Rom smoothing keeps the curve
        // continuous. A new sample drops the oldest point and compensates
        // the offset in the same UI operation, so the pan never jumps.
        const int ChartCapacity = 122;
        const double ChartWidth = 464.0;
        const double ChartHeight = 78.0;
        const double ChartSpacing = ChartWidth / 120.0;
        const int SampleMs = 500;
        readonly List<double> chartDown = new List<double>();
        readonly List<double> chartUp = new List<double>();
        double chartDispMax = 0.1;
        readonly DispatcherTimer chartTimer;
        readonly DispatcherTimer frameTimer;
        bool sampling;
        long lastFrameTick;
        double smoothDown, smoothUp;
        bool smoothInit;

        public DashboardViewModel(CoreService coreService, LanguageService languageService)
        {
            core = coreService;
            core.StateChanged += Refresh;
            languageService.Changed += Refresh;
            chartTimer = new DispatcherTimer();
            chartTimer.Interval = TimeSpan.FromMilliseconds(SampleMs);
            chartTimer.Tick += delegate { QueueSample(); };
            chartTimer.Start();
            frameTimer = new DispatcherTimer();
            frameTimer.Interval = TimeSpan.FromMilliseconds(16);
            frameTimer.Tick += delegate { FrameTick(); };
            frameTimer.Start();
            lastFrameTick = Environment.TickCount64;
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
        [ObservableProperty] double chartOffset;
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

        static string Num(double v)
        {
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }

        static string SmoothPoints(List<double> hist, double max)
        {
            if (hist == null || hist.Count < 2) return "";
            if (max < 0.1) max = 0.1;
            StringBuilder sb = new StringBuilder();
            int n = hist.Count;
            for (int i = 0; i < n - 1; i++)
            {
                double p0 = hist[Math.Max(0, i - 1)];
                double p1 = hist[i];
                double p2 = hist[i + 1];
                double p3 = hist[Math.Min(n - 1, i + 2)];
                for (int s = 0; s < 4; s++)
                {
                    double t = s / 4.0;
                    double t2 = t * t, t3 = t2 * t;
                    double v = 0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3);
                    if (v < 0) v = 0;
                    double x = (i + t) * ChartSpacing;
                    double y = ChartHeight - 4 - (v / max) * (ChartHeight - 12);
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(Num(x)).Append(',').Append(Num(y));
                }
            }
            double lx = (n - 1) * ChartSpacing;
            double ly = ChartHeight - 4 - (Math.Max(0, hist[n - 1]) / max) * (ChartHeight - 12);
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(Num(lx)).Append(',').Append(Num(ly));
            return sb.ToString();
        }

        static string FillPoints(string line, int count)
        {
            if (string.IsNullOrEmpty(line) || count < 2) return "";
            double lastX = (count - 1) * ChartSpacing;
            return line + " " + Num(lastX) + "," + Num(ChartHeight) + " 0," + Num(ChartHeight);
        }

        void UpdateChartPoints()
        {
            ChartDownPoints = SmoothPoints(chartDown, chartDispMax);
            ChartUpPoints = SmoothPoints(chartUp, chartDispMax);
            ChartDownFillPoints = FillPoints(ChartDownPoints, chartDown.Count);
            ChartUpFillPoints = FillPoints(ChartUpPoints, chartUp.Count);
            OnPropertyChanged(nameof(ChartDownPoints));
            OnPropertyChanged(nameof(ChartUpPoints));
            OnPropertyChanged(nameof(ChartDownFillPoints));
            OnPropertyChanged(nameof(ChartUpFillPoints));
        }

        void QueueSample()
        {
            if (sampling) return;
            sampling = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                double d, u;
                bool ok = core.TrySampleSpeeds(out d, out u);
                Application.Current.Dispatcher.BeginInvoke(new Action(delegate
                {
                    sampling = false;
                    if (ok) AppendSample(d, u);
                }));
            });
        }

        void AppendSample(double down, double up)
        {
            if (down < 0) down = chartDown.Count > 0 ? chartDown[chartDown.Count - 1] : 0;
            if (up < 0) up = chartUp.Count > 0 ? chartUp[chartUp.Count - 1] : 0;
            // EMA smoothing (like financial charts) so 500ms counter deltas
            // do not make the curve jitter sample-to-sample.
            if (!smoothInit) { smoothDown = down; smoothUp = up; smoothInit = true; }
            else
            {
                smoothDown += (down - smoothDown) * 0.35;
                smoothUp += (up - smoothUp) * 0.35;
            }
            down = smoothDown;
            up = smoothUp;
            chartDown.Add(down);
            chartUp.Add(up);
            while (chartDown.Count > ChartCapacity) chartDown.RemoveAt(0);
            while (chartUp.Count > ChartCapacity) chartUp.RemoveAt(0);
            double rawMax = 0;
            foreach (double v in chartDown) if (v > rawMax) rawMax = v;
            foreach (double v in chartUp) if (v > rawMax) rawMax = v;
            double targetMax = Math.Max(0.1, rawMax * 1.15);
            chartDispMax += (targetMax - chartDispMax) * 0.35;
            if (Math.Abs(targetMax - chartDispMax) < 0.01) chartDispMax = targetMax;
            ChartOffset += ChartSpacing;
            while (ChartOffset > ChartSpacing) ChartOffset -= ChartSpacing;
            ChartMaxText = rawMax > 0.05 ? UiText.ChartMax + " " + rawMax.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps" : "";
            UpdateChartPoints();
        }

        void FrameTick()
        {
            long now = Environment.TickCount64;
            double dtMs = now - lastFrameTick;
            lastFrameTick = now;
            if (dtMs <= 0 || dtMs > 500) dtMs = 16;
            double off = ChartOffset - ChartSpacing * (dtMs / SampleMs);
            while (off < -ChartSpacing) off += ChartSpacing;
            if (ChartOffset != off) ChartOffset = off;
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
            // chart series/scale are maintained by the 250ms sampler + frame timer

            RefreshService(s);

            ServerTitle = UiText.Server;
            ServerHostText = AtlanCore.ServerIP;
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
            // One consistent digit set across the card in FA mode.
            ServiceVolumeText = UiText.FaDigits(ServiceVolumeText);
            ServiceVolumeSub = UiText.FaDigits(ServiceVolumeSub);
            ServiceRequestsText = UiText.FaDigits(ServiceRequestsText);
            ServiceRequestsSub = UiText.FaDigits(ServiceRequestsSub);
            ServiceExpiryText = UiText.FaDigits(ServiceExpiryText);
            ServiceExpirySub = UiText.FaDigits(ServiceExpirySub);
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
