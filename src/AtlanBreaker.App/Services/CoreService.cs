using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AtlanBreaker.Core;

namespace AtlanBreaker.App.Services
{
    // WPF equivalent of the WinForms CompactForm host: owns StateService,
    // refresh queue/timers, transient feedback, and the shared power /
    // test / account actions. Logic is ported from CompactForm verbatim
    // (UI calls replaced by events + IDialogService).
    public class CoreService
    {
        readonly StateService svc = new StateService();
        readonly IDialogService dialogs;
        readonly SettingsStore settings;
        readonly Dispatcher dispatcher;

        // Session power intent: the app only counts as connected after the
        // user presses power in this run (or auto_connect=1 at startup).
        // DNS set manually outside the app no longer auto-connects it.
        public bool SessionOn { get; private set; }

        bool busy;
        bool testing;
        bool refreshQueued;

        string feedbackText = "";
        string feedbackKind = ""; // "ok" | "warn" | "err" | ""
        int feedbackAt;

        DispatcherTimer uiTimer;
        DispatcherTimer tickTimer;

        public CoreService(IDialogService dialogService, SettingsStore settingsStore)
        {
            dialogs = dialogService;
            settings = settingsStore;
            SessionOn = settings.GetStr("auto_connect", "0") == "1";
            dispatcher = Application.Current.Dispatcher;
            S.Changed += delegate { RaiseChanged(); };
        }

        public AppState S { get { return svc.S; } }
        public StateService Service { get { return svc; } }

        public bool IsBusy
        {
            get { return busy; }
            private set { if (busy != value) { busy = value; RaiseChanged(); } }
        }

        public bool IsTesting
        {
            get { return testing; }
            private set { if (testing != value) { testing = value; RaiseChanged(); } }
        }

        public event Action StateChanged;
        public event Action Tick;

        // Raised when the app must quit now (elevated restart, update install).
        public event Action ExitRequested;

        void RaiseChanged()
        {
            if (dispatcher.CheckAccess())
            {
                if (StateChanged != null) StateChanged();
            }
            else
            {
                dispatcher.InvokeAsync(delegate { if (StateChanged != null) StateChanged(); });
            }
        }

        public void Start()
        {
            uiTimer = new DispatcherTimer();
            uiTimer.Interval = TimeSpan.FromSeconds(1);
            uiTimer.Tick += delegate
            {
                if (Tick != null) Tick();
                if (feedbackKind == "ok" && feedbackText.Length > 0 && Environment.TickCount - feedbackAt >= 6000)
                {
                    feedbackText = ""; feedbackKind = "";
                    RaiseChanged();
                }
            };
            uiTimer.Start();

            tickTimer = new DispatcherTimer();
            tickTimer.Interval = TimeSpan.FromSeconds(3);
            tickTimer.Tick += delegate { QueueRefresh(false); };
            tickTimer.Start();

            QueueRefresh(false);
        }

        // RefreshAll + session-intent mask: while the user has not powered on
        // in this run, adapter DNS state must not present as connected.
        void RefreshAllMasked(bool announce)
        {
            svc.RefreshAll(announce);
            if (!SessionOn) { S.IsOn = false; S.AnyOn = false; S.Since = null; }
        }

        public bool TrySampleSpeeds(out double downMbps, out double upMbps)
        {
            return svc.SampleSpeeds(out downMbps, out upMbps);
        }

        public void SetAutoConnect(bool on)
        {
            settings.Set("auto_connect", on ? "1" : "0");
            settings.Save();
            SessionOn = on;
            QueueRefresh(false);
        }

        public void RefreshService()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { svc.RefreshServiceInfo(true); }
                catch { }
                AppLog.Write(S.ServiceInfo != null && S.ServiceInfo.HasData
                    ? "Service info fetched."
                    : "Service info fetch returned no data.");
                S.Raise();
            });
        }

        public void QueueRefresh(bool announce)
        {
            if (refreshQueued) return;
            refreshQueued = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { RefreshAllMasked(announce); }
                catch (Exception ex) { S.Error = ex.Message; }
                if (announce) AppLog.Write("Announce: " + (S.RegMsg ?? ""));
                refreshQueued = false;
                S.Raise();
            });
        }

        void SetBusyUi(bool b)
        {
            busy = b; S.Busy = b;
            RaiseChanged();
        }

        // ---- host feedback (single source for every notice bar) ----
        public void SetFeedback(string text, string kind)
        {
            if (!string.IsNullOrEmpty(text)) AppLog.Write("[" + (kind ?? "") + "] " + text);
            feedbackText = text ?? "";
            feedbackKind = (kind == "ok" || kind == "warn" || kind == "err") ? kind : "";
            feedbackAt = Environment.TickCount;
            RaiseChanged();
        }

        public void ClearFeedback()
        {
            feedbackText = "";
            feedbackKind = "";
            S.Error = "";
            RaiseChanged();
        }

        public string FeedbackText { get { return feedbackText; } }
        public string FeedbackKind { get { return feedbackKind; } }

        public string NoticeMessage
        {
            get
            {
                string em = UiText.MapServiceMessage(S.Error ?? "");
                if (em.Trim().Length > 0) return em;
                return feedbackText;
            }
        }

        public string NoticeKind
        {
            get
            {
                string em = UiText.MapServiceMessage(S.Error ?? "");
                if (em.Trim().Length > 0) return "err";
                return feedbackKind;
            }
        }

        public bool HasNotice { get { return NoticeMessage.Trim().Length > 0 && NoticeKind.Length > 0; } }

        string Map(string msg) { return UiText.MapServiceMessage(msg ?? ""); }

        // ---- shared power logic (shell/compact/mini/tray) ----
        public void TogglePower(Window owner)
        {
            if (busy) return;
            if (SessionOn) { RestoreDns(owner); return; } // power off = restore previous DNS
            ClearFeedback();
            if (!AtlanCore.IsAdmin())
            {
                if (!TryElevate(owner)) { S.Error = "Administrator approval was not given. DNS was not changed."; S.Raise(); }
                return;
            }
            SessionOn = true;
            AppLog.Write("Power ON.");
            SetBusyUi(true); S.Error = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<AdapterInfo2> cur = AtlanCore.ListAdapters();
                    AtlanCore.SaveBackup(cur);
                    string outText = AtlanCore.SetDns(cur);
                    if (!string.IsNullOrEmpty(outText) && (outText.Contains("Exception") || outText.Contains("not found")))
                        S.Error = "DNS was not set. Try again.";
                }
                catch (Exception ex) { SessionOn = false; S.Error = ex.Message; }
                RefreshAllMasked(false);
                dispatcher.InvokeAsync(delegate { SetBusyUi(false); });
                S.Raise();
            });
        }

        public void RestoreDns(Window owner)
        {
            if (busy) return;
            ClearFeedback();
            if (!AtlanCore.IsAdmin())
            {
                if (!TryElevate(owner)) { S.Error = "Administrator approval was not given. DNS was not changed."; S.Raise(); }
                return;
            }
            SessionOn = false;
            AppLog.Write("Power OFF (restore previous DNS).");
            SetBusyUi(true); S.Error = "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { AtlanCore.RestoreAll(AtlanCore.ListAdapters()); }
                catch (Exception ex) { S.Error = ex.Message; }
                RefreshAllMasked(false);
                dispatcher.InvokeAsync(delegate { SetBusyUi(false); });
                S.Raise();
            });
        }

        // Returns true when the user confirmed (elevated copy launching; this
        // instance then exits via ExitRequested so only one instance stays).
        public bool TryElevate(Window owner)
        {
            if (!dialogs.ConfirmAdminGate(owner)) return false;
            if (AtlanCore.ElevateMe())
            {
                AppLog.Write("Restarting elevated as administrator.");
                if (ExitRequested != null) ExitRequested();
            }
            return true;
        }

        public void RunTest()
        {
            if (busy || testing) return;
            IsTesting = true;
            ClearFeedback();
            SetFeedback(UiText.TestConn + "…", "warn");
            Task.Run(delegate
            {
                bool ok = svc.RunConnectionTest();
                dispatcher.InvokeAsync(delegate
                {
                    IsTesting = false;
                    SetFeedback(Map(S.TestMsg), ok ? "ok" : "err");
                });
            });
        }

        // ---- accounts (ported host helpers) ----
        public bool SwitchAccountFrom(int idx)
        {
            if (svc.SwitchAccount(idx)) { ClearFeedback(); SetFeedback(Map("Account switched."), "ok"); QueueRefresh(true); return true; }
            return false;
        }

        public bool AddAccountFrom(string link, out string msg)
        {
            bool ok = svc.AddAccountByLink(link, out msg);
            if (ok) RaiseChanged();
            return ok;
        }

        public bool RemoveAccountFrom(int idx)
        {
            if (idx < 0 || idx >= svc.Accounts.Count) return false;
            int cur = svc.ActiveAccount;
            if (idx == cur)
            {
                bool r = svc.RemoveActiveAccount();
                if (r) { ClearFeedback(); SetFeedback(Map("Account removed."), "ok"); QueueRefresh(true); }
                return r;
            }
            if (svc.SwitchAccount(idx))
            {
                svc.RemoveActiveAccount();
                if (svc.Accounts.Count > 0) svc.SwitchAccount(Math.Min(cur, svc.Accounts.Count - 1));
                ClearFeedback(); SetFeedback(Map("Account removed."), "ok"); QueueRefresh(true);
                return true;
            }
            return false;
        }

        // --- link validation (panel check, same as WinForms validator) ---
        // Returns null on success (token set) or an error code:
        // "invalid" | "noip" | "rejected" (map via UiText.Err*).
        public static string ValidateLink(string input, out string token)
        {
            token = null;
            string tok = AtlanCore.ParseToken(input);
            if (tok == null) return "invalid";
            string ipErr;
            string ip = AtlanCore.ProbePublicIP(out ipErr);
            if (ip == null) return "noip";
            string err;
            if (!AtlanCore.Announce(tok, ip, out err)) return "rejected";
            token = tok;
            return null;
        }

        public static string LinkErrorText(string err)
        {
            if (err == "invalid") return UiText.ErrLinkInvalid;
            if (err == "noip") return UiText.ErrNoPublicIp;
            return UiText.ErrPanelRejected;
        }

        public static string FormatBytes(long b)
        {
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024.0).ToString("0.0") + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString("0.0") + " MB";
            return (b / 1073741824.0).ToString("0.00") + " GB";
        }
    }
}
