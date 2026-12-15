using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;

namespace AtlanBreaker.Core
{
// One shared state for Compact + Mini (+ future Dashboard).
public class AppState
{
    public bool IsOn;          // all active adapters use Atlan DNS
    public bool AnyOn;
    public bool HasAdapters;
    public DateTime? Since;
    public double DownMbps = -1, UpMbps = -1; // -1 = measuring
    public int Ping = -1;
    public long SessionBytes;  // down+up since first sample (real counters)
    public readonly List<double> HistDown = new List<double>();
    public readonly List<double> HistUp = new List<double>();
    public readonly List<double> HistPing = new List<double>();
    public string PublicIP;
    public string AccountLabel = "No account";
    public string TestMsg = "";
    public string RegMsg = "";
    public string Detail = "";
    public string Error = "";
    public bool Busy;
    public ServiceInfo ServiceInfo;
    public DateTime ServiceFetchedAt;
    public event Action Changed;
    public bool Elevated;

    public string DurationText
    {
        get
        {
            if (!Since.HasValue) return "00:00:00";
            TimeSpan t = DateTime.Now - Since.Value;
            return string.Format("{0:00}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
        }
    }
    public void Raise() { Action h = Changed; if (h != null) h(); }
}

// Service: owns AppState, samples adapters/counters/ping, runs IP announce.
public class StateService
{
    public readonly AppState S = new AppState();
    Dictionary<string, long[]> prevCounters;
    DateTime prevAt;
    DateTime lastServiceFetch;
    string lastServiceToken;
    public readonly List<string> Accounts = new List<string>();
    public int ActiveAccount = -1;
    public StateService()
    {
        prevCounters = new Dictionary<string, long[]>();
        prevAt = DateTime.MinValue;
        try
        {
            Accounts.AddRange(AtlanCore.LoadAccounts());
            ActiveAccount = AtlanCore.LoadActiveAccount(Accounts);
        }
        catch { }
        UpdateAccountLabel();
    }

    public string ActiveToken { get { return ActiveAccount >= 0 && ActiveAccount < Accounts.Count ? Accounts[ActiveAccount] : null; } }

    void UpdateAccountLabel()
    {
        if (Accounts.Count == 0) S.AccountLabel = "No account linked";
        else S.AccountLabel = "Account " + (ActiveAccount + 1) + " of " + Accounts.Count + "  ·  " + AtlanCore.ShortToken(ActiveToken);
    }

    // Add by pasted link; never breaks the current account on a bad paste.
    public bool AddAccountByLink(string input, out string msg)
    {
        string tok = AtlanCore.ParseToken(input);
        if (tok == null) { msg = "Link not recognized. Paste the DDNS link or your token."; return false; }
        bool isNew = !Accounts.Contains(tok);
        if (isNew) Accounts.Add(tok);
        ActiveAccount = Accounts.IndexOf(tok);
        AtlanCore.SaveAccounts(Accounts, ActiveAccount);
        UpdateAccountLabel();
        S.Raise();
        msg = isNew ? "Account added and selected." : "That account is already saved. Selected it.";
        return true;
    }

    public bool SwitchAccount(int idx)
    {
        if (idx < 0 || idx >= Accounts.Count || idx == ActiveAccount) return false;
        ActiveAccount = idx;
        AtlanCore.SaveAccounts(Accounts, ActiveAccount);
        UpdateAccountLabel();
        S.Raise();
        return true;
    }

    public bool RemoveActiveAccount()
    {
        if (ActiveAccount < 0) return false;
        Accounts.RemoveAt(ActiveAccount);
        if (ActiveAccount >= Accounts.Count) ActiveAccount = Accounts.Count - 1;
        AtlanCore.SaveAccounts(Accounts, ActiveAccount);
        UpdateAccountLabel();
        S.Raise();
        return true;
    }

    // Portal subscription data for the active account. Fetched on announce
    // refreshes and at most every 5 minutes otherwise; a failed fetch keeps
    // the previous snapshot. Runs on the caller's (background) thread.
    public void RefreshServiceInfo(bool force)
    {
        string token = ActiveToken;
        if (token == null) { S.ServiceInfo = null; lastServiceToken = null; return; }
        bool changed = token != lastServiceToken;
        if (!force && !changed && lastServiceFetch != DateTime.MinValue
            && (DateTime.Now - lastServiceFetch).TotalMinutes < 5) return;
        string err;
        ServiceInfo info = AtlanCore.FetchServiceInfo(token, out err);
        lastServiceFetch = DateTime.Now;
        lastServiceToken = token;
        if (info != null && info.HasData)
        {
            S.ServiceInfo = info;
            S.ServiceFetchedAt = DateTime.Now;
        }
        else if (changed) S.ServiceInfo = null;
    }

    public bool RunConnectionTest()
    {
        string d;
        bool ok = AtlanCore.TestConnection(ActiveToken, out d);
        S.TestMsg = d;
        S.Raise();
        return ok;
    }

    public void RefreshAll(bool announceIP)
    {
        List<AdapterInfo2> adapters = AtlanCore.ListAdapters();
        bool any = false, all = adapters.Count > 0;
        foreach (AdapterInfo2 a in adapters) { any = any || a.HasAtlan; all = all && a.HasAtlan; }

        if (all && !S.Since.HasValue) S.Since = DateTime.Now;
        if (!any) S.Since = null;

        S.HasAdapters = adapters.Count > 0;
        S.AnyOn = any; S.IsOn = all;

        string details = "";
        foreach (AdapterInfo2 a in adapters) details += a.Name + ": " + a.ServersText + (a.HasAtlan ? "  OK" : "") + "   ";
        S.Detail = details.Trim();

        // traffic from real adapter counters
        Dictionary<string, long[]> cur = AtlanCore.AdapterCounters();
        DateTime now = DateTime.Now;
        if (prevAt != DateTime.MinValue && cur.Count > 0)
        {
            double sec = (now - prevAt).TotalSeconds;
            if (sec >= 0.5)
            {
                long dRx = 0, dTx = 0;
                foreach (AdapterInfo2 a in adapters)
                {
                    long[] c, p;
                    if (cur.TryGetValue(a.Name, out c) && prevCounters.TryGetValue(a.Name, out p))
                    {
                        if (c[0] >= p[0]) dRx += c[0] - p[0];
                        if (c[1] >= p[1]) dTx += c[1] - p[1];
                    }
                }
                S.DownMbps = dRx * 8.0 / sec / 1000000.0;
                S.UpMbps = dTx * 8.0 / sec / 1000000.0;
                S.SessionBytes += dRx + dTx;
                S.HistDown.Add(S.DownMbps); if (S.HistDown.Count > 90) S.HistDown.RemoveAt(0);
                S.HistUp.Add(S.UpMbps); if (S.HistUp.Count > 90) S.HistUp.RemoveAt(0);
            }
        }
        if (cur.Count > 0) { prevCounters = cur; prevAt = now; }

        S.Ping = AtlanCore.PingMs();
        S.HistPing.Add(S.Ping < 0 ? 0 : S.Ping); if (S.HistPing.Count > 90) S.HistPing.RemoveAt(0);

        if (announceIP)
        {
            string token = ActiveToken;
            if (token == null) { S.RegMsg = "No account linked. Paste your link in the app."; S.PublicIP = null; }
            else
            {
                string err; string ip = AtlanCore.ProbePublicIP(out err);
                if (ip != null)
                {
                    string aErr;
                    S.PublicIP = ip;
                    S.RegMsg = AtlanCore.Announce(token, ip, out aErr) ? "IP registered in your account." : "IP registration failed. Try again.";
                }
                else { S.PublicIP = null; S.RegMsg = "Public IP not found. Try again."; }
            }
        }

        RefreshServiceInfo(announceIP);
    }

}
}
