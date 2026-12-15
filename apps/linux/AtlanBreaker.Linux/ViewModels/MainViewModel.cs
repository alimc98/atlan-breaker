using System;
using System.Collections.Generic;
using System.Threading;
using AtlanBreaker.Core;
using AtlanBreaker.Linux.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.Linux.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        readonly StateService svc = new StateService();
        readonly DispatcherTimer timer;
        volatile bool refreshQueued;
        volatile bool busy;
        bool sessionOn;

        [ObservableProperty] bool isFa = true;
        [ObservableProperty] int selectedTabIndex;
        [ObservableProperty] string languageButtonText = "";

        public DashboardViewModel Dashboard { get; }
        public ConnectionViewModel Connection { get; }
        public SettingsViewModel SettingsPage { get; }
        public LogViewModel LogPage { get; }

        public string AppTitle { get { return "Atlan Breaker"; } }
        public string DashboardTitle { get { return LinuxStrings.Dashboard; } }
        public string ConnectionTitle { get { return LinuxStrings.Connection; } }
        public string SettingsTitle { get { return LinuxStrings.Settings; } }
        public string LogTitle { get { return LinuxStrings.Log; } }

        public MainViewModel()
        {
            Dashboard = new DashboardViewModel(TogglePower);
            Connection = new ConnectionViewModel();
            SettingsPage = new SettingsViewModel(svc, delegate(bool on) { sessionOn = on; QueueRefresh(false); }, delegate { QueueRefresh(true); });
            LogPage = new LogViewModel();

            string lang = AtlanCore.GetStr(AtlanCore.LoadSettings(), "lang", "fa");
            IsFa = lang != "en";
            LinuxStrings.IsFa = IsFa;
            sessionOn = AtlanCore.GetStr(AtlanCore.LoadSettings(), "auto_connect", "0") == "1";
            RefreshTexts();

            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(3);
            timer.Tick += delegate { QueueRefresh(false); };
            timer.Start();

            QueueRefresh(false);
        }

        partial void OnIsFaChanged(bool value)
        {
            LinuxStrings.IsFa = value;
            try
            {
                Dictionary<string, object> s = AtlanCore.LoadSettings();
                s["lang"] = value ? "fa" : "en";
                AtlanCore.SaveSettings(s);
            }
            catch { }
            RefreshTexts();
        }

        partial void OnSelectedTabIndexChanged(int value)
        {
            if (value == 3) LogPage.RefreshAsync();
        }

        void RefreshTexts()
        {
            LanguageButtonText = LinuxStrings.ToggleLanguage;
            OnPropertyChanged(nameof(DashboardTitle));
            OnPropertyChanged(nameof(ConnectionTitle));
            OnPropertyChanged(nameof(SettingsTitle));
            OnPropertyChanged(nameof(LogTitle));
            Dashboard.RefreshTexts();
            Connection.RefreshTexts();
            SettingsPage.RefreshTexts();
            LogPage.RefreshTexts();
            PushState();
        }

        [RelayCommand]
        void ToggleLanguage() { IsFa = !IsFa; }

        void QueueRefresh(bool announce)
        {
            if (refreshQueued) return;
            refreshQueued = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { svc.RefreshAll(announce); } catch { }
                refreshQueued = false;
                Dispatcher.UIThread.Post(PushState);
            });
        }

        void PushState()
        {
            Dashboard.UpdateFromState(svc.S, sessionOn);
            Connection.UpdateFromState(svc.S, sessionOn);
            SettingsPage.UpdateFromState();
        }

        void TogglePower()
        {
            if (busy) return;
            if (sessionOn) RestoreDns();
            else ConnectDns();
        }

        void ConnectDns()
        {
            if (!AtlanCore.IsAdmin())
            {
                Dashboard.FeedbackText = LinuxStrings.AdminHint;
                return;
            }
            sessionOn = true;
            busy = true;
            Dashboard.IsBusy = true;
            Dashboard.FeedbackText = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<AdapterInfo2> cur = AtlanCore.ListAdapters();
                    AtlanCore.SaveBackup(cur);
                    string outText = AtlanCore.SetDns(cur) ?? "";
                    if (outText.Contains("Error") || outText.Contains("Exception") || outText.Contains("not found"))
                    {
                        sessionOn = false;
                        Dispatcher.UIThread.Post(delegate { Dashboard.FeedbackText = LinuxStrings.IsFa ? "DNS تنظیم نشد. دوباره تلاش کنید." : "DNS was not set. Try again."; });
                    }
                    else svc.RefreshAll(true);
                }
                catch (Exception ex)
                {
                    sessionOn = false;
                    Dispatcher.UIThread.Post(delegate { Dashboard.FeedbackText = ex.Message; });
                }
                busy = false;
                Dispatcher.UIThread.Post(delegate { Dashboard.IsBusy = false; PushState(); });
            });
        }

        void RestoreDns()
        {
            if (!AtlanCore.IsAdmin())
            {
                Dashboard.FeedbackText = LinuxStrings.AdminHint;
                return;
            }
            sessionOn = false;
            busy = true;
            Dashboard.IsBusy = true;
            Dashboard.FeedbackText = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { AtlanCore.RestoreAll(AtlanCore.ListAdapters()); }
                catch (Exception ex) { Dispatcher.UIThread.Post(delegate { Dashboard.FeedbackText = ex.Message; }); }
                busy = false;
                svc.RefreshAll(false);
                Dispatcher.UIThread.Post(delegate { Dashboard.IsBusy = false; PushState(); });
            });
        }
    }
}
