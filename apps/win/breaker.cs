using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

// Atlan Breaker (Windows) - Dashboard + Compact + Mini modes, one shared AppState.
// Core networking is carried over from gui.cs unchanged in behaviour:
// register public IP by token, set/restore adapter DNS (94.184.37.126),
// backup before change, UAC elevation when not admin.

class AdapterInfo2
{
    public string Name;
    public int Index;
    public List<string> Servers = new List<string>();
    public bool HasAtlan { get { return Servers.Contains(AtlanCore.ServerIP); } }
    public string ServersText { get { return Servers.Count == 0 ? "-" : string.Join(", ", Servers.ToArray()); } }
}

static class AtlanCore
{
    public const string PanelHost = "my.atlanbr.ir";
    public const string ServerIP = "94.184.37.126";
    public const string DnsHost = "plus.atlanbr.ir";
    public const string CredsFile = "atlan-dns.txt";
    public const string BackupFile = "atlan-dns-backup.json";
    public const string SettingsFile = "atlan-breaker.json";

    public static string ExeDir
    {
        get { string p = AppDomain.CurrentDomain.BaseDirectory; return string.IsNullOrEmpty(p) ? "." : p; }
    }

    public static string ReadToken()
    {
        string path = Path.Combine(ExeDir, CredsFile);
        if (!File.Exists(path)) return null;
        string text = File.ReadAllText(path).Trim();
        if (text.StartsWith("{"))
        {
            try
            {
                Dictionary<string, object> d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
                object v;
                if (d.TryGetValue("token", out v) && v != null) return v.ToString();
            }
            catch { }
        }
        foreach (string line in text.Split('\n'))
        {
            string t = line.Trim();
            if (t.Length > 0 && !t.Contains(" ") && !t.Contains("\t")) return t;
        }
        return null;
    }

    public static bool IsAdmin()
    {
        try
        {
            using (System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent())
            {
                System.Security.Principal.WindowsPrincipal p = new System.Security.Principal.WindowsPrincipal(id);
                return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
        }
        catch { return false; }
    }

    public static bool ElevateMe()
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = Process.GetCurrentProcess().MainModule.FileName;
            psi.Arguments = "--elevated";
            psi.Verb = "runas";
            psi.UseShellExecute = true;
            Process.Start(psi);
            return true;
        }
        catch { return false; }
    }

    static string ParseIP(string s)
    {
        foreach (string part in s.Split('\n'))
        {
            string t = part.Trim();
            if (t.StartsWith("ip="))
            {
                IPAddress ip;
                if (IPAddress.TryParse(t.Substring(3), out ip)) return ip.ToString();
            }
        }
        System.Text.RegularExpressions.MatchCollection m = System.Text.RegularExpressions.Regex.Matches(s, @"\b(?:[0-9]{1,3}\.){3}[0-9]{1,3}\b");
        foreach (System.Text.RegularExpressions.Match mm in m)
        {
            IPAddress ip;
            if (IPAddress.TryParse(mm.Value, out ip) && !ip.Equals(IPAddress.Loopback))
            {
                string[] oct = mm.Value.Split('.');
                int a = int.Parse(oct[0]), b = int.Parse(oct[1]);
                bool priv = a == 10 || (a == 172 && b >= 16 && b <= 31) || (a == 192 && b == 168) || a == 127;
                if (!priv) return mm.Value;
            }
        }
        return null;
    }

    public static string ProbePublicIP(out string errText)
    {
        errText = null;
        string[] sources = new string[] {
            "https://checkip.amazonaws.com","https://api64.ipify.org","https://api.ipify.org",
            "https://one.one.one.one/cdn-cgi/trace","https://ident.me","https://icanhazip.com",
            "https://ifconfig.me/ip","http://checkip.amazonaws.com","http://api64.ipify.org"
        };
        List<string> fails = new List<string>();
        ManualResetEventSlim done = new ManualResetEventSlim(false);
        string found = null;
        int remaining = sources.Length;
        object gate = new object();
        foreach (string url in sources)
        {
            string u = url;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                    req.Timeout = 6000; req.ReadWriteTimeout = 6000; req.UserAgent = "AtlanBreaker/1.0";
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                    {
                        string ip = ParseIP(sr.ReadToEnd());
                        lock (gate) { if (found == null && ip != null) found = ip; if (ip == null) fails.Add(u + ": no IP"); }
                    }
                }
                catch (Exception ex) { lock (gate) { fails.Add(u + ": " + ex.Message); } }
                finally { if (Interlocked.Decrement(ref remaining) == 0) done.Set(); }
            });
        }
        done.Wait(TimeSpan.FromSeconds(9));
        if (found != null) return found;
        errText = "Public IP not found (" + string.Join("; ", fails.ToArray()) + ")";
        return null;
    }

    public static bool Announce(string token, string shownIP, out string errText)
    {
        errText = null;
        try
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://" + PanelHost + "/ddns/" + token);
            req.Timeout = 15000; req.UserAgent = "AtlanBreaker/1.0";
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
            {
                string body = sr.ReadToEnd();
                int code = (int)resp.StatusCode;
                if (code >= 200 && code < 300)
                {
                    if (!string.IsNullOrEmpty(shownIP) && !body.Contains(shownIP)) { errText = "Panel replied, IP not seen"; return false; }
                    return true;
                }
                errText = "Panel reply not OK (" + code + ")"; return false;
            }
        }
        catch (Exception ex) { errText = ex.Message; return false; }
    }

    static string RunPS(string script)
    {
        ProcessStartInfo psi = new ProcessStartInfo();
        psi.FileName = "powershell.exe";
        psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"";
        psi.UseShellExecute = false; psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
        using (Process p = Process.Start(psi))
        {
            string o = p.StandardOutput.ReadToEnd();
            string e = p.StandardError.ReadToEnd();
            p.WaitForExit();
            return o + e;
        }
    }

    public static List<AdapterInfo2> ListAdapters()
    {
        string script = "Get-NetIPInterface -AddressFamily IPv4 | Where-Object {$_.ConnectionState -eq 'Connected'} | ForEach-Object { $c = $null; try { $c = Get-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue } catch {}; [pscustomobject]@{ Name=$_.InterfaceAlias; Idx=$_.InterfaceIndex; Servers=@($c.ServerAddresses) } } | ConvertTo-Json -Compress";
        string text = (RunPS(script) ?? "").Trim();
        List<AdapterInfo2> list = new List<AdapterInfo2>();
        if (text.Length == 0) return list;
        try
        {
            string json = text.StartsWith("{") ? "[" + text + "]" : text;
            List<Dictionary<string, object>> rows = null;
            if (json.StartsWith("[")) rows = new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(json);
            else rows = new List<Dictionary<string, object>> { new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json) };
            foreach (Dictionary<string, object> r in rows)
            {
                AdapterInfo2 a = new AdapterInfo2();
                object v;
                if (r.TryGetValue("Name", out v) && v != null) a.Name = v.ToString();
                if (r.TryGetValue("Idx", out v) && v != null) a.Index = Convert.ToInt32(v);
                if (r.TryGetValue("Servers", out v) && v != null)
                {
                    if (v is System.Collections.ICollection && !(v is string)) { foreach (object x in (System.Collections.ICollection)v) a.Servers.Add(x.ToString()); }
                    else a.Servers.Add(v.ToString());
                }
                if (a.Index == 0 || string.IsNullOrEmpty(a.Name) || a.Name.StartsWith("Loopback")) continue;
                list.Add(a);
            }
        }
        catch { }
        return list;
    }

    // name -> [receivedBytes, sentBytes]
    public static Dictionary<string, long[]> AdapterCounters()
    {
        Dictionary<string, long[]> map = new Dictionary<string, long[]>();
        string script = "Get-NetAdapterStatistics -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{ Name=$_.Name; Rx=[long]$_.ReceivedBytes; Tx=[long]$_.SentBytes } } | ConvertTo-Json -Compress";
        string text = (RunPS(script) ?? "").Trim();
        if (text.Length == 0) return map;
        try
        {
            string json = text.StartsWith("{") ? "[" + text + "]" : text;
            List<Dictionary<string, object>> rows = new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(json);
            foreach (Dictionary<string, object> r in rows)
            {
                object v; string n = null; long rx = 0, tx = 0;
                if (r.TryGetValue("Name", out v) && v != null) n = v.ToString();
                if (r.TryGetValue("Rx", out v) && v != null) rx = Convert.ToInt64(v);
                if (r.TryGetValue("Tx", out v) && v != null) tx = Convert.ToInt64(v);
                if (n != null) map[n] = new long[] { rx, tx };
            }
        }
        catch { }
        return map;
    }

    public static int PingMs()
    {
        try
        {
            using (Ping p = new Ping())
            {
                PingReply r = p.Send(ServerIP, 1500);
                if (r.Status == IPStatus.Success) return (int)r.RoundtripTime;
            }
        }
        catch { }
        return -1;
    }

    public static string SetDns(List<AdapterInfo2> adapters)
    {
        if (adapters.Count == 0) return "No active adapter found.";
        List<string> parts = new List<string>();
        foreach (AdapterInfo2 a in adapters)
            parts.Add("Set-DnsClientServerAddress -InterfaceIndex " + a.Index + " -ServerAddresses " + ServerIP + " -ErrorAction Stop");
        parts.Add("Get-DnsClientServerAddress -AddressFamily IPv4 | Select-Object InterfaceAlias, ServerAddresses | ConvertTo-Json -Compress");
        return RunPS(string.Join("; ", parts.ToArray()));
    }

    public static string RestoreOne(AdapterInfo2 a, List<string> ips)
    {
        if (ips != null && ips.Count > 0)
            return RunPS("Set-DnsClientServerAddress -InterfaceIndex " + a.Index + " -ServerAddresses " + string.Join(",", ips.ToArray()) + " -ErrorAction Stop");
        return RunPS("Set-DnsClientServerAddress -InterfaceIndex " + a.Index + " -ResetServerAddresses -ErrorAction Stop");
    }

    public static void SaveBackup(List<AdapterInfo2> adapters)
    {
        try
        {
            Dictionary<string, object> before = new Dictionary<string, object>();
            Dictionary<string, object> index = new Dictionary<string, object>();
            foreach (AdapterInfo2 a in adapters) { before[a.Name] = a.Servers.ToArray(); index[a.Name] = a.Index; }
            Dictionary<string, object> doc = new Dictionary<string, object>();
            doc["when"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            doc["before"] = before; doc["index"] = index;
            File.WriteAllText(Path.Combine(ExeDir, BackupFile), new JavaScriptSerializer().Serialize(doc));
        }
        catch { }
    }

    public static bool LoadBackup(out Dictionary<string, List<string>> before, out Dictionary<string, int> index)
    {
        before = null; index = null;
        string path = Path.Combine(ExeDir, BackupFile);
        if (!File.Exists(path)) return false;
        try
        {
            Dictionary<string, object> doc = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            before = new Dictionary<string, List<string>>(); index = new Dictionary<string, int>();
            object v;
            if (doc.TryGetValue("before", out v) && v is Dictionary<string, object>)
            {
                foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)v)
                {
                    List<string> ips = new List<string>();
                    if (kv.Value is System.Collections.ICollection && !(kv.Value is string)) { foreach (object x in (System.Collections.ICollection)kv.Value) ips.Add(x.ToString()); }
                    else if (kv.Value != null) ips.Add(kv.Value.ToString());
                    before[kv.Key] = ips;
                }
            }
            if (doc.TryGetValue("index", out v) && v is Dictionary<string, object>)
                foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)v) index[kv.Key] = Convert.ToInt32(kv.Value);
            return true;
        }
        catch { return false; }
    }

    public static void RestoreAll(List<AdapterInfo2> cur)
    {
        Dictionary<string, List<string>> before; Dictionary<string, int> idx;
        bool has = LoadBackup(out before, out idx);
        foreach (AdapterInfo2 a in cur)
        {
            List<string> ips = null;
            if (has)
            {
                if (before.TryGetValue(a.Name, out ips)) { RestoreOne(a, ips); continue; }
                foreach (KeyValuePair<string, int> kv in idx)
                    if (kv.Value == a.Index && before.TryGetValue(kv.Key, out ips)) break;
                if (ips != null) { RestoreOne(a, ips); continue; }
            }
            RestoreOne(a, null); // reset to DHCP
        }
    }

    // --- settings (mode + window positions) ---
    public static Dictionary<string, object> LoadSettings()
    {
        try
        {
            string path = Path.Combine(ExeDir, SettingsFile);
            if (File.Exists(path))
                return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
        }
        catch { }
        return new Dictionary<string, object>();
    }
    public static void SaveSettings(Dictionary<string, object> s)
    {
        try { File.WriteAllText(Path.Combine(ExeDir, SettingsFile), new JavaScriptSerializer().Serialize(s)); } catch { }
    }
    public static int GetInt(Dictionary<string, object> s, string k, int def)
    {
        object v; if (s != null && s.TryGetValue(k, out v) && v != null) { try { return Convert.ToInt32(v); } catch { } } return def;
    }
    public static string GetStr(Dictionary<string, object> s, string k, string def)
    {
        object v; if (s != null && s.TryGetValue(k, out v) && v != null) return v.ToString(); return def;
    }

    // --- accounts: user pastes the DDNS link (or portal link / bare token);
    //     stored in atlan-breaker.json next to the exe, no text file any more.
    public static string ParseToken(string input)
    {
        if (input == null) return null;
        string s = input.Trim();
        if (s.Length == 0) return null;
        foreach (string raw in s.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (raw.IndexOf("/ddns/", StringComparison.OrdinalIgnoreCase) >= 0 || raw.IndexOf("/my/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Uri u;
                if (Uri.TryCreate(raw, UriKind.Absolute, out u))
                {
                    string p = u.AbsolutePath;
                    int i = p.IndexOf("/ddns/", StringComparison.OrdinalIgnoreCase);
                    if (i < 0) i = p.IndexOf("/my/", StringComparison.OrdinalIgnoreCase);
                    if (i >= 0)
                    {
                        string rest = p.Substring(i + (p.Substring(i).StartsWith("/ddns/") ? 6 : 4));
                        string tok = rest.Split('/')[0].Trim();
                        if (tok.Length >= 4) return tok;
                    }
                }
            }
        }
        string[] parts = s.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string t in parts)
        {
            string tok = t.Trim().Trim('"', '\'');
            if (tok.Length >= 8 && tok.Length <= 64 && tok.IndexOf(' ') < 0 && tok.IndexOf('/') < 0) return tok;
        }
        return null;
    }

    public static string ShortToken(string tok)
    {
        if (tok == null || tok.Length <= 8) return tok ?? "";
        return tok.Substring(0, 4) + "…" + tok.Substring(tok.Length - 4);
    }

    public static List<string> LoadAccounts()
    {
        List<string> list = new List<string>();
        // tolerant reader: settings file may be written with escaped quotes
        // or a plain list; fall back to scanning the raw text for tokens.
        string raw = null;
        bool fileExists = false, parsed = false;
        try { string p = Path.Combine(ExeDir, SettingsFile); fileExists = File.Exists(p); if (fileExists) raw = File.ReadAllText(p); } catch { }
        Dictionary<string, object> s = null;
        if (fileExists && raw != null)
        {
            // Trust a JSON settings object: its "accounts" key is authoritative
            // (missing or empty means zero accounts). Only a file that fails to
            // parse falls back to scanning raw text for tokens.
            try { s = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw); parsed = s != null; } catch { parsed = false; }
        }
        object v;
        if (s != null && s.TryGetValue("accounts", out v) && v != null)
        {
            if (v is System.Collections.ICollection && !(v is string))
                foreach (object x in (System.Collections.ICollection)v) { string t = ParseToken(x.ToString()); if (t != null && !list.Contains(t)) list.Add(t); }
            else { string t = ParseToken(v.ToString()); if (t != null) list.Add(t); }
        }
        if (!parsed && list.Count == 0 && raw != null)
        {
            string cleaned = raw.Replace("\\\"", "\"");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(cleaned, "([A-Za-z0-9_-]{8,64})"))
            {
                string t = ParseToken(m.Groups[1].Value);
                if (t != null && !list.Contains(t)) list.Add(t);
            }
        }
        if (!fileExists && list.Count == 0)
        {
            string legacy = ReadToken();
            if (legacy != null) { legacy = ParseToken(legacy); if (legacy != null) list.Add(legacy); }
        }
        return list;
    }

    public static int LoadActiveAccount(List<string> accounts)
    {
        if (accounts == null || accounts.Count == 0) return -1;
        int i = GetInt(LoadSettings(), "active_account", 0);
        if (i < 0 || i >= accounts.Count) i = 0;
        return i;
    }

    public static void SaveAccounts(List<string> accounts, int active)
    {
        try
        {
            Dictionary<string, object> s = LoadSettings();
            s["accounts"] = accounts.ToArray();
            s["active_account"] = active;
            SaveSettings(s);
        }
        catch { }
    }

    // Real connection test: 1) public IP, 2) announce to panel,
    // 3) DNS reachability (ping to the DNS server + HTTPS to the panel host).
    public static bool TestConnection(string token, out string detail)
    {
        detail = "";
        if (string.IsNullOrEmpty(token)) { detail = "No account linked yet."; return false; }
        string ipErr;
        string ip = ProbePublicIP(out ipErr);
        if (ip == null) { detail = "Public IP: FAILED - " + (ipErr ?? "not found"); return false; }
        detail = "Public IP: " + ip + "  OK";
        string aErr;
        if (!Announce(token, ip, out aErr)) { detail += "\r\nPanel register: FAILED - " + (aErr ?? "unknown"); return false; }
        detail += "\r\nPanel register: OK";
        int ms = PingMs();
        detail += "\r\nDNS server " + ServerIP + ": " + (ms >= 0 ? ms + " ms OK" : "no reply");
        if (ms < 0)
        {
            detail += "\r\nResult: FAILED";
            return false;
        }
        detail += "\r\nResult: OK";
        return true;
    }
}

// One shared state for Compact + Mini (+ future Dashboard).
class AppState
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
class StateService
{
    public readonly AppState S = new AppState();
    Dictionary<string, long[]> prevCounters;
    DateTime prevAt;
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
    }

}

// Pulsing dot (shared visual)
class PulseDot : Control
{
    public Color Dot = Theme.Ok;
    int phase = 0;
    System.Windows.Forms.Timer timer;
    public bool Pulse = true;
    public PulseDot()
    {
        Size = new Size(12, 12);
        timer = new System.Windows.Forms.Timer(); timer.Interval = 60;
        timer.Tick += delegate { phase = (phase + 1) % 20; Invalidate(); };
    }
    public void StartStop(bool on)
    {
        Pulse = on;
        if (on) timer.Start(); else { timer.Stop(); phase = 0; Invalidate(); }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        int cx = Width / 2, cy = Height / 2;
        if (Pulse)
        {
            float t = phase / 20f; int rr = 4 + (int)(5 * t);
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(110 * (1 - t)), Dot)))
                g.FillEllipse(b, cx - rr, cy - rr, rr * 2, rr * 2);
        }
        using (SolidBrush b = new SolidBrush(Dot)) g.FillEllipse(b, cx - 4, cy - 4, 8, 8);
    }
    protected override void Dispose(bool d) { if (d) timer.Dispose(); base.Dispose(d); }
}

// Raised account card row: gradient avatar, filled check badge, trash hit zone.
class AccountRow : Control
{
    public string LabelText = "";
    public string SubText = "";
    public bool Selected;
    public int Index = -1;
    bool hover, hoverDel, down, focused;
    public event EventHandler Pick;
    public event EventHandler Delete;
    public AccountRow()
    {
        Height = 52; Cursor = Cursors.Hand; TabStop = true;
        MouseEnter += delegate { hover = true; Invalidate(); };
        MouseLeave += delegate { hover = false; hoverDel = false; down = false; Invalidate(); };
        MouseMove += delegate(object ss, MouseEventArgs e) { bool d = UiText.IsFa ? e.X < 36 : e.X >= Width - 36; if (d != hoverDel) { hoverDel = d; Invalidate(); } };
        MouseDown += delegate(object ss, MouseEventArgs e) { down = true; Invalidate(); };
        MouseUp += delegate(object ss, MouseEventArgs e) { down = false; Invalidate(); };
        GotFocus += delegate { focused = true; Invalidate(); };
        LostFocus += delegate { focused = false; Invalidate(); };
        KeyDown += delegate(object ss, KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { EventHandler h = Pick; if (h != null) h(this, EventArgs.Empty); e.Handled = true; } };
        MouseDown += delegate(object ss, MouseEventArgs e)
        {
            bool del = UiText.IsFa ? e.X < 36 : e.X >= Width - 36;
            if (del) { EventHandler h = Delete; if (h != null) h(this, EventArgs.Empty); }
            else { EventHandler h = Pick; if (h != null) h(this, EventArgs.Empty); }
        };
    }
    string Initial { get { return LabelText.Length > 0 ? LabelText.Substring(0, 1).ToUpperInvariant() : "A"; } }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle body = new Rectangle(4, 4 + (down ? 1 : 0), Width - 8, Height - 8);
        Color fill = Selected ? Theme.AccentWeak : (hover ? Theme.CardAlt : Theme.Card);
        Color edge = Selected ? Theme.Accent : Theme.Stroke;
        using (GraphicsPath pp = Theme.RoundRect(body.X, body.Y, body.Width, body.Height, Theme.RadRow))
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, pp);
            using (Pen pen = new Pen(edge, Selected ? 1.6f : 1f)) g.DrawPath(pen, pp);
        }
        if (focused)
        {
            Rectangle fr = new Rectangle(body.X + 1, body.Y + 1, body.Width - 2, body.Height - 2);
            using (GraphicsPath pp = Theme.RoundRect(fr.X, fr.Y, fr.Width, fr.Height, Theme.RadRow))
            using (Pen pen = new Pen(Theme.Accent, 2f)) g.DrawPath(pen, pp);
        }
        bool rtl = UiText.IsFa;
        bool compact = Height <= 46; // 44px compact rows vs 52px default
        int avSize = compact ? 28 : 32;
        Rectangle av = new Rectangle(rtl ? body.X + body.Width - (avSize + 12) : body.X + (compact ? 8 : 12), body.Y + (body.Height - avSize) / 2, avSize, avSize);
        using (GraphicsPath pp = new GraphicsPath()) { pp.AddEllipse(av); using (SolidBrush b = new SolidBrush(Selected ? Theme.Accent : Theme.CardAlt2)) g.FillPath(b, pp); }
        Font f = Theme.Type(compact ? 10f : 11f, FontWeight.SemiBold); // cached, not owned
        using (SolidBrush b = new SolidBrush(Selected ? Theme.OnAccent : Theme.Text2))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
            g.DrawString(Initial, f, b, av, sf);
        }
        bool narrow = Width < 220;
        int ident = compact ? 40 : 52;
        int textX = rtl ? body.X + ident - 8 : body.X + ident;
        int textW = Math.Max(24, (Selected && !narrow ? Width - 92 : Width - 44) - textX);
        if (rtl) textX = Math.Max(body.X + (compact ? 36 : 44), body.Right - ident - textW);
        using (StringFormat tf = new StringFormat())
        {
            tf.Trimming = StringTrimming.EllipsisCharacter; tf.FormatFlags = StringFormatFlags.NoWrap;
            if (rtl) { tf.Alignment = StringAlignment.Far; tf.FormatFlags |= StringFormatFlags.DirectionRightToLeft; }
            f = Theme.Type(compact ? 9.5f : (narrow ? 10f : 10.5f), Selected ? FontWeight.SemiBold : FontWeight.Regular); // cached, not owned
            using (SolidBrush b = new SolidBrush(Theme.Text))
                g.DrawString(LabelText, f, b, new RectangleF(textX, body.Y + (compact ? 4 : 7), textW, compact ? 18 : 19), tf);
            f = Theme.Caption(compact ? 8.5f : 9f); // cached, not owned
            using (SolidBrush b = new SolidBrush(Theme.Text2))
                g.DrawString(SubText, f, b, new RectangleF(textX, body.Y + (compact ? 23 : 28), textW, compact ? 14 : 15), tf);
        }
        if (Selected && !narrow)
        {
            Rectangle ck = new Rectangle(rtl ? body.X + 44 : Width - 64, body.Y + (body.Height - 20) / 2, 20, 20);
            using (GraphicsPath pp = new GraphicsPath()) { pp.AddEllipse(ck); using (SolidBrush b = new SolidBrush(Theme.Accent)) g.FillPath(b, pp); }
            // Pen check: "test" glyph (U+E73E) is check+dot — muddy at 20px.
            using (Pen pen = new Pen(Theme.OnAccent, 2f)) { pen.LineJoin = LineJoin.Round; pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; g.DrawLines(pen, rtl ? new Point[] { new Point(ck.X + 15, ck.Y + 10), new Point(ck.X + 11, ck.Y + 14), new Point(ck.X + 5, ck.Y + 6) } : new Point[] { new Point(ck.X + 5, ck.Y + 10), new Point(ck.X + 9, ck.Y + 14), new Point(ck.X + 15, ck.Y + 6) }); }
        }
        int tbSize = compact ? 28 : 32;
        Rectangle tb = new Rectangle(rtl ? body.X + 4 : Width - (tbSize + 4), body.Y + (body.Height - tbSize) / 2, tbSize, tbSize);
        if (hoverDel)
        {
            using (GraphicsPath pp = Theme.RoundRect(tb.X, tb.Y, tb.Width, tb.Height, Theme.RadBtn))
            using (SolidBrush b = new SolidBrush(Theme.ErrWeak)) g.FillPath(b, pp);
        }
        Color tc = hoverDel ? Theme.Err : Theme.Text2;
        Icons.Draw(g, "trash", new RectangleF(tb.X + (tb.Width - 16) / 2f, tb.Y + (tb.Height - 16) / 2f, 16, 16), tc, 1.8f);
    }
}


// Panel that scrolls by wheel but never shows the old Windows scroll bars.
class FlatScrollPanel : Panel
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool ShowScrollBar(IntPtr hWnd, int wBar, bool bShow);
    public FlatScrollPanel() { AutoScroll = true; }
    void HideBars() { try { if (IsHandleCreated) ShowScrollBar(Handle, 3, false); } catch { } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); HideBars(); }
    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); HideBars(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); HideBars(); }
}

static class UiFix
{
    public static void Fix(Control root)
    {
        try
        {
            System.Reflection.MethodInfo m = typeof(Control).GetMethod("SetStyle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (m != null)
            {
                object allPaint = Enum.Parse(m.GetParameters()[0].ParameterType, "AllPaintingInWmPaint");
                object dbl = Enum.Parse(m.GetParameters()[0].ParameterType, "DoubleBuffer");
                m.Invoke(root, new object[] { allPaint, true });
                m.Invoke(root, new object[] { dbl, true });
            }
        }
        catch { }
        try
        {
            foreach (Control c in root.Controls)
            {
                if (c is Label) { try { c.BackColor = Color.Transparent; } catch { } }
                Fix(c);
            }
        }
        catch { }
    }
}

// Compact form: host window. Owns Mini form, tray icon, timers, AppState.
class CompactForm : Form
{
    StateService svc = new StateService();
    AppState S { get { return svc.S; } }
    MiniForm mini;
    DashboardForm dash;
    // (settings live on the shell's Settings page since Task 6)
    bool startDash;
    NotifyIcon tray;
    System.Windows.Forms.Timer tickTimer, uiTimer;
    bool busy, elevated, exitApp;
    bool refreshQueued;
    // Host-owned transient feedback (single source for the notice bars).
    string feedbackText = "";
    string feedbackKind = ""; // "ok" | "warn" | "err" | ""
    int feedbackAt = 0;
    ToolStripMenuItem miToggleItem;

    StatusChip chipStatus;
    InfoBar noteBar, errBar;
    Label lblTimer, lblServer, lblDown, lblUp, lblPing, lblIP, lblReg, lblDetail, lblSession, lblAccount;
    PowerToggle power;
    FluentButton btnRestore, btnRecheck, btnTestLink, bShowAdd;
    public AddAccountDialog addDlg;
    Panel accList;
    Panel modeDashboard, modeCompact, modeMini;
    Dictionary<string, object> settings;
    readonly List<Action> langRefreshers = new List<Action>();
    LangSwitch langSwitch;
    string modeDashText, modeCompactText, modeMiniText; // live mode-cell texts (paint closures read fields)
    public CompactForm(bool elevatedFlag, bool startMini, bool startDashFlag)
    {
        elevated = elevatedFlag; S.Elevated = elevatedFlag; startDash = startDashFlag;
        settings = AtlanCore.LoadSettings();

        Text = "Atlan Breaker";
        StartPosition = FormStartPosition.Manual;
        int sx = AtlanCore.GetInt(settings, "compact_x", -1), sy = AtlanCore.GetInt(settings, "compact_y", -1);
        if (sx >= 0) Location = new Point(sx, sy); else StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(420, 1016);
        MinimumSize = new Size(400, 976);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Theme.Bg;
        Font = Theme.Font(11, FontStyle.Regular);
        ApplyFormDirection(this);

        // header
        Panel header = new Panel(); header.Dock = DockStyle.Top; header.Height = 58; header.BackColor = Theme.SideBg;
        header.Paint += delegate(object ss, PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Theme.StrokeStrong)) e.Graphics.FillRectangle(b, 0, header.Height - 1, header.Width, 1);
        };
        LogoPicture mark = new LogoPicture(); mark.Mono = true; mark.Location = new Point(16, 14); mark.Size = new Size(56, 32); mark.BackColor = Color.Transparent;
        header.Controls.Add(mark);
        Label name = new Label(); name.Text = UiText.AppTitle; name.Font = Theme.FontAuto(name.Text, 14, FontStyle.Bold); name.ForeColor = Theme.Text;
        name.Location = new Point(80, 8); name.AutoSize = true; header.Controls.Add(name);
        langRefreshers.Add(delegate { name.Text = UiText.AppTitle; name.Font = Theme.FontAuto(name.Text, 14, FontStyle.Bold); });
        Label tag = new Label(); tag.Text = AtlanCore.DnsHost; tag.Font = Theme.Font(9, FontStyle.Regular); tag.ForeColor = Theme.Text2;
        tag.Location = new Point(80, 34); tag.AutoSize = true; header.Controls.Add(tag);
        Controls.Add(header);

        int y = 74;
        // status chip + timer
        chipStatus = new StatusChip(); chipStatus.Location = new Point(20, y); chipStatus.Size = new Size(276, 30);
        chipStatus.SetState(S.IsOn, S.AnyOn, S.HasAdapters);
        Controls.Add(chipStatus);

        lblTimer = new Label(); lblTimer.Text = "00:00:00"; lblTimer.Font = Theme.Font(11, FontStyle.Regular); lblTimer.ForeColor = Theme.Text2;
        lblTimer.Location = new Point(308, y + 5); lblTimer.AutoSize = true; Controls.Add(lblTimer);

        // power
        power = new PowerToggle(); power.Size = new Size(156, 156); power.Location = new Point(420 / 2 - 78, y + 44);
        power.Click += delegate { TogglePower(); };
        Controls.Add(power);

        lblServer = new Label(); lblServer.Text = "Atlan DNS - " + AtlanCore.DnsHost; lblServer.Font = Theme.Font(10, FontStyle.Regular); lblServer.ForeColor = Theme.Text2;
        lblServer.Location = new Point(20, y + 208); lblServer.Size = new Size(380, 20); lblServer.TextAlign = ContentAlignment.MiddleCenter; lblServer.AutoEllipsis = true; Controls.Add(lblServer);

        // stats row
        FluentCard stats = new FluentCard(); stats.Location = new Point(20, y + 234); stats.Size = new Size(380, 94);
        Panel div1 = new Panel(); div1.Location = new Point(128, 16); div1.Size = new Size(1, 54); div1.BackColor = Theme.Stroke; stats.Controls.Add(div1);
        Panel div2 = new Panel(); div2.Location = new Point(254, 16); div2.Size = new Size(1, 54); div2.BackColor = Theme.Stroke; stats.Controls.Add(div2);
        Label capDownC = null, capUpC = null, capPingC = null;
        lblDown = StatCol(stats, 14, UiText.Download, Theme.AccentText, "download", out capDownC);
        lblUp = StatCol(stats, 140, UiText.Upload, Theme.Violet, "upload", out capUpC);
        lblPing = StatCol(stats, 266, UiText.Latency, Theme.Ok, "latency", out capPingC);
        langRefreshers.Add(delegate { SetCap(capDownC, UiText.Download); SetCap(capUpC, UiText.Upload); SetCap(capPingC, UiText.Latency); });
        Controls.Add(stats);

        // IP row
        y = y + 326;
        // account card (ui-ux-pro-max forms: heading, labeled field, helper text,
        // inline feedback; accounts as selectable rows, not a system dropdown)
        FluentCard accCard = new FluentCard(); accCard.Location = new Point(20, y); accCard.Size = new Size(380, 288); accCard.Title = UiText.Accounts;
        langRefreshers.Add(delegate { accCard.Title = UiText.Accounts; accCard.Invalidate(); });
        Controls.Add(accCard);
        lblAccount = new Label(); lblAccount.Text = ""; lblAccount.Font = Theme.FontAuto("", 9.5f, FontStyle.Regular); lblAccount.ForeColor = Theme.Text2; lblAccount.Location = new Point(16, 44); lblAccount.AutoSize = true; lblAccount.AutoEllipsis = true; lblAccount.BackColor = Theme.Card; accCard.Controls.Add(lblAccount);
        accList = new FlatScrollPanel(); accList.Location = new Point(14, 62); accList.Size = new Size(352, 92); accList.BackColor = Theme.Card; accCard.Controls.Add(accList);
        Label capLink = new Label(); capLink.Text = UiText.AccountLink; capLink.Font = Theme.FontAuto(capLink.Text, 9.5f, FontStyle.Bold); capLink.ForeColor = Theme.Text; capLink.Location = new Point(16, 160); capLink.AutoSize = true; capLink.BackColor = Theme.Card; accCard.Controls.Add(capLink);
        langRefreshers.Add(delegate { SetCap(capLink, UiText.AccountLink); });
        bShowAdd = new FluentButton(); bShowAdd.Text = UiText.AddAccount; bShowAdd.Variant = FluentButtonVariant.Accent; bShowAdd.IconKind = "add"; bShowAdd.Location = new Point(16, 182); bShowAdd.Size = new Size(348, 36);
        bShowAdd.Click += delegate { ShowAddDialog(); }; accCard.Controls.Add(bShowAdd);
        langRefreshers.Add(delegate { bShowAdd.Text = UiText.AddAccount; });
        Label helpLink = new Label(); helpLink.Text = UiText.ConnectCaption; helpLink.Font = Theme.FontAuto(helpLink.Text, 8.5f, FontStyle.Regular); helpLink.ForeColor = Theme.Text2; helpLink.Location = new Point(16, 222); helpLink.AutoSize = true; helpLink.BackColor = Theme.Card; accCard.Controls.Add(helpLink);
        langRefreshers.Add(delegate { SetCap(helpLink, UiText.ConnectCaption); });
        btnTestLink = new FluentButton(); btnTestLink.Text = UiText.TestConn; btnTestLink.IconKind = "test"; btnTestLink.Variant = FluentButtonVariant.Standard; btnTestLink.Location = new Point(16, 240); btnTestLink.Size = new Size(348, 30);
        btnTestLink.Click += delegate { RunTestUi(); }; accCard.Controls.Add(btnTestLink);
        noteBar = new InfoBar(); noteBar.Location = new Point(20, y + 292); noteBar.Size = new Size(380, 36); Controls.Add(noteBar);
        y = y + 328;
        Label capIP = new Label(); capIP.Text = UiText.PublicIP; capIP.Font = Theme.FontAuto(capIP.Text, 10, FontStyle.Bold); capIP.ForeColor = Theme.Text2; capIP.Location = new Point(20, y); capIP.AutoSize = true; Controls.Add(capIP);
        langRefreshers.Add(delegate { SetCap(capIP, UiText.PublicIP); });
        lblIP = new Label(); lblIP.Text = "..."; lblIP.Font = Theme.Font(14, FontStyle.Bold); lblIP.ForeColor = Theme.Text; lblIP.Location = new Point(20, y + 20); lblIP.Size = new Size(188, 28); lblIP.AutoEllipsis = true; Controls.Add(lblIP);
        lblReg = new Label(); lblReg.Text = ""; lblReg.Font = Theme.FontAuto("", 9.5f, FontStyle.Regular); lblReg.ForeColor = Theme.Text2; lblReg.Location = new Point(20, y + 46); lblReg.AutoSize = true; Controls.Add(lblReg);
        btnRecheck = new FluentButton(); btnRecheck.Text = UiText.ReRegister; btnRecheck.IconKind = "refresh"; btnRecheck.Variant = FluentButtonVariant.Standard; btnRecheck.Location = new Point(208, y + 22); btnRecheck.Size = new Size(192, 36);
        btnRecheck.Click += delegate { QueueRefresh(true); }; Controls.Add(btnRecheck);

        lblSession = new Label(); lblSession.Text = UiText.Traffic + ": -"; lblSession.Font = Theme.FontAuto(lblSession.Text, 9.5f, FontStyle.Regular); lblSession.ForeColor = Theme.Text2;
        lblSession.Location = new Point(20, y + 66); lblSession.AutoSize = true; Controls.Add(lblSession);

        btnRestore = new FluentButton(); btnRestore.Text = UiText.Restore; btnRestore.IconKind = "restore"; btnRestore.Variant = FluentButtonVariant.Standard;
        btnRestore.Location = new Point(20, y + 88); btnRestore.Size = new Size(380, 36);
        btnRestore.Click += delegate { RestoreDns(); }; Controls.Add(btnRestore);

        lblDetail = new Label(); lblDetail.Font = Theme.FontAuto(S.Detail, 9, FontStyle.Regular); lblDetail.ForeColor = Theme.Text2;
        lblDetail.Location = new Point(20, y + 132); lblDetail.Size = new Size(380, 22); lblDetail.TextAlign = ContentAlignment.MiddleLeft; lblDetail.AutoEllipsis = true; Controls.Add(lblDetail);
        errBar = new InfoBar(); errBar.Location = new Point(20, y + 154); errBar.Size = new Size(380, 36); Controls.Add(errBar);

        // mode bar: Dashboard, Compact and Mini share one AppState
        Panel modes = new Panel(); modes.Location = new Point(12, ClientSize.Height - 54); modes.Size = new Size(396, 38); modes.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        modeDashText = UiText.Dashboard; modeCompactText = UiText.Compact; modeMiniText = UiText.Mini;
        modeDashboard = ModeCell(modes, 0, UiText.Dashboard, false, 156);
        modeDashboard.Click += delegate { ShowDashboard(); };
        modeCompact = ModeCell(modes, 160, UiText.Compact, true, 128);
        modeCompact.Click += delegate { FocusCompact(); };
        modeMini = ModeCell(modes, 292, UiText.Mini, false, 104);
        modeMini.Click += delegate { ShowMini(); };
        langRefreshers.Add(delegate
        {
            modeDashText = UiText.Dashboard; modeCompactText = UiText.Compact; modeMiniText = UiText.Mini;
            if (modeDashboard != null) modeDashboard.Invalidate();
            if (modeCompact != null) modeCompact.Invalidate();
            if (modeMini != null) modeMini.Invalidate();
        });
        Controls.Add(modes);

        // note about elevation (bottom-left small, above modes is crowded: put in header tooltip area)
        Label note = new Label(); note.Text = elevated ? UiText.AdminStatusOn : UiText.AdminHint;
        note.Font = Theme.FontAuto(note.Text, 8.5f, FontStyle.Regular); note.ForeColor = Theme.Text2; note.Location = new Point(20, ClientSize.Height - 72); note.AutoSize = true; note.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        Controls.Add(note);
        langRefreshers.Add(delegate { SetCap(note, elevated ? UiText.AdminStatusOn : UiText.AdminHint); });

        // header gear button (settings) — top-right of header
        FluentButton btnGear = new FluentButton();
        btnGear.Text = ""; btnGear.Variant = FluentButtonVariant.Subtle; btnGear.IconKind = "gear";
        btnGear.Location = new Point(ClientSize.Width - 52, 11); btnGear.Size = new Size(36, 36);
        btnGear.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnGear.Click += delegate { ShowSettings(); };
        header.Controls.Add(btnGear);
        btnGear.BringToFront();

        langSwitch = new LangSwitch();
        langSwitch.Location = new Point(ClientSize.Width - 52 - 8 - 92, 15);
        langSwitch.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        langSwitch.LangChanged += delegate { ApplyLanguage(); };
        header.Controls.Add(langSwitch);
        langSwitch.BringToFront();
        langRefreshers.Add(delegate { btnTestLink.Text = UiText.TestConn; btnRecheck.Text = UiText.ReRegister; btnRestore.Text = UiText.Restore; });

        // tray
        tray = new NotifyIcon();
        tray.Text = "Atlan Breaker";
        try { string ico = Path.Combine(AtlanCore.ExeDir, "icon.ico"); tray.Icon = File.Exists(ico) ? new Icon(ico) : SystemIcons.Application; }
        catch { tray.Icon = SystemIcons.Application; }
        tray.Visible = true;
        ContextMenuStrip menu = new ContextMenuStrip();
        ToolStripMenuItem miCompact = new ToolStripMenuItem(UiText.Compact, null, delegate { ShowCompactFromTray(); });
        ToolStripMenuItem miDash = new ToolStripMenuItem(UiText.Dashboard, null, delegate { ShowDashboard(); });
        ToolStripMenuItem miMini = new ToolStripMenuItem(UiText.Mini, null, delegate { ShowMini(); });
        ToolStripMenuItem miSettings = new ToolStripMenuItem(UiText.SettingsTitle, null, delegate { ShowSettings(); });
        ToolStripMenuItem miToggle = new ToolStripMenuItem(UiText.TurnOn, null, delegate { TogglePower(); });
        miToggleItem = miToggle;
        menu.Items.Add(miCompact); menu.Items.Add(miDash); menu.Items.Add(miMini); menu.Items.Add(miSettings); menu.Items.Add(miToggle);
        menu.Items.Add("-");
        ToolStripMenuItem miExit = new ToolStripMenuItem(UiText.Exit, null, delegate { exitApp = true; Close(); });
        menu.Items.Add(miExit);
        tray.ContextMenuStrip = menu;
        langRefreshers.Add(delegate
        {
            miCompact.Text = UiText.Compact; miDash.Text = UiText.Dashboard; miMini.Text = UiText.Mini;
            miSettings.Text = UiText.SettingsTitle; miToggle.Text = S.IsOn ? UiText.TurnOff : UiText.TurnOn; miExit.Text = UiText.Exit;
        });
        tray.DoubleClick += delegate { ShowCompactFromTray(); };

        UiFix.Fix(this);
        mini = new MiniForm(this);
        dash = new DashboardForm(this);

        S.Changed += delegate { if (IsHandleCreated) BeginInvoke(new Action(UpdateUi)); };

        errBar.Dismissed += delegate { ClearFeedback(); UpdateUi(); };

        uiTimer = new System.Windows.Forms.Timer(); uiTimer.Interval = 1000;
        uiTimer.Tick += delegate
        {
            lblTimer.Text = S.DurationText;
            if (feedbackKind == "ok" && feedbackText.Length > 0 && Environment.TickCount - feedbackAt >= 6000)
            {
                feedbackText = ""; feedbackKind = "";
                ApplyNotice();
            }
        };
        uiTimer.Start();

        tickTimer = new System.Windows.Forms.Timer(); tickTimer.Interval = 3000;
        tickTimer.Tick += delegate { QueueRefresh(false); };
        tickTimer.Start();

        KeyPreview = true;
        KeyDown += Compact_KeyDown;
        Load += delegate
        {
            UpdateUi();
            QueueRefresh(false);
            if (startDash || startMini) Hide();
        };
        Shown += delegate
        {
            ThemeDwm.RoundWindowCorners(this);
            Theme.FadeIn(this);
            if (startDash) ShowDashboard();
            else if (startMini) ShowMini();
        };
        FormClosing += Compact_FormClosing;
        Resize += delegate { if (WindowState == FormWindowState.Minimized) HideToTray(); };
    }

    // Segmented cell: instant selected/unselected paint. Mode switches hand
    // off to another form, whose FadeIn covers the transition (no per-cell fade).
    Panel ModeCell(Panel parent, int x, string text, bool on, int w)
    {
        Panel p = new Panel(); p.Location = new Point(x, 0); p.Size = new Size(w, 38); p.Cursor = Cursors.Hand;
        p.BackColor = Color.Transparent;
        string cellText = text; // initial; paint reads live fields after first refresh
        p.Paint += delegate(object ss, PaintEventArgs e)
        {
            string live = x == 0 ? modeDashText : (x == 160 ? modeCompactText : modeMiniText);
            if (string.IsNullOrEmpty(live)) live = cellText;
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rr = new Rectangle(1, 1, p.Width - 2, p.Height - 2);
            Color fill = on ? Theme.AccentWeak : Color.Transparent;
            Color edge = on ? Theme.Accent : Theme.Stroke;
            using (GraphicsPath gp = Theme.RoundRect(rr.X, rr.Y, rr.Width, rr.Height, Theme.RadSegCell))
            {
                if (fill.A > 0) { using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, gp); }
                using (Pen pen = new Pen(edge)) g.DrawPath(pen, gp);
            }
            Font f = Theme.FontAuto(live, 11, on ? FontStyle.Bold : FontStyle.Regular); // cached, not owned
            Color txc = on ? Theme.AccentText : Theme.Text2;
            using (SolidBrush b = new SolidBrush(txc))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap; sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(live, f, b, p.ClientRectangle, sf);
            }
        };
        parent.Controls.Add(p);
        return p;
    }

    // Sets label text only; the label's explicit Font (weight) is preserved.
    public static void SetCap(Label c, string t) { if (c == null) return; c.Text = t; }

    Label StatCol(Panel parent, int x, string cap, Color col, string iconKind, out Label capOut)
    {
        // Compact 3-col row: 24px tile with vector icon + stacked caption/value below.
        int tx = x;
        {
            Panel tile = new Panel(); tile.Location = new Point(x, 6); tile.Size = new Size(24, 24); tile.BackColor = Color.Transparent;
            tile.Paint += delegate(object ss, PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundRect(0, 0, tile.Width - 1, tile.Height - 1, Theme.RadTile))
                using (SolidBrush b = new SolidBrush(tileTint(iconKind))) g.FillPath(b, gp);
                Icons.Draw(g, iconKind, new RectangleF(4, 4, 16, 16), col, 1.8f);
            };
            parent.Controls.Add(tile);
            tx = x;
        }
        Label c = new Label(); c.Text = cap; c.Font = Theme.FontAuto(c.Text, 8.5f, FontStyle.Regular); c.ForeColor = Theme.Text2; c.Location = new Point(tx, 36); c.AutoSize = false; c.Size = new Size(108, 16); c.AutoEllipsis = true; c.BackColor = Theme.Card; parent.Controls.Add(c);
        Label v = new Label(); v.Text = "-"; v.Font = Theme.Font(14, FontStyle.Bold); v.ForeColor = col; v.Location = new Point(tx, 54); v.AutoSize = false; v.Size = new Size(108, 24); v.BackColor = Theme.Card; v.AutoEllipsis = true; parent.Controls.Add(v);
        capOut = c;
        return v;
    }
    static Color tileTint(string kind)
    {
        if (kind == "upload") return Theme.Tint(Theme.Violet, 38);
        if (kind == "latency") return Theme.Tint(Theme.Ok, 38);
        return Theme.AccentWeak;
    }

    void Compact_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.Enter) { TogglePower(); e.Handled = true; }
        else if (e.Control && e.KeyCode == Keys.D1) { FocusCompact(); e.Handled = true; }
        else if (e.Control && e.KeyCode == Keys.D0) { ShowDashboard(); e.Handled = true; }
        else if (e.Control && e.KeyCode == Keys.D3) { ShowMini(); e.Handled = true; }
    }

    public void QueueRefresh(bool announce)
    {
        if (refreshQueued) return;
        refreshQueued = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { svc.RefreshAll(announce); }
            catch (Exception ex) { S.Error = ex.Message; }
            refreshQueued = false;
            S.Raise();
        });
    }

    void UpdateUi()
    {
        bool on = S.IsOn, any = S.AnyOn;
        power.IsOn = on; power.Busy = busy; power.SetPulse(on && !busy); power.Invalidate();

        chipStatus.SetState(on, any, S.HasAdapters);
        lblTimer.Text = S.DurationText;
        lblDown.Text = S.DownMbps < 0 ? "-" : S.DownMbps.ToString("0.0") + " Mbps";
        lblUp.Text = S.UpMbps < 0 ? "-" : S.UpMbps.ToString("0.0") + " Mbps";
        lblPing.Text = S.Ping < 0 ? "-" : S.Ping + " ms";
        lblIP.Text = S.PublicIP ?? UiText.NotFound; lblIP.Font = Theme.FontAuto(lblIP.Text, lblIP.Font.Size, lblIP.Font.Style); lblIP.AutoEllipsis = true;
        lblReg.Text = UiText.MapServiceMessage(S.RegMsg); lblReg.Font = Theme.FontAuto(lblReg.Text, lblReg.Font.Size, lblReg.Font.Style);
        lblDetail.Text = S.Detail; lblDetail.Font = Theme.FontAuto(lblDetail.Text, lblDetail.Font.Size, lblDetail.Font.Style); lblDetail.AutoEllipsis = true;
        ApplyNotice();
        lblSession.Text = UiText.Traffic + ": " + FormatBytes(S.SessionBytes) + (S.Since.HasValue ? "  -  " + S.Since.Value.ToString("HH:mm") : ""); lblSession.Font = Theme.FontAuto(lblSession.Text, lblSession.Font.Size, lblSession.Font.Style);
        lblAccount.Text = UiText.AccountLabelText(S.AccountLabel); lblAccount.Font = Theme.FontAuto(lblAccount.Text, lblAccount.Font.Size, lblAccount.Font.Style);
        SyncAccountCombo();
        if (miToggleItem != null) miToggleItem.Text = on ? UiText.TurnOff : UiText.TurnOn;
        btnRestore.Enabled = !busy;
        btnRecheck.Enabled = !busy;
        tray.Text = "Atlan Breaker - " + UiText.StatusFull(on, any, S.HasAdapters);
        if (mini != null) mini.UpdateFromState();
        if (dash != null) dash.UpdateFromState();
    }

    public static string FormatBytes(long b)
    {
        if (b < 1024) return b + " B";
        if (b < 1024 * 1024) return (b / 1024.0).ToString("0.0") + " KB";
        if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString("0.0") + " MB";
        return (b / 1073741824.0).ToString("0.00") + " GB";
    }

    void SetBusyUi(bool b)
    {
        busy = b; S.Busy = b;
        power.Busy = b; power.Invalidate();
        btnRestore.Enabled = !b; btnRecheck.Enabled = !b;
        Cursor = b ? Cursors.WaitCursor : Cursors.Default;
    }

    // ---- host feedback (single source for compact + dashboard notice bars) ----
    public void SetFeedback(string text, string kind)
    {
        feedbackText = text ?? "";
        feedbackKind = (kind == "ok" || kind == "warn" || kind == "err") ? kind : "";
        feedbackAt = Environment.TickCount;
        ApplyNotice();
    }

    public void ClearFeedback()
    {
        feedbackText = "";
        feedbackKind = "";
        S.Error = "";
        ApplyNotice();
    }

    public string FeedbackText { get { return feedbackText; } }
    public string FeedbackKind { get { return feedbackKind; } }
    public bool HasNotice { get { return NoticeMessage.Trim().Length > 0; } }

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

    public void ApplyNotice()
    {
        if (errBar == null) return;
        string msg = NoticeMessage;
        string kind = NoticeKind;
        if (msg.Length == 0 || kind.Length == 0) errBar.Clear();
        else if (kind == "err") errBar.ShowError(msg);
        else if (kind == "warn") errBar.ShowWarn(msg);
        else errBar.ShowOk(msg);
        if (dash != null) dash.PushNotice();
    }

    // Sets the settings theme, applies it live everywhere, saves.
    public void ToggleThemeTo(ThemeMode mode)
    {
        settings["theme"] = Theme.ModeKey(mode);
        ApplyThemeModeLive(mode);
        SaveSettingsNow();
        if (langSwitch != null) langSwitch.Invalidate();
    }

    public void RefreshUi() { UpdateUi(); }

    void SyncAccountCombo()
    {
        if (accList == null) return;
        try
        {
            accList.Controls.Clear();
            if (svc.Accounts.Count == 0)
            {
                Label none = new Label(); none.Text = UiText.NoAccountYet; none.Font = Theme.FontAuto(none.Text, 9.5f, FontStyle.Regular); none.ForeColor = Theme.Text2; none.Location = new Point(4, 14); none.AutoSize = true; none.BackColor = Theme.Card; accList.Controls.Add(none);
            }
            else
            {
                int top = 0;
                for (int i = 0; i < svc.Accounts.Count; i++)
                {
                    int idx = i;
                    AccountRow row = new AccountRow();
                    row.Index = idx;
                    row.LabelText = UiText.AccountRowLabel(idx + 1);
                    row.SubText = AtlanCore.ShortToken(svc.Accounts[idx]);
                    row.Selected = idx == svc.ActiveAccount;
                    row.Location = new Point(0, top); row.Size = new Size(332, 44);
                    row.Pick += delegate { if (svc.SwitchAccount(idx)) { ClearFeedback(); SetFeedback(UiText.MapServiceMessage("Account switched."), "ok"); QueueRefresh(true); } };
                    row.Delete += delegate { if (svc.ActiveAccount != idx) { int cur = svc.ActiveAccount; if (svc.SwitchAccount(idx)) { svc.RemoveActiveAccount(); if (svc.Accounts.Count > 0) svc.SwitchAccount(Math.Min(cur, svc.Accounts.Count - 1)); } } else svc.RemoveActiveAccount(); ClearFeedback(); SetFeedback(UiText.MapServiceMessage("Account removed."), "ok"); QueueRefresh(true); };
                    accList.Controls.Add(row);
                    top += 50;
                }
            }
        }
        finally { }
    }

    public void ShowAddDialog()
    {
        if (addDlg == null || addDlg.IsDisposed) addDlg = new AddAccountDialog(this);
        addDlg.ResetForShow();
        if (addDlg.ShowDialog(this) == DialogResult.OK)
        {
            ClearFeedback();
            SetFeedback(UiText.MapServiceMessage("Account added and selected."), "ok");
            QueueRefresh(true);
        }
    }

    void RunTestUi()
    {
        if (busy) return;
        btnTestLink.Enabled = false;
        ClearFeedback();
        SetFeedback(UiText.TestConn + "…", "warn");
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool ok = svc.RunConnectionTest();
            BeginInvoke(new Action(delegate { btnTestLink.Enabled = true; SetFeedback(UiText.MapServiceMessage(S.TestMsg ?? ""), ok ? "ok" : "err"); UpdateUi(); }));
        });
    }

    // Shared power logic used by Compact power button, Mini power button, tray menu.
    public void TogglePower()
    {
        if (busy) return;
        if (S.IsOn) { RestoreDns(); return; } // power off = restore previous DNS
        ClearFeedback();
        // turn on
        if (!AtlanCore.IsAdmin())
        {
            using (AdminGateDialog gate = new AdminGateDialog(this))
            {
                if (gate.ShowDialog(this) == DialogResult.OK) AtlanCore.ElevateMe();
                else { S.Error = "Administrator approval was not given. DNS was not changed."; S.Raise(); }
            }
            return;
        }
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
            catch (Exception ex) { S.Error = ex.Message; }
            svc.RefreshAll(false);
            BeginInvoke(new Action(delegate { SetBusyUi(false); UpdateUi(); }));
            S.Raise();
        });
    }

    public void RestoreDns()
    {
        if (busy) return;
        ClearFeedback();
        if (!AtlanCore.IsAdmin())
        {
            using (AdminGateDialog gate = new AdminGateDialog(this))
            {
                if (gate.ShowDialog(this) == DialogResult.OK) AtlanCore.ElevateMe();
                else { S.Error = "Administrator approval was not given. DNS was not changed."; S.Raise(); }
            }
            return;
        }
        SetBusyUi(true); S.Error = "";
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { AtlanCore.RestoreAll(AtlanCore.ListAdapters()); }
            catch (Exception ex) { S.Error = ex.Message; }
            svc.RefreshAll(false);
            BeginInvoke(new Action(delegate { SetBusyUi(false); UpdateUi(); }));
            S.Raise();
        });
    }

    public void ShowMini()
    {
        if (dash != null && dash.Visible) dash.Hide();
        mini.ApplySavedPos();
        mini.Show();
        mini.BringToFront();
        Hide();
    }

    public void ShowDashboard()
    {
        if (mini.Visible) mini.Hide();
        dash.ShowPage(ShellPage.Dashboard);
        dash.ApplySavedPos();
        dash.Show();
        dash.BringToFront();
        dash.Activate();
        Hide();
    }

    public void FocusCompact()
    {
        if (mini.Visible) mini.Hide();
        if (dash != null && dash.Visible) dash.Hide();
        Show();
        WindowState = FormWindowState.Normal;
        BringToFront(); Activate();
    }

    public void ShowSettings()
    {
        if (mini.Visible) mini.Hide();
        dash.ShowPage(ShellPage.Settings);
        dash.ApplySavedPos();
        dash.Show();
        dash.BringToFront();
        dash.Activate();
        Hide();
    }

    public Dictionary<string, object> Settings
    {
        get { return settings; }
    }

    public void SaveSettingsNow()
    {
        try { AtlanCore.SaveSettings(settings); } catch { }
    }

    public static void ApplyFormDirection(Form f, bool mirror)
    {
        if (f == null) return;
        if (!mirror)
        {
            try { f.RightToLeft = RightToLeft.No; f.RightToLeftLayout = false; } catch { }
            return;
        }
        ApplyFormDirectionWalk(f);
    }

    public static void ApplyFormDirection(Form f)
    {
        ApplyFormDirection(f, true);
    }

    static void ApplyFormDirectionWalk(Form f)
    {
        if (f == null) return;
        try
        {
            f.RightToLeft = UiText.IsFa ? RightToLeft.Yes : RightToLeft.No;
            f.RightToLeftLayout = UiText.IsFa;
        }
        catch { }
        // Container mirroring: every descendant container flips its child
        // x-coords in FA so nested labels/buttons/cards read RTL too.
        // Skips: FlatScrollPanel (scroll-viewport rows stay LTR-identical,
        // x=0 full-width anyway), AccountRow (own paint handles mirroring),
        // LangSwitch (fixed in both modes), FluentTextBox (TextBox layout:
        // flipping moves caret/scroll in unexpected ways), track/barFill
        // pair in Perf card (barFill width-set rides the track's left edge;
        // nested flip would anchor it right and grow rightwards — visually
        // wrong for a progress bar). Hand-painted children (glyphs, icons,
        // charts) have no child controls, so the flip is a no-op for paint.
        try { ApplyContainerDirection(f); } catch { }
    }

    static void TrySetRtlLayout(Control c, bool on)
    {
        // .NET Framework: RightToLeftLayout lives on Form only (reflection-
        // verified: ScrollableControl/Panel expose RightToLeft but not
        // RightToLeftLayout). Set it when present; harmless no-op otherwise
        // (nested Panels then keep LTR child coords — form-level flip still
        // mirrors the container as a whole, which is the fallback behavior).
        try
        {
            System.Reflection.PropertyInfo pi = c.GetType().GetProperty("RightToLeftLayout");
            if (pi != null && pi.CanWrite) pi.SetValue(c, on, null);
        }
        catch { }
    }

    static void ApplyContainerDirection(Control root)
    {
        foreach (Control c in root.Controls)
        {
            bool skip = c is FlatScrollPanel || c is AccountRow || c is LangSwitch
                || c is System.Windows.Forms.TextBoxBase
                || (c is Panel && !(c is FluentCard) && (c.Name == "track" || c.Name == "barFill"));
            if (!skip && c.Controls.Count > 0)
            {
                // RightToLeftLayout is Form-only in .NET Framework; Panels
                // expose only RightToLeft (ScrollableControl). Set via
                // reflection so the call compiles on Framework csc and the
                // nested flip applies wherever the property exists.
                TrySetRtlLayout(c, UiText.IsFa);
                ApplyContainerDirection(c);
            }
        }
    }

    public void RegisterLangRefresher(Action a)
    {
        if (a != null) langRefreshers.Add(a);
    }

    public int LangRefresherCount { get { return langRefreshers.Count; } }

    // Live language switch: persist, flip RTL on all forms, run every
    // registered refresher, then re-push dynamic state to all forms.
    public void ApplyLanguage()
    {
        settings["lang"] = UiText.IsFa ? "fa" : "en";
        SaveSettingsNow();
        if (langSwitch != null) langSwitch.Invalidate();
        ApplyFormDirection(this);
        if (mini != null) { ApplyFormDirection(mini); mini.Invalidate(true); }
        if (dash != null) { dash.LayoutForLanguage(); dash.Invalidate(true); }
        if (addDlg != null && !addDlg.IsDisposed) { ApplyFormDirection(addDlg); addDlg.Invalidate(true); }
        foreach (Action a in langRefreshers) { try { a(); } catch { } }
        UpdateUi();
    }

    // Live theme switch: capture old->new semantic color map, apply mode,
    // then rewrite exact-match static Back/ForeColors across every open
    // form's control tree. Transparent untouched. Token-driven paints
    // (FluentCard/button/switch) repaint from Theme on Invalidate.
    public void ApplyThemeModeLive(ThemeMode mode)
    {
        List<Form> forms = new List<Form>();
        forms.Add(this);
        if (mini != null) forms.Add(mini);
        if (dash != null) forms.Add(dash);
        if (addDlg != null && !addDlg.IsDisposed) forms.Add(addDlg);
        ApplyThemeModeLiveOn(forms.ToArray(), mode);
    }

    // Static core: apply a theme mode and repaint the given forms.
    public static void ApplyThemeModeLiveOn(Form[] forms, ThemeMode mode)
    {
        if (forms == null) return;
        Dictionary<string, Color> before = Theme.SnapshotColors();
        Theme.ApplyMode(mode);
        Dictionary<Color, Color> map = Theme.SnapshotColorMap(before);
        foreach (Form f in forms) { if (f != null) RefreshThemeColors(f, map); }
    }

    public static void RefreshThemeColors(Control root, Dictionary<Color, Color> map)
    {
        if (root == null || map == null || map.Count == 0) return;
        Color mapped;
        try
        {
            if (root.BackColor.A > 0 && map.TryGetValue(root.BackColor, out mapped) && mapped != root.BackColor)
                root.BackColor = mapped;
            if (root.ForeColor.A > 0 && map.TryGetValue(root.ForeColor, out mapped) && mapped != root.ForeColor)
                root.ForeColor = mapped;
            // FluentTextBox placeholder/text color re-derives from tokens.
            if (root is FluentTextBox)
            {
                FluentTextBox tb = (FluentTextBox)root;
                tb.BackColor = Theme.CardAlt;
                tb.ForeColor = tb.RealText.Length > 0 ? Theme.Text : Theme.Text2;
            }
            if (root is PulseDot)
            {
                PulseDot pd = (PulseDot)root;
                // Dot was captured at construction from a token.
                if (map.TryGetValue(pd.Dot, out mapped)) pd.Dot = mapped;
            }
        }
        catch { }
        try
        {
            foreach (Control c in root.Controls) RefreshThemeColors(c, map);
        }
        catch { }
        try { root.Invalidate(true); } catch { }
    }

    void ShowCompactFromTray()
    {
        if (mini.Visible) mini.Hide();
        if (dash != null && dash.Visible) dash.Hide();
        Show();
        WindowState = FormWindowState.Normal;
        BringToFront(); Activate();
    }

    void HideToTray() { Hide(); }

    void Compact_FormClosing(object sender, FormClosingEventArgs e)
    {
        SaveWindowPos();
        if (!exitApp && e.CloseReason == CloseReason.UserClosing)
        {
            // Close button -> tray (app keeps running). Exit only from tray menu.
            e.Cancel = true;
            Hide();
            return;
        }
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        if (mini != null) mini.Close();
        if (dash != null) dash.Close();
        if (addDlg != null && !addDlg.IsDisposed) addDlg.Close();
        if (tickTimer != null) tickTimer.Stop();
        if (uiTimer != null) uiTimer.Stop();
    }

    public void SaveWindowPos()
    {
        try
        {
            if (WindowState == FormWindowState.Normal) { settings["compact_x"] = Location.X; settings["compact_y"] = Location.Y; }
            if (mini != null && mini.Visible) { settings["mini_x"] = mini.Location.X; settings["mini_y"] = mini.Location.Y; }
            if (dash != null && dash.Visible) { settings["dashboard_x"] = dash.Location.X; settings["dashboard_y"] = dash.Location.Y; }
            settings["last_mode"] = (mini != null && mini.Visible) ? "mini" : ((dash != null && dash.Visible) ? "dashboard" : "compact");
            AtlanCore.SaveSettings(settings);
        }
        catch { }
    }

    public AppState State { get { return S; } }
    public bool IsBusy { get { return busy; } }

    public bool SwitchAccountFrom(int idx)
    {
        if (svc.SwitchAccount(idx)) { ClearFeedback(); SetFeedback(UiText.MapServiceMessage("Account switched."), "ok"); UpdateUi(); return true; }
        return false;
    }

    public bool AddAccountFrom(string link, out string msg)
    {
        bool ok = svc.AddAccountByLink(link, out msg);
        if (ok) UpdateUi();
        return ok;
    }

    public void RunTestFromDashboard()
    {
        if (busy) return;
        ClearFeedback();
        SetFeedback(UiText.TestConn + "…", "warn");
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool ok = svc.RunConnectionTest();
            BeginInvoke(new Action(delegate { SetFeedback(UiText.MapServiceMessage(S.TestMsg ?? ""), ok ? "ok" : "err"); UpdateUi(); }));
        });
    }

    public bool RemoveAccountFrom(int idx)
    {
        if (idx < 0 || idx >= svc.Accounts.Count) return false;
        int cur = svc.ActiveAccount;
        if (idx == cur) { bool r = svc.RemoveActiveAccount(); if (r) { ClearFeedback(); SetFeedback(UiText.MapServiceMessage("Account removed."), "ok"); UpdateUi(); } return r; }
        if (svc.SwitchAccount(idx)) { svc.RemoveActiveAccount(); if (svc.Accounts.Count > 0) svc.SwitchAccount(Math.Min(cur, svc.Accounts.Count - 1)); ClearFeedback(); SetFeedback(UiText.MapServiceMessage("Account removed."), "ok"); UpdateUi(); return true; }
        return false;
    }
    public int AccountCount() { return svc.Accounts.Count; }
    public string AccountToken(int i) { return (i >= 0 && i < svc.Accounts.Count) ? svc.Accounts[i] : null; }
    public int ActiveAccountIndex() { return svc.ActiveAccount; }
}

// Mini floating widget form. Reads the same AppState via host.
class MiniForm : Form
{
    CompactForm host;
    PulseDot dot;
    Label lblName, lblDown, lblUp, lblServer, lblStatusMini;
    PowerToggle power;
    Button btnExpand, btnClose;

    const int WM_NCLBUTTONDOWN = 0xA1; const int HTCAPTION = 0x2;
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    public MiniForm(CompactForm hostForm)
    {
        Load += delegate { UiFix.Fix(this); };

        host = hostForm;
        FormBorderStyle = FormBorderStyle.None;
        ClientSize = new Size(300, 112);
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Card;
        ShowInTaskbar = false;
        CompactForm.ApplyFormDirection(this);

        // FluentCard-like paint: radius Theme.RadMini, Card->CardAlt gradient, Theme.Stroke.
        Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.RoundRect(0, 0, Width - 1, Height - 1, Theme.RadMini))
            {
                using (System.Drawing.Drawing2D.LinearGradientBrush gb = new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle, Theme.CardGradTop, Theme.CardGradBottom, System.Drawing.Drawing2D.LinearGradientMode.Vertical)) g.FillPath(gb, p);
                using (Pen pen = new Pen(Theme.Stroke)) g.DrawPath(pen, p);
            }
        };

        LogoPicture mark = new LogoPicture(); mark.Mono = true; mark.Location = new Point(10, 15); mark.Size = new Size(48, 27); mark.BackColor = Color.Transparent;
        Controls.Add(mark);

        lblName = new Label(); lblName.Text = "Atlan Breaker"; lblName.Font = Theme.Font(10, FontStyle.Bold); lblName.ForeColor = Theme.Text;
        lblName.Location = new Point(64, 8); lblName.AutoSize = true; Controls.Add(lblName);

        dot = new PulseDot(); dot.Location = new Point(66, 33); dot.Size = new Size(10, 10); dot.BackColor = Theme.Card; Controls.Add(dot);

        lblStatusMini = new Label(); lblStatusMini.Text = ""; lblStatusMini.Font = Theme.FontAuto("", 8.5f, FontStyle.Regular); lblStatusMini.ForeColor = Theme.Text2;
        lblStatusMini.Location = new Point(80, 31); lblStatusMini.AutoSize = true; Controls.Add(lblStatusMini);

        power = new PowerToggle(); power.Size = new Size(38, 38); power.Location = new Point(204, 10);
        power.Click += delegate { host.TogglePower(); };
        Controls.Add(power);

        btnExpand = MiniGlyph(this, 248, "Expand", delegate { host.FocusCompact(); });
        btnClose = MiniGlyph(this, 274, "X", delegate { host.SaveWindowPos(); Hide(); if (!host.Visible) host.SaveWindowPos(); });

        Label capDownM = null, capUpM = null, capSrvM = null;
        lblDown = MiniStat(this, 14, UiText.Download, Theme.AccentText, out capDownM);
        lblUp = MiniStat(this, 118, UiText.Upload, Theme.Violet, out capUpM);

        lblServer = new Label(); lblServer.Text = AtlanCore.DnsHost; lblServer.Font = Theme.Font(8.5f, FontStyle.Bold); lblServer.ForeColor = Theme.Text;
        lblServer.Location = new Point(204, 68); lblServer.Size = new Size(92, 18); lblServer.AutoEllipsis = true; Controls.Add(lblServer);
        Label capS = new Label(); capS.Text = UiText.Server; capS.Font = Theme.FontAuto(capS.Text, 8.5f, FontStyle.Regular); capS.ForeColor = Theme.Text2;
        capS.Location = new Point(204, 52); capS.AutoSize = true; Controls.Add(capS);
        capSrvM = capS;
        Label capDownF = capDownM, capUpF = capUpM, capSrvF = capSrvM;
        host.RegisterLangRefresher(delegate
        {
            CompactForm.SetCap(capDownF, UiText.Download);
            CompactForm.SetCap(capUpF, UiText.Upload);
            CompactForm.SetCap(capSrvF, UiText.Server);
        });

        Shown += delegate { ThemeDwm.RoundWindowCorners(this); Theme.FadeIn(this); };

        // drag by background areas
        MouseDown += Mini_DragDown;
        foreach (Control c in Controls) { c.MouseDown += Mini_DragDown; }
    }

    Button MiniGlyph(Form parent, int x, string text, EventHandler click)
    {
        FluentButton b = new FluentButton(); b.Text = text == "X" ? "x" : "^"; b.Variant = FluentButtonVariant.Subtle;
        b.Font = Theme.Font(11, FontStyle.Bold); b.Location = new Point(x, 14); b.Size = new Size(24, 24);
        b.Click += click; parent.Controls.Add(b); return b;
    }

    Label MiniStat(Form parent, int x, string cap, Color col, out Label capOut)
    {
        Label c = new Label(); c.Text = cap; c.Font = Theme.FontAuto(c.Text, 8.5f, FontStyle.Regular); c.ForeColor = Theme.Text2; c.Location = new Point(x, 52); c.AutoSize = true; parent.Controls.Add(c);
        Label v = new Label(); v.Text = "-"; v.Font = Theme.Font(15, FontStyle.Bold); v.ForeColor = col; v.Location = new Point(x, 68); v.AutoSize = true; parent.Controls.Add(v);
        capOut = c;
        return v;
    }

    void Mini_DragDown(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (sender == power || sender == btnExpand || sender == btnClose) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }

    public void ApplySavedPos()
    {
        Dictionary<string, object> s = AtlanCore.LoadSettings();
        int x = AtlanCore.GetInt(s, "mini_x", -1), y = AtlanCore.GetInt(s, "mini_y", -1);
        if (x >= 0 && y >= 0)
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            x = Math.Max(wa.Left, Math.Min(x, wa.Right - Width));
            y = Math.Max(wa.Top, Math.Min(y, wa.Bottom - Height));
            Location = new Point(x, y);
        }
        else
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);
        }
        UpdateFromState();
    }

    public void UpdateFromState()
    {
        AppState S = host.State;
        lblDown.Text = S.DownMbps < 0 ? "-" : S.DownMbps.ToString("0.0");
        lblUp.Text = S.UpMbps < 0 ? "-" : S.UpMbps.ToString("0.0");
        // add unit via small labels already fixed; values are Mbps
        lblDown.Text += S.DownMbps < 0 ? "" : " Mbps";
        lblUp.Text += S.UpMbps < 0 ? "" : " Mbps";
        dot.Dot = S.IsOn ? Theme.Ok : (S.AnyOn ? Theme.Warn : Theme.Text2);
        dot.StartStop(S.IsOn);
        lblStatusMini.Text = UiText.StatusShort(S.IsOn, S.AnyOn, S.HasAdapters); lblStatusMini.Font = Theme.FontAuto(lblStatusMini.Text, lblStatusMini.Font.Size, lblStatusMini.Font.Style);
        power.IsOn = S.IsOn; power.Busy = S.Busy; power.SetPulse(S.IsOn && !S.Busy);
        lblName.ForeColor = Theme.Text;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Mini never truly closes the app; hide instead (host tray owns lifetime).
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }
}

// Small sparkline painting real samples from AppState history.
// Traffic chart: two real series (download cyan, upload violet) from AppState history.
class ChartCtrl : Control
{
    public AppState S;
    public ChartCtrl() { TabStop = false; SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true); BackColor = Color.Transparent; }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (Pen grid = new Pen(Theme.Stroke, 1))
            for (int i = 0; i < 4; i++)
            {
                int y = 6 + i * (Height - 14) / 3;
                g.DrawLine(grid, 0, y, Width - 1, y);
            }
        if (S == null || S.HistDown.Count < 2) return;
        DrawSeries(g, S.HistDown, Theme.Accent);
        DrawSeries(g, S.HistUp, Theme.Violet);
    }
    void DrawSeries(Graphics g, List<double> data, Color col)
    {
        double max = 0.01;
        foreach (double v in data) if (v > max) max = v;
        if (S != null) foreach (double v in S.HistUp) if (v > max) max = v;
        if (S != null) foreach (double v in S.HistDown) if (v > max) max = v;
        using (Pen pen = new Pen(col, 2))
        {
            Point prev = new Point(0, 0); bool first = true;
            for (int i = 0; i < data.Count; i++)
            {
                int x = (int)((Width - 1) * i / (data.Count - 1));
                int y = Height - 8 - (int)((data[i] / max) * (Height - 18));
                Point pt = new Point(x, y);
                if (!first) g.DrawLine(pen, prev, pt);
                prev = pt; first = false;
            }
        }
    }
}

// Main shell (replaces the old dashboard + settings windows): sidebar with
// Dashboard/Settings pages, Compact/Mini open their own windows. All state
// comes from the host's shared AppState; actions call host methods.
enum ShellPage { Dashboard, Settings }

class DashboardForm : Form
{
    CompactForm host;
    StatusChip chipStatus;
    InfoBar noticeBarD;
    Label lblTimerD, lblPageTitle, lblPageSub;
    Label lblHeadline, lblHeroSub, lblAdminHint;
    Label lblIpCap, lblIPD, lblRegD;
    Label lblDownVal, lblUpVal, lblPingVal;
    Label legDown, legUp, lblChartMax;
    Label lblHostS, lblSrvIp, lblSrvMs, lblSrvState, lblDetailD;
    Label lblAccD, lblAccTitleD;
    Label lblSideTitle, lblSideTag, lblVerSide;
    FluentButton btnPower, btnRestoreD, btnReRegD, btnAdminAct, btnTestAcc, btnAddAcc, btnAboutAdmin;
    Panel side, topDiv, shieldIconH, shieldIconA;
    Panel accListD;
    Panel barFill;
    ChartCtrl chart;
    ThemeToggle themeToggleD;
    LangSwitch langSwitchD;
    readonly System.Collections.Generic.List<NavItemPanel> navItems = new System.Collections.Generic.List<NavItemPanel>();
    readonly System.Collections.Generic.List<Control> dashControls = new System.Collections.Generic.List<Control>();
    readonly System.Collections.Generic.List<Control> settingsControls = new System.Collections.Generic.List<Control>();
    readonly Dictionary<Control, int> origXs = new Dictionary<Control, int>();
    System.Windows.Forms.Timer uiT;
    ShellPage page = ShellPage.Dashboard;

    // settings page
    ThemeMode selectedMode = ThemeMode.Auto;
    bool syncing;
    Panel segAuto, segLight, segDark;
    FluentSwitch swRemember;
    Label lblSetRem, lblSetApp, lblAdminRow;
    FluentCard cardTheme, cardStartup;

    public DashboardForm(CompactForm hostForm)
    {
        host = hostForm;
        Text = "Atlan Breaker";
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(1080, 672);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Theme.Bg;
        Font = Theme.Body(10f);
        CompactForm.ApplyFormDirection(this, false);

        // ---------------- sidebar ----------------
        side = new Panel(); side.Location = new Point(0, 0); side.Size = new Size(208, 672); side.BackColor = Theme.SideBg;
        side.Paint += delegate(object s, PaintEventArgs e)
        {
            int x = UiText.IsFa ? 0 : side.Width - 1;
            using (SolidBrush b = new SolidBrush(Theme.StrokeStrong)) e.Graphics.FillRectangle(b, x, 0, 1, side.Height);
        };
        Controls.Add(side);
        LogoPicture mark = new LogoPicture(); mark.Mono = false; mark.Location = new Point(16, 12); mark.Size = new Size(176, 52); mark.BackColor = Color.Transparent;
        side.Controls.Add(mark);
        lblSideTitle = Lab(side, 16, 70, UiText.AppTitle, 11, FontWeight.SemiBold, Theme.Text); lblSideTitle.BackColor = Theme.SideBg;
        lblSideTag = Lab(side, 16, 90, UiText.Tagline, 9, FontWeight.Regular, Theme.Text2); lblSideTag.BackColor = Theme.SideBg;
        NavItem(side, 112, UiText.Dashboard, true, delegate { ShowPage(ShellPage.Dashboard); }, "dashboard");
        NavItem(side, 152, UiText.Compact, false, delegate { host.FocusCompact(); }, "compact");
        NavItem(side, 192, UiText.Mini, false, delegate { host.ShowMini(); }, "mini");
        NavItem(side, 232, UiText.SettingsTitle, false, delegate { ShowPage(ShellPage.Settings); }, "settings");
        lblVerSide = Lab(side, 12, 646, UiText.VersionText, 8, FontWeight.Regular, Theme.Text2); lblVerSide.BackColor = Theme.SideBg;
        langSwitchD = new LangSwitch();
        langSwitchD.Location = new Point(12, 616);
        langSwitchD.LangChanged += delegate { host.ApplyLanguage(); };
        side.Controls.Add(langSwitchD);
        themeToggleD = new ThemeToggle();
        themeToggleD.Location = new Point(112, 616);
        themeToggleD.ThemeChanged += delegate(object s, EventArgs e) { host.ToggleThemeTo(((ThemeToggle)s).PendingMode); };
        side.Controls.Add(themeToggleD);
        host.RegisterLangRefresher(delegate
        {
            CompactForm.SetCap(lblSideTitle, UiText.AppTitle);
            CompactForm.SetCap(lblSideTag, UiText.Tagline);
            RefreshNavTexts();
            UpdatePageHeader();
            if (cardTheme != null) cardTheme.Title = UiText.Appearance;
            if (cardStartup != null) cardStartup.Title = UiText.Startup;
            if (segAuto != null) segAuto.Invalidate();
            if (segLight != null) segLight.Invalidate();
            if (segDark != null) segDark.Invalidate();
            if (swRemember != null) swRemember.Invalidate();
            if (langSwitchD != null) langSwitchD.Invalidate();
            if (themeToggleD != null) themeToggleD.Invalidate();
            Invalidate(true);
        });

        // ---------------- content header ----------------
        lblPageTitle = Lab(this, 232, 14, UiText.Dashboard, H1(), FontWeight.Bold, Theme.Text);
        lblPageSub = Lab(this, 232, 26, AtlanCore.DnsHost, 9, FontWeight.Regular, Theme.Text2);
        chipStatus = new StatusChip(); chipStatus.Location = new Point(906, 14); chipStatus.Size = new Size(150, 28);
        chipStatus.SetState(host.State.IsOn, host.State.AnyOn, host.State.HasAdapters);
        Controls.Add(chipStatus);
        lblTimerD = Lab(this, 818, 19, "00:00:00", 9, FontWeight.Medium, Theme.Text2);
        lblTimerD.AutoSize = false; lblTimerD.Size = new Size(80, 20); lblTimerD.TextAlign = ContentAlignment.MiddleRight;
        topDiv = new Panel(); topDiv.Location = new Point(208, 58); topDiv.Size = new Size(872, 1); topDiv.BackColor = Theme.StrokeStrong;
        Controls.Add(topDiv);

        // ================= Dashboard page =================
        // ---- hero ----
        FluentCard hero = Card(232, 66, 824, 132); dashControls.Add(hero);
        PowerToggle power = new PowerToggle(); power.Size = new Size(80, 80); power.Location = new Point(18, 24); power.ShowText = false;
        power.IsOn = host.State.IsOn; power.Busy = host.State.Busy;
        power.Click += delegate { host.TogglePower(); };
        hero.Controls.Add(power);
        lblHeadline = Lab(hero, 114, 14, "", 17, FontWeight.Bold, Theme.Text);
        lblHeroSub = LabW(hero, 114, 42, 380, 18, "", 10, FontWeight.Regular, Theme.Text2); lblHeroSub.AutoEllipsis = true;
        shieldIconH = new Panel(); shieldIconH.Location = new Point(114, 42); shieldIconH.Size = new Size(18, 18); shieldIconH.BackColor = Color.Transparent;
        shieldIconH.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Icons.Draw(g, "shield", new RectangleF(1, 1, 16, 16), Theme.Text2, 1.8f);
        };
        hero.Controls.Add(shieldIconH);
        lblAdminHint = Lab(hero, 138, 43, UiText.AdminHint, 9, FontWeight.Regular, Theme.Text2);
        hero.Controls.Add(lblAdminHint);
        btnAdminAct = new FluentButton(); btnAdminAct.Text = UiText.AdminAction; btnAdminAct.Variant = FluentButtonVariant.Subtle;
        btnAdminAct.Font = Theme.CaptionStrong(9f);
        btnAdminAct.Location = new Point(138 + lblAdminHint.Width + 8, 39); btnAdminAct.Size = new Size(180, 24);
        btnAdminAct.Click += delegate { TryElevate(); };
        hero.Controls.Add(btnAdminAct);
        btnPower = new FluentButton(); btnPower.Text = UiText.TurnOn; btnPower.Variant = FluentButtonVariant.Accent; btnPower.IconKind = "power";
        btnPower.Location = new Point(114, 68); btnPower.Size = new Size(132, 34);
        btnPower.Click += delegate { host.TogglePower(); };
        hero.Controls.Add(btnPower);
        btnRestoreD = new FluentButton(); btnRestoreD.Text = UiText.Restore; btnRestoreD.Variant = FluentButtonVariant.Subtle; btnRestoreD.IconKind = "restore";
        btnRestoreD.Location = new Point(254, 69); btnRestoreD.Size = new Size(150, 32);
        btnRestoreD.Click += delegate { host.RestoreDns(); };
        hero.Controls.Add(btnRestoreD);
        btnReRegD = new FluentButton(); btnReRegD.Text = UiText.ReRegister; btnReRegD.Variant = FluentButtonVariant.Subtle; btnReRegD.IconKind = "refresh";
        btnReRegD.Location = new Point(412, 69); btnReRegD.Size = new Size(130, 32);
        btnReRegD.Click += delegate { host.ClearFeedback(); host.QueueRefresh(true); };
        hero.Controls.Add(btnReRegD);
        host.RegisterLangRefresher(delegate { btnRestoreD.Text = UiText.Restore; btnReRegD.Text = UiText.ReRegister; btnAdminAct.Text = UiText.AdminAction; CompactForm.SetCap(lblAdminHint, UiText.AdminHint); CompactForm.SetCap(lblIpCap, UiText.PublicIP); });
        lblIpCap = Lab(hero, 636, 20, UiText.PublicIP, 9, FontWeight.Medium, Theme.Text2);
        lblIPD = LabW(hero, 636, 38, 170, 22, "...", 11, FontWeight.SemiBold, Theme.Text); lblIPD.AutoEllipsis = true;
        lblRegD = LabW(hero, 636, 62, 170, 18, "", 9, FontWeight.Regular, Theme.Text2); lblRegD.AutoEllipsis = true;

        // ---- stat cards ----
        new StatCard(this, 232, 208, 266, 80, "download", Theme.Accent, Theme.AccentWeak, 0, out lblDownVal);
        new StatCard(this, 511, 208, 266, 80, "upload", Theme.Violet, Theme.Tint(Theme.Violet, 38), 1, out lblUpVal);
        new StatCard(this, 790, 208, 266, 80, "gauge", Theme.Ok, Theme.Tint(Theme.Ok, 38), 2, out lblPingVal);

        // ---- traffic card ----
        FluentCard cChart = Card(232, 298, 496, 160); cChart.Title = UiText.Traffic; dashControls.Add(cChart);
        Panel legDot1 = new Panel(); legDot1.Location = new Point(16, 38); legDot1.Size = new Size(8, 8); legDot1.BackColor = Color.Transparent;
        legDot1.Paint += delegate(object s2, PaintEventArgs e2) { using (SolidBrush db = new SolidBrush(Theme.Accent)) e2.Graphics.FillEllipse(db, 0, 0, 8, 8); };
        cChart.Controls.Add(legDot1);
        legDown = Lab(cChart, 28, 34, UiText.Download, 9, FontWeight.Regular, Theme.AccentText);
        Panel legDot2 = new Panel(); legDot2.Location = new Point(108, 38); legDot2.Size = new Size(8, 8); legDot2.BackColor = Color.Transparent;
        legDot2.Paint += delegate(object s2, PaintEventArgs e2) { using (SolidBrush db = new SolidBrush(Theme.Violet)) e2.Graphics.FillEllipse(db, 0, 0, 8, 8); };
        cChart.Controls.Add(legDot2);
        legUp = Lab(cChart, 120, 34, UiText.Upload, 9, FontWeight.Regular, Theme.Violet);
        lblChartMax = Lab(cChart, 400, 34, "", 9, FontWeight.Regular, Theme.Text2); lblChartMax.AutoSize = true;
        chart = new ChartCtrl(); chart.Location = new Point(16, 52); chart.Size = new Size(464, 78); chart.S = host.State; cChart.Controls.Add(chart);
        host.RegisterLangRefresher(delegate
        {
            cChart.Title = UiText.Traffic;
            CompactForm.SetCap(legDown, UiText.Download);
            CompactForm.SetCap(legUp, UiText.Upload);
        });

        // ---- server card ----
        FluentCard cSrv = Card(740, 298, 316, 160); cSrv.Title = UiText.Server; dashControls.Add(cSrv);
        lblHostS = Lab(cSrv, 16, 34, AtlanCore.DnsHost, 11, FontWeight.SemiBold, Theme.Text);
        lblSrvIp = Lab(cSrv, 16, 53, AtlanCore.ServerIP, 9, FontWeight.Regular, Theme.Text2);
        lblSrvMs = Lab(cSrv, 16, 70, "-", 15, FontWeight.Bold, Theme.Text);
        lblSrvState = Lab(cSrv, 90, 74, "", 9, FontWeight.Regular, Theme.Ok);
        Panel track = new Panel(); track.Name = "track"; track.Location = new Point(16, 98); track.Size = new Size(264, 6); track.BackColor = Theme.Bar;
        track.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.RoundRect(0, 0, track.Width, track.Height, Theme.RadChip)) { using (SolidBrush b = new SolidBrush(track.BackColor)) g.FillPath(b, p); }
        };
        cSrv.Controls.Add(track);
        barFill = new Panel(); barFill.Name = "barFill"; barFill.Location = new Point(16, 98); barFill.Size = new Size(264, 6); barFill.BackColor = Theme.Ok;
        barFill.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.RoundRect(0, 0, barFill.Width, barFill.Height, Theme.RadChip)) { using (SolidBrush b = new SolidBrush(barFill.BackColor)) g.FillPath(b, p); }
        };
        cSrv.Controls.Add(barFill); barFill.BringToFront();
        lblDetailD = LabW(cSrv, 16, 106, 264, 16, "", 9, FontWeight.Regular, Theme.Text2); lblDetailD.AutoEllipsis = true;
        host.RegisterLangRefresher(delegate { cSrv.Title = UiText.Server; });

        // ---- accounts card ----
        FluentCard cAcc = Card(232, 468, 824, 160); dashControls.Add(cAcc);
        lblAccTitleD = Lab(cAcc, 16, 12, UiText.Accounts, 13, FontWeight.SemiBold, Theme.Text);
        lblAccD = LabW(cAcc, 92, 18, 340, 18, "", 9, FontWeight.Regular, Theme.Text2); lblAccD.AutoEllipsis = true;
        LayoutAccLabel();
        btnTestAcc = new FluentButton(); btnTestAcc.Text = UiText.TestConn; btnTestAcc.Variant = FluentButtonVariant.Subtle; btnTestAcc.IconKind = "check";
        btnTestAcc.Location = new Point(687, 10); btnTestAcc.Size = new Size(110, 30);
        btnTestAcc.Click += delegate { host.RunTestFromDashboard(); };
        cAcc.Controls.Add(btnTestAcc);
        btnAddAcc = new FluentButton(); btnAddAcc.Text = UiText.AddAccount; btnAddAcc.Variant = FluentButtonVariant.Accent; btnAddAcc.IconKind = "plus";
        btnAddAcc.Location = new Point(543, 10); btnAddAcc.Size = new Size(136, 30);
        btnAddAcc.Click += delegate { host.ShowAddDialog(); };
        cAcc.Controls.Add(btnAddAcc);
        host.RegisterLangRefresher(delegate { lblAccTitleD.Text = UiText.Accounts; LayoutAccLabel(); btnTestAcc.Text = UiText.TestConn; btnAddAcc.Text = UiText.AddAccount; });
        accListD = new FlatScrollPanel(); accListD.Location = new Point(16, 48); accListD.Size = new Size(792, 84); accListD.BackColor = Theme.Card; cAcc.Controls.Add(accListD);

        // ---- notice bar ----
        noticeBarD = new InfoBar(); noticeBarD.Location = new Point(232, 636); noticeBarD.Size = new Size(824, 28);
        noticeBarD.Dismissed += delegate { host.ClearFeedback(); PushNotice(); };
        Controls.Add(noticeBarD); dashControls.Add(noticeBarD);

        // ================= Settings page =================
        FluentCard cTheme = Card(232, 74, 824, 116); cTheme.Title = UiText.Appearance; cardTheme = cTheme; settingsControls.Add(cTheme);
        segAuto = SegCell(cTheme, 16, 44, 250, UiText.ThemeAuto, ThemeMode.Auto, "auto");
        segLight = SegCell(cTheme, 276, 44, 250, UiText.ThemeLight, ThemeMode.Light, "sun");
        segDark = SegCell(cTheme, 536, 44, 250, UiText.ThemeDark, ThemeMode.Dark, "moon");

        FluentCard cStart = Card(232, 202, 824, 96); cStart.Title = UiText.Startup; cardStartup = cStart; settingsControls.Add(cStart);
        lblSetRem = Lab(cStart, 16, 40, UiText.RememberWindow, 10, FontWeight.Regular, Theme.Text);
        lblSetRem.Size = new Size(400, 24); lblSetRem.AutoSize = false; lblSetRem.TextAlign = ContentAlignment.MiddleLeft; lblSetRem.AutoEllipsis = true; lblSetRem.BackColor = Theme.Card;
        swRemember = new FluentSwitch(); swRemember.Location = new Point(800 - 44, 40); swRemember.Size = new Size(44, 24);
        swRemember.CheckedChanged += delegate
        {
            if (syncing) return;
            host.Settings["start_last_mode"] = swRemember.Checked ? "1" : "0";
            host.SaveSettingsNow();
        };
        cStart.Controls.Add(swRemember);

        FluentCard cAbout = Card(232, 310, 824, 132); cAbout.Title = UiText.About; settingsControls.Add(cAbout);
        LogoPicture aboutLogo = new LogoPicture(); aboutLogo.Mono = false; aboutLogo.Location = new Point(16, 40); aboutLogo.Size = new Size(150, 52); aboutLogo.BackColor = Color.Transparent;
        cAbout.Controls.Add(aboutLogo);
        lblSetApp = Lab(cAbout, 180, 42, UiText.AppTitle, 13, FontWeight.SemiBold, Theme.Text);
        Lab(cAbout, 180, 64, UiText.VersionText, 9, FontWeight.Regular, Theme.Text2).BackColor = Theme.Card;
        Lab(cAbout, 180, 80, AtlanCore.DnsHost, 9, FontWeight.Regular, Theme.Text2).BackColor = Theme.Card;
        shieldIconA = new Panel(); shieldIconA.Location = new Point(420, 44); shieldIconA.Size = new Size(18, 18); shieldIconA.BackColor = Color.Transparent;
        shieldIconA.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Icons.Draw(g, "shield", new RectangleF(1, 1, 16, 16), Theme.Text2, 1.8f);
        };
        cAbout.Controls.Add(shieldIconA);
        lblAdminRow = Lab(cAbout, 444, 42, "", 10, FontWeight.Regular, Theme.Text);
        btnAboutAdmin = new FluentButton(); btnAboutAdmin.Text = UiText.AdminAction; btnAboutAdmin.Variant = FluentButtonVariant.Standard; btnAboutAdmin.IconKind = "shield";
        btnAboutAdmin.Location = new Point(444, 66); btnAboutAdmin.Size = new Size(200, 30);
        btnAboutAdmin.Click += delegate { TryElevate(); };
        cAbout.Controls.Add(btnAboutAdmin);
        host.RegisterLangRefresher(delegate
        {
            CompactForm.SetCap(lblSetRem, UiText.RememberWindow);
            CompactForm.SetCap(lblSetApp, UiText.AppTitle);
            CompactForm.SetCap(lblAdminRow, AdminRowText(host.State.Elevated));
            if (btnAboutAdmin != null) btnAboutAdmin.Text = UiText.AdminAction;
            if (cAbout != null) cAbout.Title = UiText.About;
        });

        uiT = new System.Windows.Forms.Timer(); uiT.Interval = 1000;
        uiT.Tick += delegate { lblTimerD.Text = host.State.DurationText; };
        uiT.Start();

        UiFix.Fix(this);
        Shown += delegate { ThemeDwm.RoundWindowCorners(this); Theme.FadeIn(this); UpdateFromState(); RefreshSettingsPage(); };
        KeyPreview = true;
        KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.Enter) { host.TogglePower(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.D1) { host.FocusCompact(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.D3) { host.ShowMini(); e.Handled = true; }
        };
        foreach (Control c in Controls) { if (c != side && c != topDiv) origXs[c] = c.Location.X; }
        LayoutForLanguage();
        ShowPage(ShellPage.Dashboard);
    }

    static float H1() { return Theme.H1Pt; }

    Label Lab(Control parent, int x, int y, string text, float size, FontWeight w, Color col)
    {
        Label l = new Label(); l.Text = text; l.Font = Theme.Type(size, w);
        l.ForeColor = col; l.Location = new Point(x, y); l.AutoSize = true;
        parent.Controls.Add(l);
        return l;
    }

    Label LabW(Control parent, int x, int y, int w, int h, string text, float size, FontWeight fw, Color col)
    {
        Label l = Lab(parent, x, y, text, size, fw, col);
        l.AutoSize = false; l.Size = new Size(w, h);
        return l;
    }

    FluentCard Card(int x, int y, int w, int h)
    {
        FluentCard p = new FluentCard(); p.Location = new Point(x, y); p.Size = new Size(w, h);
        Controls.Add(p);
        return p;
    }

    static string StatCaption(int which)
    {
        if (which == 0) return UiText.Download;
        if (which == 1) return UiText.Upload;
        return UiText.Latency;
    }

    // One stat card: 32px tinted tile + caption + value.
    sealed class StatCard
    {
        public StatCard(DashboardForm form, int x, int y, int w, int h, string kind, Color col, Color tint, int which, out Label valueOut)
        {
            FluentCard card = form.Card(x, y, w, h); form.dashControls.Add(card);
            Panel tile = new Panel(); tile.Location = new Point(16, 24); tile.Size = new Size(32, 32); tile.BackColor = Color.Transparent;
            string k = kind; Color c = col; Color t = tint;
            tile.Paint += delegate(object ss, PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundRect(0, 0, tile.Width - 1, tile.Height - 1, Theme.RadTile))
                using (SolidBrush b = new SolidBrush(t)) g.FillPath(b, gp);
                Icons.Draw(g, k, new RectangleF(7, 7, 18, 18), c, 1.8f);
            };
            card.Controls.Add(tile);
            int w2 = which;
            Label cap = form.Lab(card, 58, 18, StatCaption(w2), 9, FontWeight.Regular, Theme.Text2);
            valueOut = form.Lab(card, 58, 36, "-", 15, FontWeight.Bold, Theme.Text);
            form.host.RegisterLangRefresher(delegate { CompactForm.SetCap(cap, StatCaption(w2)); });
        }
    }

    void NavItem(Panel parent, int y, string text, bool on, EventHandler click, string iconKind)
    {
        NavItemPanel ni = new NavItemPanel(); ni.Location = new Point(12, y); ni.Size = new Size(184, 36);
        ni.Text = text;
        ni.IconKind = iconKind;
        ni.Selected = on;
        ni.BackColor = Theme.SideBg;
        navItems.Add(ni);
        if (click != null) ni.Click += click;
        parent.Controls.Add(ni);
    }

    void RefreshNavTexts()
    {
        string[] texts = new string[] { UiText.Dashboard, UiText.Compact, UiText.Mini, UiText.SettingsTitle };
        for (int i = 0; i < navItems.Count && i < texts.Length; i++) navItems[i].Text = texts[i];
    }

    public void LayoutForLanguage()
    {
        int delta = UiText.IsFa ? -208 : 0;
        if (side != null) side.Location = new Point(UiText.IsFa ? ClientSize.Width - 208 : 0, 0);
        if (topDiv != null) topDiv.Location = new Point(UiText.IsFa ? 0 : 208, 58);
        foreach (KeyValuePair<Control, int> kv in origXs)
        {
            if (kv.Key == side) continue;
            kv.Key.Location = new Point(kv.Value + delta, kv.Key.Location.Y);
        }
        UpdatePageHeader();
    }

    void UpdatePageHeader()
    {
        if (lblPageTitle == null) return;
        bool settings = page == ShellPage.Settings;
        lblPageTitle.Text = settings ? UiText.SettingsTitle : UiText.Dashboard;
        lblPageSub.Text = settings ? AtlanCore.DnsHost : UiText.OffHint;
        lblPageSub.Location = new Point(lblPageTitle.Right + 12, 26);
    }

    // Accounts sublabel sits right after the (language-sized) card title.
    void LayoutAccLabel()
    {
        if (lblAccTitleD == null || lblAccD == null) return;
        lblAccD.Left = lblAccTitleD.Right + 10;
        lblAccD.Width = Math.Max(60, 432 - lblAccD.Left);
    }

    void SizeAdminBtn()
    {
        if (btnAdminAct == null) return;
        btnAdminAct.Width = Math.Max(150, TextRenderer.MeasureText(btnAdminAct.Text, btnAdminAct.Font).Width + 26);
    }

    public void ShowPage(ShellPage p)
    {
        page = p;
        foreach (Control c in dashControls) c.Visible = p == ShellPage.Dashboard;
        foreach (Control c in settingsControls) c.Visible = p == ShellPage.Settings;
        if (navItems.Count >= 4)
        {
            navItems[0].Selected = p == ShellPage.Dashboard;
            navItems[3].Selected = p == ShellPage.Settings;
        }
        UpdatePageHeader();
        if (p == ShellPage.Settings) RefreshSettingsPage();
        Invalidate(true);
    }

    public void ApplySavedPos()
    {
        Dictionary<string, object> s = AtlanCore.LoadSettings();
        int x = AtlanCore.GetInt(s, "dashboard_x", -1), y = AtlanCore.GetInt(s, "dashboard_y", -1);
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        if (x >= 0 && y >= 0)
        {
            x = Math.Max(wa.Left, Math.Min(x, Math.Max(wa.Left, wa.Right - Width)));
            y = Math.Max(wa.Top, Math.Min(y, Math.Max(wa.Top, wa.Bottom - Height)));
            Location = new Point(x, y);
        }
        else Location = new Point(Math.Max(wa.Left, (wa.Width - Width) / 2), Math.Max(wa.Top, (wa.Height - Height) / 2));
        UpdateFromState();
    }

    // Pushes the host notice (error > feedback) into noticeBarD.
    public void PushNotice()
    {
        if (noticeBarD == null) return;
        string msg = host.NoticeMessage;
        string kind = host.NoticeKind;
        if (msg.Length == 0 || kind.Length == 0) noticeBarD.Clear();
        else if (kind == "err") noticeBarD.ShowError(msg);
        else if (kind == "warn") noticeBarD.ShowWarn(msg);
        else noticeBarD.ShowOk(msg);
    }

    void TryElevate()
    {
        using (AdminGateDialog gate = new AdminGateDialog(this))
        {
            if (gate.ShowDialog(this) == DialogResult.OK) AtlanCore.ElevateMe();
        }
    }

    string AdminRowText(bool elevated)
    {
        return UiText.AdminRow + ": " + (elevated ? UiText.AdminStatusOn : UiText.AdminStatusOff);
    }

    public void RefreshSettingsPage()
    {
        syncing = true;
        try
        {
            selectedMode = Theme.Mode;
            Dictionary<string, object> s = host.Settings;
            if (swRemember != null) swRemember.Checked = AtlanCore.GetStr(s, "start_last_mode", "1") != "0";
        }
        finally { syncing = false; }
        if (swRemember != null) swRemember.Invalidate();
        if (segAuto != null) segAuto.Invalidate();
        if (segLight != null) segLight.Invalidate();
        if (segDark != null) segDark.Invalidate();
        if (lblAdminRow != null) lblAdminRow.Text = AdminRowText(host.State.Elevated);
        if (btnAboutAdmin != null) btnAboutAdmin.Visible = !host.State.Elevated;
    }

    Panel SegCell(FluentCard parent, int x, int y, int w, string text, ThemeMode mode, string icon)
    {
        Panel p = new Panel(); p.Location = new Point(x, y); p.Size = new Size(w, 40); p.Cursor = Cursors.Hand;
        p.BackColor = Color.Transparent;
        ThemeMode m = mode; string ic = icon;
        p.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            bool on = selectedMode == m;
            string liveText = m == ThemeMode.Auto ? UiText.ThemeAuto : (m == ThemeMode.Light ? UiText.ThemeLight : UiText.ThemeDark);
            Rectangle rr = new Rectangle(1, 1, p.Width - 2, p.Height - 2);
            Color fill = on ? Theme.AccentWeak : Theme.CardAlt;
            Color edge = on ? Theme.Accent : Theme.Stroke;
            using (GraphicsPath gp = Theme.RoundRect(rr.X, rr.Y, rr.Width, rr.Height, Theme.RadSegCell))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, gp);
                using (Pen pen = new Pen(edge)) g.DrawPath(pen, gp);
            }
            Icons.Draw(g, ic, new RectangleF(14, (p.Height - 18) / 2f, 18, 18), on ? Theme.AccentText : Theme.Text2, 1.8f);
            Font f = on ? Theme.BodyStrong(10.5f) : Theme.Body(10.5f);
            Color txc = on ? Theme.AccentText : Theme.Text2;
            using (SolidBrush b = new SolidBrush(txc))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap; sf.Trimming = StringTrimming.EllipsisCharacter;
                if (UiText.IsFa) sf.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
                g.DrawString(liveText, f, b, new RectangleF(38, 0, p.Width - 46, p.Height), sf);
            }
        };
        p.Click += delegate { PickMode(m); };
        parent.Controls.Add(p);
        return p;
    }

    void PickMode(ThemeMode mode)
    {
        if (selectedMode == mode) return;
        selectedMode = mode;
        host.ToggleThemeTo(mode);
    }

    public void UpdateFromState()
    {
        AppState S = host.State;
        chipStatus.SetState(S.IsOn, S.AnyOn, S.HasAdapters);
        lblTimerD.Text = S.DurationText;
        lblHeadline.Text = UiText.HeroHeadline(S.IsOn, S.AnyOn, S.HasAdapters);
        if (!S.Elevated)
        {
            // Admin hint replaces the hero subline while not elevated.
            lblHeroSub.Visible = false;
            shieldIconH.Visible = true; lblAdminHint.Visible = true; btnAdminAct.Visible = true;
            SizeAdminBtn();
            btnAdminAct.Location = new Point(lblAdminHint.Right + 8, 39);
        }
        else
        {
            lblHeroSub.Visible = true;
            lblHeroSub.Location = new Point(114, 42);
            shieldIconH.Visible = false; lblAdminHint.Visible = false; btnAdminAct.Visible = false;
            lblHeroSub.Text = S.IsOn || S.AnyOn ? S.DurationText + "  ·  " + CompactForm.FormatBytes(S.SessionBytes) : UiText.OffHint;
        }
        btnPower.Text = S.IsOn ? UiText.TurnOff : UiText.TurnOn;
        btnPower.Variant = S.IsOn ? FluentButtonVariant.Standard : FluentButtonVariant.Accent;
        btnPower.Enabled = !host.IsBusy;
        btnRestoreD.Enabled = !host.IsBusy;
        btnReRegD.Enabled = !host.IsBusy;
        btnPower.Invalidate(); btnRestoreD.Invalidate(); btnReRegD.Invalidate();
        lblIPD.Text = S.PublicIP ?? UiText.NotFound;
        lblRegD.Text = UiText.MapServiceMessage(S.RegMsg);
        lblDownVal.Text = S.DownMbps < 0 ? "-" : S.DownMbps.ToString("0.0") + " Mbps";
        lblUpVal.Text = S.UpMbps < 0 ? "-" : S.UpMbps.ToString("0.0") + " Mbps";
        lblPingVal.Text = S.Ping < 0 ? "-" : S.Ping + " ms";
        lblSrvMs.Text = S.Ping < 0 ? UiText.NotFound : S.Ping + " ms";
        lblSrvState.Text = S.Ping < 0 ? UiText.ServerNoReply : UiText.ServerReplying;
        lblSrvState.Location = new Point(lblSrvMs.Right + 10, lblSrvMs.Top + 4);
        lblSrvState.ForeColor = S.Ping < 0 ? Theme.Err : Theme.Ok;
        barFill.BackColor = Theme.Ok;
        barFill.Visible = S.Ping >= 0;
        barFill.Invalidate();
        lblDetailD.Text = S.Detail;
        double mx = 0;
        foreach (double v in S.HistDown) if (v > mx) mx = v;
        foreach (double v in S.HistUp) if (v > mx) mx = v;
        lblChartMax.Text = mx > 0 ? UiText.ChartMax + " " + mx.ToString("0.0") + " Mbps" : "";
        lblChartMax.Location = new Point(496 - 16 - lblChartMax.Width, 30);
        LayoutAccLabel();
        lblAccD.Text = UiText.AccountLabelText(S.AccountLabel);
        SyncDashCombo();
        PushNotice();
        if (chart != null) chart.Invalidate();
        if (page == ShellPage.Settings) RefreshSettingsPage();
    }

    void SyncDashCombo()
    {
        if (accListD == null) return;
        accListD.Controls.Clear();
        if (host.AccountCount() == 0)
        {
            Label none = new Label(); none.Text = UiText.NoAccountYet; none.Font = Theme.Caption(9f); none.ForeColor = Theme.Text2; none.Location = new Point(4, 12); none.AutoSize = true; none.BackColor = Theme.Card; accListD.Controls.Add(none);
            return;
        }
        int top = 0;
        for (int i = 0; i < host.AccountCount(); i++)
        {
            int idx = i;
            AccountRow row = new AccountRow();
            row.Index = idx;
            row.LabelText = UiText.AccountRowLabel(idx + 1);
            row.SubText = AtlanCore.ShortToken(host.AccountToken(idx));
            row.Selected = idx == host.ActiveAccountIndex();
            row.Location = new Point(0, top); row.Size = new Size(792, 40);
            row.Pick += delegate { if (host.SwitchAccountFrom(idx)) host.QueueRefresh(true); };
            row.Delete += delegate { host.RemoveAccountFrom(idx); host.QueueRefresh(true); };
            accListD.Controls.Add(row);
            top += 44;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Shell never truly closes the app; hide instead (host tray owns lifetime).
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool d)
    {
        if (d && uiT != null) uiT.Dispose();
        base.Dispose(d);
    }
}

// Add-account dialog: wide link field + Paste/Add/Cancel. Shared by Compact
// and Dashboard; host owns the single lazy instance (addDlg). Feedback stays
// in-dialog (lblMsg); OK bubbles to host (QueueRefresh + UpdateUi paths).
// Verifies a pasted account link against the panel. Synchronous: callers
// run it on a ThreadPool thread. Returns null on success (token set) or
// "invalid" | "noip" | "rejected".
static class AccountLinkValidator
{
    public static string Validate(string input, out string token)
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

    public static string ErrorText(string err)
    {
        if (err == "invalid") return UiText.ErrLinkInvalid;
        if (err == "noip") return UiText.ErrNoPublicIp;
        return UiText.ErrPanelRejected;
    }
}

// Explains why administrator access is needed before relaunching elevated.
// OK = continue (caller calls AtlanCore.ElevateMe()); Cancel = abort.
class AdminGateDialog : Form
{
    public AdminGateDialog()
        : this(null)
    {
    }

    public AdminGateDialog(IWin32Window owner)
    {
        Text = "Atlan Breaker";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(360, 176);
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        Font = Theme.Body(10f);
        ShowInTaskbar = false;
        CompactForm.ApplyFormDirection(this);

        Panel tile = new Panel(); tile.Location = new Point(20, 22); tile.Size = new Size(40, 40); tile.BackColor = Color.Transparent;
        tile.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath pp = Theme.RoundRect(0, 0, tile.Width - 1, tile.Height - 1, Theme.RadTile))
            using (SolidBrush b = new SolidBrush(Theme.WarnWeak)) g.FillPath(b, pp);
            Icons.Draw(g, "shield", new RectangleF(9, 9, 22, 22), Theme.Warn, 1.8f);
        };
        Controls.Add(tile);

        Label title = new Label(); title.Text = UiText.AdminDialogTitle; title.Font = Theme.Heading(13f);
        title.ForeColor = Theme.Text; title.AutoSize = true; title.Location = new Point(72, 24); Controls.Add(title);
        Label body = new Label(); body.Text = UiText.AdminDialogBody; body.Font = Theme.Body(10f);
        body.ForeColor = Theme.Text2; body.Location = new Point(72, 48); body.Size = new Size(268, 36); body.AutoEllipsis = true; Controls.Add(body);

        FluentButton btnCancel = new FluentButton(); btnCancel.Text = UiText.Cancel; btnCancel.Variant = FluentButtonVariant.Standard;
        btnCancel.Location = new Point(20, 124); btnCancel.Size = new Size(110, 34);
        btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; };
        Controls.Add(btnCancel);

        FluentButton btnOk = new FluentButton(); btnOk.Text = UiText.AdminDialogContinue; btnOk.Variant = FluentButtonVariant.Accent; btnOk.IconKind = "shield";
        btnOk.Location = new Point(360 - 142, 124); btnOk.Size = new Size(122, 34);
        btnOk.Click += delegate { DialogResult = DialogResult.OK; };
        Controls.Add(btnOk);

        KeyPreview = true;
        KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; e.Handled = true; } };
        Shown += delegate { ThemeDwm.RoundWindowCorners(this); };
        Load += delegate { UiFix.Fix(this); };
    }
}

// Add-account dialog: paste the panel link, verify it against the panel
// (AccountLinkValidator), then save. Shared by Compact and the shell.
class AddAccountDialog : Form
{
    CompactForm host;
    FluentTextBox txtDlg;
    FluentButton btnPasteDlg, btnAddDlg, btnCancelDlg, btnClose;
    Label capDlg, helpDlg, lblMsg, nameDlg;
    FluentCard cardDlg;
    InfoBar infoMsg;
    Spinner spinner;
    bool checking;

    public AddAccountDialog(CompactForm hostForm)
    {
        host = hostForm;
        Text = "Atlan Breaker";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(420, 300);
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        Font = Theme.Body(10f);
        ShowInTaskbar = false;
        CompactForm.ApplyFormDirection(this);

        // header (52px): mono logo + title/tagline + close icon
        Panel header = new Panel(); header.Dock = DockStyle.Top; header.Height = 52; header.BackColor = Theme.SideBg;
        LogoPicture mark = new LogoPicture(); mark.Mono = true; mark.Location = new Point(16, 15); mark.Size = new Size(44, 24); mark.BackColor = Color.Transparent;
        header.Controls.Add(mark);
        nameDlg = new Label(); nameDlg.Text = UiText.AppTitle; nameDlg.Font = Theme.Title(14f);
        nameDlg.ForeColor = Theme.Text; nameDlg.BackColor = Theme.SideBg;
        nameDlg.Location = new Point(68, 8); nameDlg.AutoSize = true; header.Controls.Add(nameDlg);
        Label tagDlg = new Label(); tagDlg.Text = AtlanCore.DnsHost; tagDlg.Font = Theme.Caption(9f);
        tagDlg.ForeColor = Theme.Text2; tagDlg.BackColor = Theme.SideBg;
        tagDlg.Location = new Point(68, 30); tagDlg.AutoSize = true; header.Controls.Add(tagDlg);
        btnClose = new FluentButton();
        btnClose.Text = ""; btnClose.Variant = FluentButtonVariant.Subtle; btnClose.IconKind = "close";
        btnClose.Location = new Point(ClientSize.Width - 48, 10); btnClose.Size = new Size(32, 32);
        btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnClose.Click += delegate { if (!checking) DialogResult = DialogResult.Cancel; };
        header.Controls.Add(btnClose);
        btnClose.BringToFront();
        Controls.Add(header);

        // body card (16,66,388,218); face bottom = 218-19 = 199 (card-local)
        cardDlg = new FluentCard(); cardDlg.Location = new Point(16, 66); cardDlg.Size = new Size(388, 218);
        cardDlg.Title = "";
        Controls.Add(cardDlg);

        capDlg = new Label(); capDlg.Text = UiText.AccountLink; capDlg.Font = Theme.CaptionStrong(9f);
        capDlg.ForeColor = Theme.Text; capDlg.BackColor = Theme.Card;
        capDlg.Location = new Point(16, 18); capDlg.AutoSize = true; cardDlg.Controls.Add(capDlg);

        txtDlg = new FluentTextBox(); txtDlg.Placeholder = UiText.LinkPlaceholder;
        txtDlg.Font = Theme.Body(11f);
        txtDlg.Location = new Point(16, 42); txtDlg.Size = new Size(344, 40);
        txtDlg.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { TryAdd(); e.Handled = true; } };
        cardDlg.Controls.Add(txtDlg);

        helpDlg = new Label(); helpDlg.Text = UiText.ConnectCaption; helpDlg.Font = Theme.Caption(9f);
        helpDlg.ForeColor = Theme.Text2; helpDlg.BackColor = Theme.Card;
        helpDlg.Location = new Point(16, 88); helpDlg.AutoSize = true; helpDlg.AutoEllipsis = true; helpDlg.Size = new Size(344, 18); cardDlg.Controls.Add(helpDlg);

        infoMsg = new InfoBar(); infoMsg.Location = new Point(16, 110); infoMsg.Size = new Size(344, 32);
        cardDlg.Controls.Add(infoMsg);
        spinner = new Spinner(); spinner.Location = new Point(330, 117); spinner.Size = new Size(18, 18); spinner.Visible = false;
        cardDlg.Controls.Add(spinner);

        lblMsg = new Label(); lblMsg.Text = "";
        lblMsg.Font = Theme.Caption(9.5f); lblMsg.ForeColor = Theme.Text2;
        lblMsg.Location = new Point(16, 146); lblMsg.Size = new Size(344, 18); lblMsg.AutoEllipsis = true; lblMsg.BackColor = Theme.Card;
        cardDlg.Controls.Add(lblMsg);

        btnPasteDlg = new FluentButton(); btnPasteDlg.Text = UiText.Paste; btnPasteDlg.IconKind = "paste"; btnPasteDlg.Variant = FluentButtonVariant.Standard;
        btnPasteDlg.Location = new Point(16, 166); btnPasteDlg.Size = new Size(112, 34);
        btnPasteDlg.Click += delegate { if (checking) return; try { txtDlg.Text = Clipboard.GetText(); txtDlg.Focus(); } catch { } };
        cardDlg.Controls.Add(btnPasteDlg);

        btnAddDlg = new FluentButton(); btnAddDlg.Text = UiText.AddAccount; btnAddDlg.IconKind = "plus"; btnAddDlg.Variant = FluentButtonVariant.Accent;
        btnAddDlg.Location = new Point(136, 166); btnAddDlg.Size = new Size(112, 34);
        btnAddDlg.Click += delegate { TryAdd(); };
        cardDlg.Controls.Add(btnAddDlg);

        btnCancelDlg = new FluentButton(); btnCancelDlg.Text = UiText.Cancel; btnCancelDlg.Variant = FluentButtonVariant.Standard;
        btnCancelDlg.Location = new Point(256, 166); btnCancelDlg.Size = new Size(104, 34);
        btnCancelDlg.Click += delegate { if (!checking) DialogResult = DialogResult.Cancel; };
        cardDlg.Controls.Add(btnCancelDlg);

        host.RegisterLangRefresher(delegate
        {
            CompactForm.SetCap(capDlg, UiText.AccountLink);
            CompactForm.SetCap(helpDlg, UiText.ConnectCaption);
            CompactForm.SetCap(nameDlg, UiText.AppTitle);
            if (txtDlg != null) txtDlg.Placeholder = UiText.LinkPlaceholder;
            if (btnPasteDlg != null) btnPasteDlg.Text = UiText.Paste;
            if (btnAddDlg != null) btnAddDlg.Text = UiText.AddAccount;
            if (btnCancelDlg != null) btnCancelDlg.Text = UiText.Cancel;
            Invalidate(true);
        });

        KeyPreview = true;
        KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && !checking) { DialogResult = DialogResult.Cancel; e.Handled = true; }
        };
        Shown += delegate { ThemeDwm.RoundWindowCorners(this); txtDlg.Focus(); };
        Load += delegate { UiFix.Fix(this); };
    }

    public void ResetForShow()
    {
        CompactForm.ApplyFormDirection(this);
        checking = false;
        if (txtDlg != null) { txtDlg.Clear(); txtDlg.ReadOnly = false; }
        if (infoMsg != null) infoMsg.Clear();
        if (spinner != null) { spinner.Stop(); spinner.Visible = false; }
        SetButtonsEnabled(true);
        DialogResult = DialogResult.None;
    }

    void SetButtonsEnabled(bool on)
    {
        if (btnPasteDlg != null) btnPasteDlg.Enabled = on;
        if (btnAddDlg != null) btnAddDlg.Enabled = on;
        if (btnCancelDlg != null) btnCancelDlg.Enabled = on;
        if (btnClose != null) btnClose.Enabled = on;
    }

    void TryAdd()
    {
        if (checking) return;
        checking = true;
        SetButtonsEnabled(false);
        txtDlg.ReadOnly = true;
        spinner.Start();
        spinner.Visible = true;
        infoMsg.ShowWarn(UiText.Checking);
        string input = txtDlg.RealText;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string token;
            string err = AccountLinkValidator.Validate(input, out token);
            if (IsDisposed) return;
            BeginInvoke(new Action(delegate
            {
                checking = false;
                spinner.Stop();
                spinner.Visible = false;
                txtDlg.ReadOnly = false;
                SetButtonsEnabled(true);
                if (err == null && token != null)
                {
                    string msg;
                    if (host.AddAccountFrom(token, out msg))
                    {
                        infoMsg.ShowOk(UiText.MapServiceMessage(msg));
                        DialogResult = DialogResult.OK;
                        return;
                    }
                    err = "rejected";
                }
                infoMsg.ShowError(AccountLinkValidator.ErrorText(err));
                txtDlg.Focus();
            }));
        });
    }
}

// First-run gate: shown before the app when no account is saved.
// Welcome -> paste link -> verify with the panel -> enter the app.
// Closing (X/Esc/Cancel) exits without saving anything.
class OnboardingForm : Form
{
    enum Step { Welcome, Link, Verified }

    Panel brandPanel, formPanel, stepWelcome, stepLink, stepVerified;
    Label lblWelcomeTitle, lblWelcomeBody, lblLinkTitle, lblLinkCaption, lblVerified, lblBrandName, lblBrandTag;
    Label lblBullet1, lblBullet2, lblBullet3;
    FluentButton btnWelcome, btnQuit, btnPaste, btnVerify, btnBack;
    FluentTextBox txtLink;
    InfoBar infoMsg;
    Spinner spinner, spinnerBig;
    LogoPicture brandLogo;
    LangSwitch langSwitch;
    ThemeToggle themeToggle;
    Panel badgePanel;
    Panel iconB1, iconB2, iconB3;
    System.Windows.Forms.Timer verifiedTimer;
    Step step = Step.Welcome;
    bool checking;

    public OnboardingForm()
    {
        Text = "Atlan Breaker";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(860, 560);
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Bg;
        Font = Theme.Body(10f);
        ShowInTaskbar = true;

        // ---- brand panel (leading side; mirrored in FA by LayoutForLanguage) ----
        brandPanel = new Panel();
        brandPanel.Size = new Size(340, 560);
        brandPanel.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (System.Drawing.Drawing2D.LinearGradientBrush gb = new System.Drawing.Drawing2D.LinearGradientBrush(brandPanel.ClientRectangle, Theme.Accent, Theme.AccentHover, System.Drawing.Drawing2D.LinearGradientMode.Vertical))
                g.FillRectangle(gb, brandPanel.ClientRectangle);
        };
        Controls.Add(brandPanel);

        brandLogo = new LogoPicture(); brandLogo.Mono = true; brandLogo.Location = new Point(24, 96); brandLogo.Size = new Size(292, 84); brandLogo.BackColor = Color.Transparent;
        brandPanel.Controls.Add(brandLogo);
        lblBrandName = new Label(); lblBrandName.Text = UiText.AppTitle; lblBrandName.Font = Theme.Title(17f);
        lblBrandName.ForeColor = Color.White; lblBrandName.BackColor = Color.Transparent; lblBrandName.Location = new Point(24, 196); lblBrandName.AutoSize = true;
        brandPanel.Controls.Add(lblBrandName);
        lblBrandTag = new Label(); lblBrandTag.Text = UiText.Tagline; lblBrandTag.Font = Theme.Caption(9f);
        lblBrandTag.ForeColor = Color.FromArgb(210, 255, 255, 255); lblBrandTag.BackColor = Color.Transparent; lblBrandTag.Location = new Point(24, 226); lblBrandTag.AutoSize = true;
        brandPanel.Controls.Add(lblBrandTag);

        iconB1 = BulletIcon(brandPanel, 300); lblBullet1 = BulletLabel(brandPanel, UiText.Bullet1, 300);
        iconB2 = BulletIcon(brandPanel, 332); lblBullet2 = BulletLabel(brandPanel, UiText.Bullet2, 332);
        iconB3 = BulletIcon(brandPanel, 364); lblBullet3 = BulletLabel(brandPanel, UiText.Bullet3, 364);

        // ---- form panel (trailing side) ----
        formPanel = new Panel();
        formPanel.Location = new Point(340, 0);
        formPanel.Size = new Size(520, 560);
        formPanel.BackColor = Theme.Bg;
        Controls.Add(formPanel);

        langSwitch = new LangSwitch();
        langSwitch.Location = new Point(412, 16);
        langSwitch.LangChanged += delegate { ApplyLanguage(); };
        formPanel.Controls.Add(langSwitch);
        themeToggle = new ThemeToggle();
        themeToggle.Location = new Point(328, 16);
        themeToggle.ThemeChanged += delegate(object s, EventArgs e)
        {
            ThemeMode m = ((ThemeToggle)s).PendingMode;
            Dictionary<string, object> st = AtlanCore.LoadSettings();
            st["theme"] = Theme.ModeKey(m);
            AtlanCore.SaveSettings(st);
            CompactForm.ApplyThemeModeLiveOn(new Form[] { this }, m);
            Invalidate(true);
        };
        formPanel.Controls.Add(themeToggle);

        int colX = 60; // 400-wide centered column in the 520-wide form panel

        // ---- step: welcome ----
        stepWelcome = new Panel(); stepWelcome.Location = new Point(0, 0); stepWelcome.Size = new Size(520, 560); stepWelcome.BackColor = Color.Transparent;
        formPanel.Controls.Add(stepWelcome);
        badgePanel = new Panel(); badgePanel.Location = new Point(colX + (400 - 44) / 2, 138); badgePanel.Size = new Size(44, 44); badgePanel.BackColor = Color.Transparent;
        badgePanel.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (System.Drawing.Drawing2D.GraphicsPath pp = Theme.RoundRect(0, 0, badgePanel.Width - 1, badgePanel.Height - 1, Theme.RadTile))
            using (SolidBrush b = new SolidBrush(Theme.AccentWeak)) g.FillPath(b, pp);
            Icons.Draw(g, "shield", new RectangleF(10, 10, 24, 24), Theme.AccentText, 1.8f);
        };
        stepWelcome.Controls.Add(badgePanel);
        lblWelcomeTitle = new Label(); lblWelcomeTitle.Text = UiText.WelcomeTitle; lblWelcomeTitle.Font = Theme.Title(20f);
        lblWelcomeTitle.ForeColor = Theme.Text; lblWelcomeTitle.Location = new Point(colX, 196); lblWelcomeTitle.Size = new Size(400, 30); lblWelcomeTitle.TextAlign = ContentAlignment.MiddleCenter;
        stepWelcome.Controls.Add(lblWelcomeTitle);
        lblWelcomeBody = new Label(); lblWelcomeBody.Text = UiText.WelcomeBody; lblWelcomeBody.Font = Theme.Body(10.5f);
        lblWelcomeBody.ForeColor = Theme.Text2; lblWelcomeBody.Location = new Point(colX, 232); lblWelcomeBody.Size = new Size(400, 22); lblWelcomeBody.TextAlign = ContentAlignment.MiddleCenter;
        stepWelcome.Controls.Add(lblWelcomeBody);
        btnWelcome = new FluentButton(); btnWelcome.Text = UiText.AddAccountCta; btnWelcome.Variant = FluentButtonVariant.Accent; btnWelcome.IconKind = "plus";
        btnWelcome.Font = Theme.BodyStrong(11f);
        btnWelcome.Location = new Point(colX, 274); btnWelcome.Size = new Size(400, 52);
        btnWelcome.Click += delegate { ShowStep(Step.Link); };
        stepWelcome.Controls.Add(btnWelcome);
        btnQuit = new FluentButton(); btnQuit.Text = UiText.Quit; btnQuit.Variant = FluentButtonVariant.Subtle;
        btnQuit.Location = new Point(colX + 140, 338); btnQuit.Size = new Size(120, 34);
        btnQuit.Click += delegate { DialogResult = DialogResult.Cancel; };
        stepWelcome.Controls.Add(btnQuit);

        // ---- step: link ----
        stepLink = new Panel(); stepLink.Location = new Point(0, 0); stepLink.Size = new Size(520, 560); stepLink.BackColor = Color.Transparent;
        formPanel.Controls.Add(stepLink);
        btnBack = new FluentButton(); btnBack.Text = ""; btnBack.Variant = FluentButtonVariant.Subtle; btnBack.IconKind = "chevron-left";
        btnBack.Location = new Point(colX, 84); btnBack.Size = new Size(32, 32);
        btnBack.Click += delegate { if (!checking) ShowStep(Step.Welcome); };
        stepLink.Controls.Add(btnBack);
        lblLinkTitle = new Label(); lblLinkTitle.Text = UiText.ConnectTitle; lblLinkTitle.Font = Theme.Title(20f);
        lblLinkTitle.ForeColor = Theme.Text; lblLinkTitle.Location = new Point(colX, 126); lblLinkTitle.Size = new Size(400, 30); lblLinkTitle.TextAlign = ContentAlignment.MiddleLeft;
        stepLink.Controls.Add(lblLinkTitle);
        lblLinkCaption = new Label(); lblLinkCaption.Text = UiText.ConnectCaption; lblLinkCaption.Font = Theme.Caption(10f);
        lblLinkCaption.ForeColor = Theme.Text2; lblLinkCaption.Location = new Point(colX, 160); lblLinkCaption.Size = new Size(400, 22); lblLinkCaption.TextAlign = ContentAlignment.MiddleLeft;
        stepLink.Controls.Add(lblLinkCaption);
        txtLink = new FluentTextBox(); txtLink.Placeholder = UiText.LinkPlaceholder; txtLink.Font = Theme.Body(11f);
        txtLink.Location = new Point(colX, 194); txtLink.Size = new Size(400, 44);
        txtLink.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { TryVerify(); e.Handled = true; } };
        stepLink.Controls.Add(txtLink);
        btnPaste = new FluentButton(); btnPaste.Text = UiText.Paste; btnPaste.Variant = FluentButtonVariant.Standard; btnPaste.IconKind = "paste";
        btnPaste.Location = new Point(colX, 250); btnPaste.Size = new Size(120, 36);
        btnPaste.Click += delegate { if (checking) return; try { txtLink.Text = Clipboard.GetText(); txtLink.Focus(); } catch { } };
        stepLink.Controls.Add(btnPaste);
        infoMsg = new InfoBar(); infoMsg.Location = new Point(colX, 302); infoMsg.Size = new Size(400, 32);
        stepLink.Controls.Add(infoMsg);
        spinner = new Spinner(); spinner.Location = new Point(colX + 400 - 26, 309); spinner.Size = new Size(18, 18); spinner.Visible = false;
        stepLink.Controls.Add(spinner);
        btnVerify = new FluentButton(); btnVerify.Text = UiText.VerifyContinue; btnVerify.Variant = FluentButtonVariant.Accent; btnVerify.IconKind = "check";
        btnVerify.Font = Theme.BodyStrong(11f);
        btnVerify.Location = new Point(colX, 348); btnVerify.Size = new Size(400, 48);
        btnVerify.Click += delegate { TryVerify(); };
        stepLink.Controls.Add(btnVerify);

        // ---- step: verified ----
        stepVerified = new Panel(); stepVerified.Location = new Point(0, 0); stepVerified.Size = new Size(520, 560); stepVerified.BackColor = Color.Transparent;
        formPanel.Controls.Add(stepVerified);
        spinnerBig = new Spinner(); spinnerBig.Location = new Point(260 - 18, 238); spinnerBig.Size = new Size(36, 36);
        stepVerified.Controls.Add(spinnerBig);
        lblVerified = new Label(); lblVerified.Text = UiText.VerifiedOpening; lblVerified.Font = Theme.Heading(13f);
        lblVerified.ForeColor = Theme.Text; lblVerified.Location = new Point(colX, 288); lblVerified.Size = new Size(400, 26); lblVerified.TextAlign = ContentAlignment.MiddleCenter;
        stepVerified.Controls.Add(lblVerified);

        verifiedTimer = new System.Windows.Forms.Timer(); verifiedTimer.Interval = 700;
        verifiedTimer.Tick += delegate { verifiedTimer.Stop(); CompleteOnboarding(); };

        KeyPreview = true;
        KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && !checking) { DialogResult = DialogResult.Cancel; e.Handled = true; }
        };
        FormClosing += delegate(object s, FormClosingEventArgs e)
        {
            if (checking) { e.Cancel = true; }
        };
        Shown += delegate { ThemeDwm.RoundWindowCorners(this); LayoutForLanguage(); ShowStep(Step.Welcome); btnWelcome.Focus(); };
        Load += delegate { UiFix.Fix(this); };
        LayoutForLanguage();
    }

    Panel BulletIcon(Panel parent, int y)
    {
        Panel p = new Panel(); p.Location = new Point(24, y); p.Size = new Size(18, 18); p.BackColor = Color.Transparent;
        p.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Icons.Draw(g, "check-circle", new RectangleF(1, 1, 16, 16), Color.White, 1.8f);
        };
        parent.Controls.Add(p);
        return p;
    }

    Label BulletLabel(Panel parent, string text, int y)
    {
        Label l = new Label(); l.Text = text; l.Font = Theme.Body(10.5f);
        l.ForeColor = Color.White; l.BackColor = Color.Transparent; l.Location = new Point(50, y + 1); l.AutoSize = true;
        parent.Controls.Add(l);
        return l;
    }

    void ShowStep(Step s)
    {
        step = s;
        stepWelcome.Visible = s == Step.Welcome;
        stepLink.Visible = s == Step.Link;
        stepVerified.Visible = s == Step.Verified;
        if (s == Step.Link) { try { txtLink.Focus(); } catch { } }
        if (s == Step.Welcome) { try { btnWelcome.Focus(); } catch { } }
    }

    void ApplyLanguage()
    {
        Dictionary<string, object> st = AtlanCore.LoadSettings();
        st["lang"] = UiText.IsFa ? "fa" : "en";
        AtlanCore.SaveSettings(st);
        ApplyTexts();
        LayoutForLanguage();
        Invalidate(true);
    }

    void ApplyTexts()
    {
        lblWelcomeTitle.Text = UiText.WelcomeTitle;
        lblWelcomeBody.Text = UiText.WelcomeBody;
        btnWelcome.Text = UiText.AddAccountCta;
        btnQuit.Text = UiText.Quit;
        lblLinkTitle.Text = UiText.ConnectTitle;
        lblLinkCaption.Text = UiText.ConnectCaption;
        txtLink.Placeholder = UiText.LinkPlaceholder;
        btnPaste.Text = UiText.Paste;
        btnVerify.Text = UiText.VerifyContinue;
        lblVerified.Text = UiText.VerifiedOpening;
        lblBrandName.Text = UiText.AppTitle;
        lblBrandTag.Text = UiText.Tagline;
        lblBullet1.Text = UiText.Bullet1;
        lblBullet2.Text = UiText.Bullet2;
        lblBullet3.Text = UiText.Bullet3;
    }

    // Mirrors the whole form for FA: brand panel goes to the right, the
    // form panel to the left, toggles stay in the form panel's trailing
    // corner, text fields become RTL.
    void LayoutForLanguage()
    {
        bool fa = UiText.IsFa;
        int w = ClientSize.Width;
        brandPanel.Location = new Point(fa ? w - 340 : 0, 0);
        formPanel.Location = new Point(fa ? 0 : 340, 0);
        // toggles: trailing corner of the form panel (right in EN, left in FA)
        langSwitch.Location = new Point(fa ? 16 : 412, 16);
        themeToggle.Location = new Point(fa ? 16 + 92 + 8 : 412 - 8 - 76, 16);
        // brand text alignment
        lblBrandName.TextAlign = fa ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
        lblBrandName.Location = new Point(fa ? 24 : 24, 196);
        lblBrandTag.Location = new Point(24, 226);
        lblBrandTag.TextAlign = lblBrandName.TextAlign;
        int bw = 340;
        LayoutBullet(iconB1, lblBullet1, 300, bw, fa);
        LayoutBullet(iconB2, lblBullet2, 332, bw, fa);
        LayoutBullet(iconB3, lblBullet3, 364, bw, fa);
        // link-step text alignment + input direction + back chevron
        lblLinkTitle.TextAlign = fa ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
        lblLinkCaption.TextAlign = fa ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
        try { txtLink.RightToLeft = fa ? RightToLeft.Yes : RightToLeft.No; } catch { }
        if (btnBack != null) btnBack.IconKind = fa ? "chevron-right" : "chevron-left";
    }

    void LayoutBullet(Panel icon, Label text, int y, int panelW, bool fa)
    {
        int iconX = fa ? panelW - 24 - 18 : 24;
        icon.Location = new Point(iconX, y);
        text.Location = new Point(fa ? panelW - 50 - text.Width : 50, y + 1);
        text.TextAlign = fa ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
    }

    void SetChecking(bool on)
    {
        checking = on;
        btnVerify.Enabled = !on;
        btnPaste.Enabled = !on;
        btnBack.Enabled = !on;
        txtLink.ReadOnly = on;
        spinner.Visible = on;
        if (on) spinner.Start(); else spinner.Stop();
    }

    void TryVerify()
    {
        if (checking) return;
        SetChecking(true);
        infoMsg.ShowWarn(UiText.Checking);
        string input = txtLink.RealText;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string token;
            string err = AccountLinkValidator.Validate(input, out token);
            if (IsDisposed) return;
            BeginInvoke(new Action(delegate
            {
                SetChecking(false);
                if (err == null && token != null)
                {
                    ShowStep(Step.Verified);
                    spinnerBig.Start();
                    verifiedTimer.Start();
                    return;
                }
                infoMsg.ShowError(AccountLinkValidator.ErrorText(err));
                try { txtLink.Focus(); } catch { }
            }));
        });
    }

    void CompleteOnboarding()
    {
        spinnerBig.Stop();
        string tok = null;
        // token was validated in TryVerify; re-parse to be safe.
        tok = AtlanCore.ParseToken(txtLink.RealText);
        if (tok == null) { ShowStep(Step.Link); infoMsg.ShowError(UiText.ErrLinkInvalid); return; }
        AtlanCore.SaveAccounts(new List<string> { tok }, 0);
        Dictionary<string, object> st = AtlanCore.LoadSettings();
        st["last_mode"] = "dashboard";
        AtlanCore.SaveSettings(st);
        DialogResult = DialogResult.OK;
    }
}
class Program2
{
    [STAThread]
    static void Main(string[] args)
    {
        bool elevated = false, mini = false, dash = false;
        foreach (string a in args)
        {
            if (a == "--elevated") elevated = true;
            if (a == "--mini") mini = true;
            if (a == "--dashboard") dash = true;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // First run (no saved account): onboarding gate. Cancel = exit.
        // OK always lands on the Dashboard page of the shell, regardless of
        // launch flags or start_last_mode (first-run destination).
        bool forceDash = false;
        if (AtlanCore.LoadAccounts().Count == 0)
        {
            Dictionary<string, object> s0 = AtlanCore.LoadSettings();
            UiText.IsFa = AtlanCore.GetStr(s0, "lang", "fa") != "en";
            Theme.Load(AtlanCore.GetStr(s0, "theme", "auto"));
            using (OnboardingForm ob = new OnboardingForm())
            {
                if (ob.ShowDialog() != DialogResult.OK) return;
            }
            forceDash = true;
        }

        // honour last mode only on a plain start, unless the user turned
        // off "remember window mode" (start_last_mode "0") -> always compact.
        string themeKey = "auto";
        if (forceDash)
        {
            Dictionary<string, object> sF = AtlanCore.LoadSettings();
            themeKey = AtlanCore.GetStr(sF, "theme", "auto");
            UiText.IsFa = AtlanCore.GetStr(sF, "lang", "fa") != "en";
            dash = true; mini = false;
        }
        else if (!elevated && !mini && !dash)
        {
            Dictionary<string, object> s = AtlanCore.LoadSettings();
            themeKey = AtlanCore.GetStr(s, "theme", "auto");
            UiText.IsFa = AtlanCore.GetStr(s, "lang", "fa") != "en";
            if (AtlanCore.GetStr(s, "start_last_mode", "1") != "0")
            {
                string last = AtlanCore.GetStr(s, "last_mode", "compact");
                if (last == "mini") mini = true;
                else if (last == "dashboard") dash = true;
            }
        }
        else
        {
            Dictionary<string, object> s2 = AtlanCore.LoadSettings();
            themeKey = AtlanCore.GetStr(s2, "theme", "auto");
            UiText.IsFa = AtlanCore.GetStr(s2, "lang", "fa") != "en";
        }

        ServicePointManager.Expect100Continue = false;
        ServicePointManager.DefaultConnectionLimit = 20;
        try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }

        Theme.Load(themeKey);
        Application.Run(new CompactForm(elevated, mini, dash));
    }
}
