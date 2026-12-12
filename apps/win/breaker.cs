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

// Migration shim: legacy Ink tokens delegate to Theme so untouched
// paint code keeps compiling/running during the Fluent reskin.
// Removed in Task 6 when every Ink. reference is gone.
static class Ink
{
    public static Color Bg { get { return Theme.Bg; } }
    public static Color Bg2 { get { return Theme.CardAlt; } }
    public static Color Card { get { return Theme.Card; } }
    public static Color Elev { get { return Theme.CardAlt2; } }
    public static Color Line { get { return Theme.Stroke; } }
    public static Color Blue { get { return Theme.Info; } }
    public static Color Cyan { get { return Theme.Info; } }
    public static Color Violet { get { return Theme.Violet; } }
    public static Color Ok { get { return Theme.Ok; } }
    public static Color Warn { get { return Theme.Warn; } }
    public static Color Err { get { return Theme.Err; } }
    public static Color Tx { get { return Theme.Text; } }
    public static Color Tx2 { get { return Theme.Text2; } }
    public static Color OkWeak { get { return Theme.OkWeak; } }
    public static Color AccentDeep { get { return Theme.AccentHover; } }
    public static Color AccentLight { get { return Theme.Info; } }
    public static Color BgTop { get { return Theme.Bg; } }
    public static Color Surface1 { get { return Theme.Card; } }
    public static Color Surface2 { get { return Theme.CardAlt; } }
    public static Color Surface3 { get { return Theme.CardAlt2; } }
    public static Color HiTop { get { return Theme.StrokeStrong; } }
    public static Color HiEdge { get { return Theme.StrokeStrong; } }
    public static Color GlowBlue { get { return Color.FromArgb(150, Theme.Accent); } }
    public static Color Shadow { get { return Color.FromArgb(51, Color.Black); } }
    public static Color WhiteBtn { get { return Theme.Card; } }
}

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
        try { string p = Path.Combine(ExeDir, SettingsFile); if (File.Exists(p)) raw = File.ReadAllText(p); } catch { }
        Dictionary<string, object> s;
        try { s = LoadSettings(); } catch { s = null; }
        object v;
        if (s != null && s.TryGetValue("accounts", out v) && v != null)
        {
            if (v is System.Collections.ICollection && !(v is string))
                foreach (object x in (System.Collections.ICollection)v) { string t = ParseToken(x.ToString()); if (t != null && !list.Contains(t)) list.Add(t); }
            else { string t = ParseToken(v.ToString()); if (t != null) list.Add(t); }
        }
        if (list.Count == 0 && raw != null)
        {
            string cleaned = raw.Replace("\\\"", "\"");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(cleaned, "([A-Za-z0-9_-]{8,64})"))
            {
                string t = ParseToken(m.Groups[1].Value);
                if (t != null && !list.Contains(t)) list.Add(t);
            }
        }
        if (list.Count == 0)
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

    public string StatusText { get { return !HasAdapters ? "No adapter" : (IsOn ? "Connected" : (AnyOn ? "Partially on" : "Disconnected")); } }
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

// ---------- shared painting helpers ----------
static class Paint2
{
    public static GraphicsPath Rounded(Rectangle r, int rad)
    {
        GraphicsPath p = new GraphicsPath();
        int maxRad = Math.Min(r.Width, r.Height) / 2;
        if (rad > maxRad) rad = maxRad;
        if (rad < 0) rad = 0;
        int d = rad * 2;
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    public static Font F(float s, FontStyle st) { return new Font("Segoe UI", s, st, GraphicsUnit.Point); }
    public static void SoftShadow(Graphics g, Rectangle r, int rad)
    {
        for (int i = 4; i >= 1; i--)
        {
            Rectangle s = new Rectangle(r.X - i, r.Y + 2, r.Width + i * 2, r.Height + i * 2);
            using (GraphicsPath p = Rounded(s, rad + i))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(26 - i * 4, Ink.Shadow))) g.FillPath(b, p);
        }
    }
    public static void Sheen(Graphics g, Rectangle r, int rad)
    {
        Rectangle t = new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height / 2);
        using (GraphicsPath p = Rounded(t, rad))
        using (LinearGradientBrush br = new LinearGradientBrush(t, Color.FromArgb(34, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f)) g.FillPath(br, p);
    }
    public static void GlowRect(Graphics g, Rectangle r, int rad, Color c)
    {
        for (int i = 4; i >= 1; i--)
        {
            Rectangle s = new Rectangle(r.X - i * 2, r.Y - i * 2, r.Width + i * 4, r.Height + i * 4);
            using (GraphicsPath p = Rounded(s, rad + i * 2))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(c.A / 5, c))) g.FillPath(b, p);
        }
    }
    public static void GlowEllipse(Graphics g, Rectangle r, Color c)
    {
        for (int i = 5; i >= 1; i--)
        {
            Rectangle s = new Rectangle(r.X - i * 3, r.Y - i * 3, r.Width + i * 6, r.Height + i * 6);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(c.A / 6, c))) g.FillEllipse(b, s);
        }
    }
    public static void CardPaint(Graphics g, Rectangle r, int rad, bool selected)
    {
        SoftShadow(g, r, rad);
        using (GraphicsPath p = Rounded(r, rad))
        {
            using (LinearGradientBrush br = new LinearGradientBrush(r, selected ? ColorTranslator.FromHtml("#1D4A6B") : Ink.Surface2, selected ? ColorTranslator.FromHtml("#12324A") : Ink.Surface1, 90f)) g.FillPath(br, p);
            using (Pen pen = new Pen(selected ? Ink.Ok : Ink.Line, selected ? 1.6f : 1f)) g.DrawPath(pen, p);
            Rectangle hl = new Rectangle(r.X + 10, r.Y + 1, r.Width - 20, 1);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(80, Color.White))) g.FillRectangle(b, hl);
        }
        Sheen(g, r, rad);
    }
}

// Big circular power button (Compact)
class PowerBtn : Control
{
    public bool IsOn; public bool Hover; public bool Busy;
    int phase = 0;
    System.Windows.Forms.Timer timer;
    public PowerBtn()
    {
        Size = new Size(156, 156); Cursor = Cursors.Hand; TabStop = false;
        timer = new System.Windows.Forms.Timer(); timer.Interval = 50;
        timer.Tick += delegate { phase = (phase + 1) % 40; Invalidate(); };
    }
    public void SetPulse(bool on) { if (on) timer.Start(); else { timer.Stop(); phase = 0; Invalidate(); } }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (!Busy) OnClick(EventArgs.Empty); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        int cx = Width / 2, cy = Height / 2;
        Rectangle outer = new Rectangle(cx - 74, cy - 74, 148, 148);
        // soft ring pulse while connected
        if (IsOn)
        {
            float t = phase / 40f;
            int rr = 74 + (int)(10 * t);
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(70 * (1 - t)), Ink.Cyan)))
                g.FillEllipse(b, cx - rr, cy - rr, rr * 2, rr * 2);
        }
        using (SolidBrush sb = new SolidBrush(Color.FromArgb(90, 2, 6, 14))) g.FillEllipse(sb, cx - 74, cy - 66, 148, 148);
        if (IsOn) Paint2.GlowEllipse(g, outer, Ink.GlowBlue);
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddEllipse(outer);
            using (LinearGradientBrush br = new LinearGradientBrush(outer,
                IsOn ? ColorTranslator.FromHtml("#7DD3FC") : (Hover ? ColorTranslator.FromHtml("#FFFFFF") : Ink.WhiteBtn),
                IsOn ? ColorTranslator.FromHtml("#0B7BC0") : ColorTranslator.FromHtml("#D7E6F2"), 60f))
                g.FillPath(br, p);
            using (Pen pen = new Pen(IsOn ? ColorTranslator.FromHtml("#38BDF8") : ColorTranslator.FromHtml("#9FB3C8"))) g.DrawPath(pen, p);
        }
        using (Pen pen = new Pen(IsOn ? Color.White : ColorTranslator.FromHtml("#0A1428"), 5))
        {
            pen.LineJoin = LineJoin.Round; pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
            g.DrawArc(pen, cx - 26, cy - 30, 52, 52, -55, 250);
            g.DrawLine(pen, cx, cy - 34, cx, cy - 6);
        }
        using (Font f = Paint2.F(11, FontStyle.Bold))
        using (SolidBrush b = new SolidBrush(IsOn ? Color.White : ColorTranslator.FromHtml("#0A1428")))
        {
            StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
            g.DrawString(Busy ? "..." : (IsOn ? UiText.PowerOnShort : UiText.PowerOffShort), f, b, new RectangleF(0, cy + 34, Width, 24), sf);
        }
    }
    protected override void Dispose(bool d) { if (d) timer.Dispose(); base.Dispose(d); }
}

// Pulsing dot (shared visual)
class PulseDot : Control
{
    public Color Dot = Ink.Ok;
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

// Modern dark button: layered gradient, soft shadow, press + focus feedback.
class DarkBtn : Button
{
    public bool Primary;
    public string IconKind = "";
    bool hover, down, focused;
    public DarkBtn()
    {
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; FlatAppearance.MouseOverBackColor = BackColor; FlatAppearance.MouseDownBackColor = BackColor;
        BackColor = Color.Transparent; ForeColor = Ink.Tx; Font = Paint2.F(10.5f, FontStyle.Bold);
        Cursor = Cursors.Hand; Height = 40; TabStop = true;
        MouseEnter += delegate { hover = true; Invalidate(); };
        MouseLeave += delegate { hover = false; down = false; Invalidate(); };
        MouseDown += delegate { down = true; Invalidate(); };
        MouseUp += delegate { down = false; Invalidate(); };
        GotFocus += delegate { focused = true; Invalidate(); };
        LostFocus += delegate { focused = false; Invalidate(); };
    }
    static void DrawIcon(Graphics g, string kind, int x, int y, Color c)
    {
        if (kind == "add") { using (Pen pen = new Pen(c, 2.2f)) { pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; g.DrawLine(pen, x, y + 4, x, y + 16); g.DrawLine(pen, x - 6, y + 10, x + 6, y + 10); } }
        else if (kind == "link") { using (Pen pen = new Pen(c, 2f)) { pen.LineJoin = LineJoin.Round; g.DrawArc(pen, x - 2, y, 12, 12, 180, 180); g.DrawArc(pen, x + 2, y + 8, 12, 12, 180, 180); g.DrawLine(pen, x + 3, y + 10, x + 11, y + 2); } }
        else if (kind == "test") { using (Pen pen = new Pen(c, 2f)) { pen.LineJoin = LineJoin.Round; g.DrawLines(pen, new Point[] { new Point(x - 1, y + 12), new Point(x + 3, y + 16), new Point(x + 9, y + 3) }); } using (SolidBrush bb = new SolidBrush(c)) g.FillEllipse(bb, x + 8, y + 1, 5, 5); }
        else if (kind == "restore") { using (Pen pen = new Pen(c, 2f)) { pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; g.DrawArc(pen, x - 1, y + 2, 14, 14, 40, 280); g.DrawLine(pen, x + 1, y + 3, x + 5, y + 3); g.DrawLine(pen, x + 1, y + 3, x + 1, y + 7); } }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        int rad = Height / 2;
        Rectangle r = new Rectangle(2, 2, Width - 4, Height - 4);
        if (Enabled) Paint2.SoftShadow(g, r, rad);
        Rectangle body = new Rectangle(r.X, r.Y + (down ? 1 : 0), r.Width, r.Height);
        Color top, bot, edge;
        if (!Enabled) { top = Ink.Surface1; bot = Ink.Bg2; edge = Ink.Line; }
        else if (Primary)
        {
            if (hover) { top = ColorTranslator.FromHtml("#FFFFFF"); bot = ColorTranslator.FromHtml("#E8EDE9"); }
            else { top = Ink.WhiteBtn; bot = ColorTranslator.FromHtml("#D8DFD9"); }
            edge = ColorTranslator.FromHtml("#FFFFFF");
        }
        else
        {
            if (hover) { top = Ink.Surface3; bot = Ink.Surface2; } else { top = Ink.Surface2; bot = Ink.Surface1; }
            edge = Ink.Line;
        }
        using (GraphicsPath pp = Paint2.Rounded(body, rad))
        {
            using (LinearGradientBrush br = new LinearGradientBrush(body, top, bot, 90f)) g.FillPath(br, pp);
            using (Pen pen = new Pen(edge)) g.DrawPath(pen, pp);
            Rectangle hl = new Rectangle(body.X + 8, body.Y + 1, body.Width - 16, 1);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(90, Color.White))) g.FillRectangle(b, hl);
        }
        Paint2.Sheen(g, body, rad);
        if (focused && Enabled)
        {
            Rectangle fr = new Rectangle(body.X - 3, body.Y - 3, body.Width + 6, body.Height + 6);
            using (GraphicsPath pp = Paint2.Rounded(fr, rad + 3))
            using (Pen pen = new Pen(Color.FromArgb(220, Ink.AccentLight), 2f)) g.DrawPath(pen, pp);
        }
        Color txc = Enabled ? (Primary ? ColorTranslator.FromHtml("#060B16") : Ink.Tx) : Ink.Tx2;
        Font f = Font;
        using (SolidBrush b = new SolidBrush(txc))
        {
            StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center; sf.FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap; sf.Trimming = StringTrimming.EllipsisCharacter;
            Rectangle tr = body;
            if (IconKind.Length > 0)
            {
                int tw = (int)g.MeasureString(Text, f).Width;
                DrawIcon(g, IconKind, body.X + (body.Width - tw) / 2 - 15, body.Y + (body.Height - 20) / 2 + (down ? 1 : 0), txc);
                tr = new Rectangle(body.X + 12, body.Y, body.Width - 24, body.Height);
            }
            g.DrawString(Text, f, b, tr, sf);
        }
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

// Rounded inset text field: dark well, glow focus ring, link icon, placeholder.
class LinkTextBox : TextBox
{
    public string Placeholder = "https://.../ddns/...";
    bool focused;
    public LinkTextBox()
    {
        BorderStyle = BorderStyle.FixedSingle;
        BackColor = ColorTranslator.FromHtml("#16263F"); ForeColor = Ink.Tx;
        Font = Paint2.F(10.5f, FontStyle.Regular);
        Height = 40;
        GotFocus += delegate { focused = true; if (Text == Placeholder) { Text = ""; ForeColor = Ink.Tx; } Invalidate(); };
        LostFocus += delegate { focused = false; if (Text.Trim().Length == 0) { Text = Placeholder; ForeColor = Ink.Tx2; } Invalidate(); };
        TextChanged += delegate { ForeColor = Text == Placeholder ? Ink.Tx2 : Ink.Tx; };
    }
    public string RealText { get { return Text == Placeholder ? "" : Text; } }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        int rrad = Height / 2;
        using (GraphicsPath pp = Paint2.Rounded(r, rrad))
        using (Pen pen = new Pen(focused ? Ink.AccentLight : Ink.Line, focused ? 2f : 1f)) g.DrawPath(pen, pp);
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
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
        Height = 48; Cursor = Cursors.Hand; TabStop = true;
        MouseEnter += delegate { hover = true; Invalidate(); };
        MouseLeave += delegate { hover = false; hoverDel = false; down = false; Invalidate(); };
        MouseMove += delegate(object ss, MouseEventArgs e) { bool d = e.X >= Width - 44; if (d != hoverDel) { hoverDel = d; Invalidate(); } };
        MouseDown += delegate(object ss, MouseEventArgs e) { down = true; Invalidate(); };
        MouseUp += delegate(object ss, MouseEventArgs e) { down = false; Invalidate(); };
        GotFocus += delegate { focused = true; Invalidate(); };
        LostFocus += delegate { focused = false; Invalidate(); };
        KeyDown += delegate(object ss, KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { EventHandler h = Pick; if (h != null) h(this, EventArgs.Empty); e.Handled = true; } };
        MouseDown += delegate(object ss, MouseEventArgs e)
        {
            if (e.X >= Width - 44) { EventHandler h = Delete; if (h != null) h(this, EventArgs.Empty); }
            else { EventHandler h = Pick; if (h != null) h(this, EventArgs.Empty); }
        };
    }
    string Initial { get { return LabelText.Length > 0 ? LabelText.Substring(0, 1).ToUpperInvariant() : "A"; } }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle r = new Rectangle(3, 3, Width - 6, Height - 6);
        Paint2.SoftShadow(g, r, 14);
        Rectangle body = new Rectangle(r.X, r.Y + (down ? 1 : 0), r.Width, r.Height);
        Color top, bot, edge;
        if (Selected) { top = ColorTranslator.FromHtml("#1D4A6B"); bot = ColorTranslator.FromHtml("#12324A"); edge = Ink.AccentLight; }
        else if (hover) { top = Ink.Surface2; bot = Ink.Surface1; edge = Ink.HiEdge; }
        else { top = Ink.Surface1; bot = ColorTranslator.FromHtml("#101E36"); edge = Ink.Line; }
        using (GraphicsPath pp = Paint2.Rounded(body, 14))
        {
            using (LinearGradientBrush br = new LinearGradientBrush(body, top, bot, 90f)) g.FillPath(br, pp);
            using (Pen pen = new Pen(edge, Selected ? 1.6f : 1f)) g.DrawPath(pen, pp);
            Rectangle hl = new Rectangle(body.X + 8, body.Y + 1, body.Width - 16, 1);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(70, Color.White))) g.FillRectangle(b, hl);
        }
        Paint2.Sheen(g, body, 14);
        if (focused)
        {
            Rectangle fr = new Rectangle(body.X - 2, body.Y - 2, body.Width + 4, body.Height + 4);
            using (GraphicsPath pp = Paint2.Rounded(fr, 16))
            using (Pen pen = new Pen(Color.FromArgb(210, Ink.AccentLight), 2f)) g.DrawPath(pen, pp);
        }
        Rectangle av = new Rectangle(body.X + 10, body.Y + 9, 30, 30);
        using (GraphicsPath pp = new GraphicsPath()) { pp.AddEllipse(av); using (LinearGradientBrush br = new LinearGradientBrush(av, Selected ? Ink.Cyan : Ink.Surface3, Selected ? Ink.AccentDeep : Ink.Surface2, 60f)) g.FillPath(br, pp); using (Pen pen = new Pen(Color.FromArgb(110, Color.White))) g.DrawPath(pen, pp); }
        using (Font f = Paint2.F(11.5f, FontStyle.Bold))
        using (SolidBrush b = new SolidBrush(Selected ? Color.White : Ink.Tx2))
        {
            StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
            g.DrawString(Initial, f, b, av, sf);
        }
        bool narrow = Width < 220;
        int textW = Math.Max(24, Width - (body.X + 48) - (narrow ? 40 : (Selected ? 96 : 48)));
        StringFormat tf = new StringFormat(); tf.Trimming = StringTrimming.EllipsisCharacter; tf.FormatFlags = StringFormatFlags.NoWrap;
        using (Font f = Paint2.F(narrow ? 10f : 11f, Selected ? FontStyle.Bold : FontStyle.Regular))
        using (SolidBrush b = new SolidBrush(Ink.Tx))
            g.DrawString(LabelText, f, b, new RectangleF(body.X + 48, body.Y + 6, textW, 19), tf);
        using (Font f = Paint2.F(9, FontStyle.Regular))
        using (SolidBrush b = new SolidBrush(Ink.Tx2))
            g.DrawString(SubText, f, b, new RectangleF(body.X + 48, body.Y + 27, textW, 16), tf);
        if (Selected && !narrow)
        {
            Rectangle ck = new Rectangle(Width - 88, body.Y + 12, 24, 24);
            using (GraphicsPath pp = new GraphicsPath()) { pp.AddEllipse(ck); using (LinearGradientBrush br = new LinearGradientBrush(ck, ColorTranslator.FromHtml("#2BB3F0"), ColorTranslator.FromHtml("#0B7BC0"), 60f)) g.FillPath(br, pp); }
            using (Pen pen = new Pen(Color.White, 2.4f)) { pen.LineJoin = LineJoin.Round; pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; g.DrawLines(pen, new Point[] { new Point(Width - 81, body.Y + 24), new Point(Width - 75, body.Y + 30), new Point(Width - 68, body.Y + 18) }); }
        }
        Rectangle tb = new Rectangle(Width - 44, body.Y + 2, 40, body.Height - 4);
        if (hoverDel)
        {
            using (GraphicsPath pp = Paint2.Rounded(tb, 10))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(46, Ink.Err))) g.FillPath(b, pp);
        }
        int tx = Width - 24, ty = body.Y + 14;
        Color tc = hoverDel ? Ink.Err : Ink.Tx2;
        using (Pen pen = new Pen(tc, 1.9f)) { pen.LineJoin = LineJoin.Round; pen.StartCap = LineCap.Round;
            g.DrawLine(pen, tx - 7, ty + 2, tx + 7, ty + 2);
            g.DrawLine(pen, tx - 2, ty - 2, tx + 2, ty - 2);
            g.DrawRectangle(pen, tx - 6, ty + 4, 12, 14);
            g.DrawLine(pen, tx - 2, ty + 8, tx - 2, ty + 14);
            g.DrawLine(pen, tx + 2, ty + 8, tx + 2, ty + 14);
        }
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
    bool startDash;
    NotifyIcon tray;
    System.Windows.Forms.Timer tickTimer, uiTimer;
    bool busy, elevated, exitApp;
    bool refreshQueued;

    PulseDot dot;
    Label lblStatus, lblTimer, lblServer, lblDown, lblUp, lblPing, lblIP, lblReg, lblDetail, lblErr, lblSession, lblAccount, lblNoteMsg;
    PowerBtn power;
    DarkBtn btnRestore, btnRecheck, btnAddLink, btnTestLink, btnPasteLink;
    LinkTextBox txtLink;
    Panel accList;
    bool syncingAccounts;
    Panel modeDashboard, modeCompact, modeMini;
    Dictionary<string, object> settings;

    public CompactForm(bool elevatedFlag, bool startMini, bool startDashFlag)
    {
        elevated = elevatedFlag; S.Elevated = elevatedFlag; startDash = startDashFlag;
        settings = AtlanCore.LoadSettings();

        Text = "Atlan Breaker";
        StartPosition = FormStartPosition.Manual;
        int sx = AtlanCore.GetInt(settings, "compact_x", -1), sy = AtlanCore.GetInt(settings, "compact_y", -1);
        if (sx >= 0) Location = new Point(sx, sy); else StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(420, 980);
        MinimumSize = new Size(400, 940);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Ink.Bg;
        Font = Paint2.F(11, FontStyle.Regular);
        Paint += delegate(object ss, PaintEventArgs e) { using (LinearGradientBrush br = new LinearGradientBrush(ClientRectangle, Ink.BgTop, Ink.Bg, 90f)) e.Graphics.FillRectangle(br, ClientRectangle); };

        // header
        Panel header = new Panel(); header.Dock = DockStyle.Top; header.Height = 58; header.BackColor = Ink.Bg2;
        header.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush br = new LinearGradientBrush(header.ClientRectangle, Ink.Surface2, Ink.Bg2, 90f)) g.FillRectangle(br, header.ClientRectangle);
            Rectangle hl = new Rectangle(0, 0, header.Width, 1);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(70, Color.White))) g.FillRectangle(b, hl);
            using (Pen pen = new Pen(Ink.Line)) g.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        Label mark = new Label(); mark.Text = "AB"; mark.Font = Paint2.F(13, FontStyle.Bold); mark.ForeColor = Ink.Cyan;
        mark.Location = new Point(16, 15); mark.Size = new Size(38, 26); header.Controls.Add(mark);
        Label name = new Label(); name.Text = "Atlan Breaker"; name.Font = Paint2.F(13, FontStyle.Bold); name.ForeColor = Ink.Tx;
        name.Location = new Point(54, 10); name.AutoSize = true; header.Controls.Add(name);
        Label tag = new Label(); tag.Text = UiText.Tagline; tag.Font = Paint2.F(9, FontStyle.Regular); tag.ForeColor = Ink.Tx2;
        tag.Location = new Point(54, 32); tag.AutoSize = true; header.Controls.Add(tag);
        Controls.Add(header);

        int y = 74;
        // status chip + timer
        Panel chip = new Panel(); chip.BackColor = Ink.OkWeak; chip.Location = new Point(20, y); chip.Size = new Size(224, 30);
        chip.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(1, 1, chip.Width - 2, chip.Height - 2);
            Paint2.SoftShadow(g, r, 15);
            using (GraphicsPath pp = Paint2.Rounded(r, 15)) { using (LinearGradientBrush br = new LinearGradientBrush(r, ColorTranslator.FromHtml("#0E5F86"), ColorTranslator.FromHtml("#12324A"), 90f)) g.FillPath(br, pp); using (Pen pen = new Pen(ColorTranslator.FromHtml("#2BB3F0"))) g.DrawPath(pen, pp); }
        };
        dot = new PulseDot(); dot.Location = new Point(12, 9); chip.Controls.Add(dot);
        lblStatus = new Label(); lblStatus.Text = UiText.StatusFull(S.IsOn, S.AnyOn, S.HasAdapters); lblStatus.Font = Paint2.F(10.5f, FontStyle.Bold); lblStatus.ForeColor = Ink.Tx;
        lblStatus.Location = new Point(30, 5); lblStatus.AutoSize = true; chip.Controls.Add(lblStatus);
        Controls.Add(chip);

        lblTimer = new Label(); lblTimer.Text = "00:00:00"; lblTimer.Font = Paint2.F(11, FontStyle.Regular); lblTimer.ForeColor = Ink.Tx2;
        lblTimer.Location = new Point(256, y + 5); lblTimer.AutoSize = true; Controls.Add(lblTimer);

        // power
        power = new PowerBtn(); power.Location = new Point(420 / 2 - 78, y + 44);
        power.Click += delegate { TogglePower(); };
        Controls.Add(power);

        lblServer = new Label(); lblServer.Text = "Atlan DNS - " + AtlanCore.DnsHost; lblServer.Font = Paint2.F(10, FontStyle.Regular); lblServer.ForeColor = Ink.Tx2;
        lblServer.Location = new Point(20, y + 208); lblServer.Size = new Size(380, 20); lblServer.TextAlign = ContentAlignment.MiddleCenter; Controls.Add(lblServer);

        // stats row
        Panel stats = new Panel(); stats.Location = new Point(20, y + 234); stats.Size = new Size(380, 78); stats.BackColor = Ink.Card;
        stats.Paint += delegate(object ss, PaintEventArgs e) { Paint2.CardPaint(e.Graphics, stats.ClientRectangle, 16, false);
            using (Pen pen = new Pen(Color.FromArgb(70, Ink.Line))) e.Graphics.DrawLine(pen, 134, 12, 134, stats.Height - 12);
            using (Pen pen = new Pen(Color.FromArgb(70, Ink.Line))) e.Graphics.DrawLine(pen, 256, 12, 256, stats.Height - 12); };
        lblDown = StatCol(stats, 18, UiText.Download, Ink.Cyan);
        lblUp = StatCol(stats, 140, UiText.Upload, Ink.Violet);
        lblPing = StatCol(stats, 262, UiText.Latency, Ink.Blue);
        Controls.Add(stats);

        // IP row
        y = y + 326;
        // account card (ui-ux-pro-max forms: heading, labeled field, helper text,
        // inline feedback; accounts as selectable rows, not a system dropdown)
        Panel accCard = new Panel(); accCard.Location = new Point(20, y); accCard.Size = new Size(380, 284); accCard.BackColor = Ink.Card;
        accCard.Paint += delegate(object ss, PaintEventArgs e) { Paint2.CardPaint(e.Graphics, accCard.ClientRectangle, 18, false); };
        Controls.Add(accCard);
        Label capAcc = new Label(); capAcc.Text = UiText.Accounts; capAcc.Font = Paint2.F(12, FontStyle.Bold); capAcc.ForeColor = Ink.Tx; capAcc.Location = new Point(16, 12); capAcc.AutoSize = true; capAcc.BackColor = Ink.Surface1; accCard.Controls.Add(capAcc);
        lblAccount = new Label(); lblAccount.Text = ""; lblAccount.Font = Paint2.F(9.5f, FontStyle.Regular); lblAccount.ForeColor = Ink.Tx2; lblAccount.Location = new Point(16, 34); lblAccount.AutoSize = true; lblAccount.BackColor = Ink.Surface1; accCard.Controls.Add(lblAccount);
        accList = new FlatScrollPanel(); accList.Location = new Point(14, 56); accList.Size = new Size(352, 104); accList.BackColor = Ink.Surface1; accCard.Controls.Add(accList);
        Label capLink = new Label(); capLink.Text = UiText.AccountLink; capLink.Font = Paint2.F(9.5f, FontStyle.Bold); capLink.ForeColor = Ink.Tx; capLink.Location = new Point(16, 158); capLink.AutoSize = true; capLink.BackColor = Ink.Surface1; accCard.Controls.Add(capLink);
        txtLink = new LinkTextBox(); txtLink.Placeholder = UiText.Paste; txtLink.Location = new Point(16, 178); txtLink.Size = new Size(124, 40); accCard.Controls.Add(txtLink);
        btnPasteLink = new DarkBtn(); btnPasteLink.Text = UiText.Paste; btnPasteLink.IconKind = "link"; btnPasteLink.Location = new Point(148, 178); btnPasteLink.Size = new Size(104, 40);
        btnPasteLink.Click += delegate { try { txtLink.Text = Clipboard.GetText(); txtLink.ForeColor = Ink.Tx; txtLink.Focus(); } catch { } }; accCard.Controls.Add(btnPasteLink);
        btnAddLink = new DarkBtn(); btnAddLink.Text = UiText.AddAccount; btnAddLink.Primary = true; btnAddLink.IconKind = "add"; btnAddLink.Location = new Point(260, 178); btnAddLink.Size = new Size(104, 40);
        btnAddLink.Click += delegate { AddLinkFromBox(); }; accCard.Controls.Add(btnAddLink);
        Label helpLink = new Label(); helpLink.Text = UiText.LinkHelp; helpLink.Font = Paint2.F(8.5f, FontStyle.Regular); helpLink.ForeColor = Ink.Tx2; helpLink.Location = new Point(16, 218); helpLink.AutoSize = true; helpLink.BackColor = Ink.Surface1; accCard.Controls.Add(helpLink);
        btnTestLink = new DarkBtn(); btnTestLink.Text = UiText.TestConn; btnTestLink.IconKind = "test"; btnTestLink.Location = new Point(16, 232); btnTestLink.Size = new Size(348, 44);
        btnTestLink.Click += delegate { RunTestUi(); }; accCard.Controls.Add(btnTestLink);
        lblNoteMsg = new Label(); lblNoteMsg.Text = ""; lblNoteMsg.Font = Paint2.F(9, FontStyle.Regular); lblNoteMsg.ForeColor = Ink.Tx2; lblNoteMsg.Location = new Point(20, y + 290); lblNoteMsg.Size = new Size(380, 16); lblNoteMsg.AutoSize = false; Controls.Add(lblNoteMsg);
        y = y + 312;
        Label capIP = new Label(); capIP.Text = UiText.PublicIP; capIP.Font = Paint2.F(10, FontStyle.Bold); capIP.ForeColor = Ink.Tx2; capIP.Location = new Point(20, y); capIP.AutoSize = true; Controls.Add(capIP);
        lblIP = new Label(); lblIP.Text = "..."; lblIP.Font = Paint2.F(15, FontStyle.Bold); lblIP.ForeColor = Ink.Tx; lblIP.Location = new Point(20, y + 22); lblIP.AutoSize = true; Controls.Add(lblIP);
        lblReg = new Label(); lblReg.Text = ""; lblReg.Font = Paint2.F(9.5f, FontStyle.Regular); lblReg.ForeColor = Ink.Tx2; lblReg.Location = new Point(20, y + 50); lblReg.AutoSize = true; Controls.Add(lblReg);
        btnRecheck = new DarkBtn(); btnRecheck.Text = UiText.ReRegister; btnRecheck.IconKind = "test"; btnRecheck.Location = new Point(244, y + 24); btnRecheck.Size = new Size(156, 40);
        btnRecheck.Click += delegate { QueueRefresh(true); }; Controls.Add(btnRecheck);

        lblSession = new Label(); lblSession.Text = UiText.Session + ": -"; lblSession.Font = Paint2.F(9.5f, FontStyle.Regular); lblSession.ForeColor = Ink.Tx2;
        lblSession.Location = new Point(20, y + 74); lblSession.AutoSize = true; Controls.Add(lblSession);

        btnRestore = new DarkBtn(); btnRestore.Text = UiText.Restore; btnRestore.IconKind = "restore";
        btnRestore.Location = new Point(20, y + 98); btnRestore.Size = new Size(380, 40);
        btnRestore.Click += delegate { RestoreDns(); }; Controls.Add(btnRestore);

        lblDetail = new Label(); lblDetail.Font = Paint2.F(9, FontStyle.Regular); lblDetail.ForeColor = Ink.Tx2;
        lblDetail.Location = new Point(20, y + 146); lblDetail.Size = new Size(380, 18); lblDetail.TextAlign = ContentAlignment.MiddleLeft; Controls.Add(lblDetail);
        lblErr = new Label(); lblErr.Font = Paint2.F(9.5f, FontStyle.Regular); lblErr.ForeColor = Ink.Err;
        lblErr.Location = new Point(20, y + 166); lblErr.Size = new Size(380, 18); Controls.Add(lblErr);

        // mode bar: Dashboard, Compact and Mini share one AppState
        Panel modes = new Panel(); modes.Location = new Point(20, ClientSize.Height - 54); modes.Size = new Size(380, 38); modes.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        modeDashboard = ModeCell(modes, 0, UiText.Dashboard, false);
        modeDashboard.Click += delegate { ShowDashboard(); };
        modeCompact = ModeCell(modes, 128, UiText.Compact, true);
        modeCompact.Click += delegate { FocusCompact(); };
        modeMini = ModeCell(modes, 256, UiText.Mini, false);
        modeMini.Click += delegate { ShowMini(); };
        Controls.Add(modes);

        // note about elevation (bottom-left small, above modes is crowded: put in header tooltip area)
        Label note = new Label(); note.Text = elevated ? UiText.ElevatedNote : UiText.NeedsAdmin;
        note.Font = Paint2.F(8.5f, FontStyle.Regular); note.ForeColor = Ink.Tx2; note.Location = new Point(20, ClientSize.Height - 72); note.AutoSize = true; note.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        Controls.Add(note);

        // tray
        tray = new NotifyIcon();
        tray.Text = "Atlan Breaker";
        try { string ico = Path.Combine(AtlanCore.ExeDir, "icon.ico"); tray.Icon = File.Exists(ico) ? new Icon(ico) : SystemIcons.Application; }
        catch { tray.Icon = SystemIcons.Application; }
        tray.Visible = true;
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add(UiText.Compact, null, delegate { ShowCompactFromTray(); });
        menu.Items.Add(UiText.Dashboard, null, delegate { ShowDashboard(); });
        menu.Items.Add(UiText.Mini, null, delegate { ShowMini(); });
        menu.Items.Add(UiText.Connect + " / " + UiText.Disconnect, null, delegate { TogglePower(); });
        menu.Items.Add("-");
        menu.Items.Add(UiText.Exit, null, delegate { exitApp = true; Close(); });
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { ShowCompactFromTray(); };

        UiFix.Fix(this);
        mini = new MiniForm(this);
        dash = new DashboardForm(this);

        S.Changed += delegate { if (IsHandleCreated) BeginInvoke(new Action(UpdateUi)); };

        uiTimer = new System.Windows.Forms.Timer(); uiTimer.Interval = 1000;
        uiTimer.Tick += delegate { lblTimer.Text = S.DurationText; };
        uiTimer.Start();

        tickTimer = new System.Windows.Forms.Timer(); tickTimer.Interval = 3000;
        tickTimer.Tick += delegate { QueueRefresh(false); };
        tickTimer.Start();

        KeyPreview = true;
        KeyDown += Compact_KeyDown;
        Load += delegate
        {
            UpdateUi();
            QueueRefresh(true);
            if (startDash || startMini) Hide();
        };
        Shown += delegate
        {
            ThemeDwm.RoundWindowCorners(this);
            if (startDash) ShowDashboard();
            else if (startMini) ShowMini();
        };
        FormClosing += Compact_FormClosing;
        Resize += delegate { if (WindowState == FormWindowState.Minimized) HideToTray(); };
    }

    Panel ModeCell(Panel parent, int x, string text, bool on)
    {
        Panel p = new Panel(); p.Location = new Point(x, 0); p.Size = new Size(124, 38); p.Cursor = Cursors.Hand;
        p.BackColor = on ? ColorTranslator.FromHtml("#2BB3F0") : Ink.Surface1;
        p.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rr = new Rectangle(1, 1, p.Width - 2, p.Height - 2);
            if (on) Paint2.SoftShadow(g, rr, 12);
            using (GraphicsPath gp = Paint2.Rounded(rr, 12)) { using (LinearGradientBrush br = new LinearGradientBrush(rr, on ? ColorTranslator.FromHtml("#4CC3FF") : Ink.Surface2, on ? ColorTranslator.FromHtml("#1B9FEF") : Ink.Surface1, 90f)) g.FillPath(br, gp); using (Pen pen = new Pen(on ? ColorTranslator.FromHtml("#7DD3FC") : Ink.Line)) g.DrawPath(pen, gp); }
            using (Font f = Paint2.F(11, on ? FontStyle.Bold : FontStyle.Regular))
            using (SolidBrush b = new SolidBrush(on ? Color.White : Ink.Tx2))
            {
                StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                g.DrawString(text, f, b, p.ClientRectangle, sf);
            }
        };
        parent.Controls.Add(p);
        return p;
    }

    Label StatCol(Panel parent, int x, string cap, Color col)
    {
        Label c = new Label(); c.Text = cap; c.Font = Paint2.F(9.5f, FontStyle.Regular); c.ForeColor = Ink.Tx2; c.Location = new Point(x, 10); c.AutoSize = true; parent.Controls.Add(c);
        Label v = new Label(); v.Text = "-"; v.Font = Paint2.F(16, FontStyle.Bold); v.ForeColor = col; v.Location = new Point(x, 28); v.AutoSize = true; parent.Controls.Add(v);
        return v;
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

        chipColorUpd(on, any);
        lblStatus.Text = UiText.StatusFull(on, any, S.HasAdapters);
        lblTimer.Text = S.DurationText;
        lblDown.Text = S.DownMbps < 0 ? "-" : S.DownMbps.ToString("0.0") + " Mbps";
        lblUp.Text = S.UpMbps < 0 ? "-" : S.UpMbps.ToString("0.0") + " Mbps";
        lblPing.Text = S.Ping < 0 ? "-" : S.Ping + " ms";
        lblIP.Text = S.PublicIP ?? UiText.NotFound;
        lblReg.Text = UiText.MapServiceMessage(S.RegMsg);
        lblDetail.Text = S.Detail;
        lblErr.Text = UiText.MapServiceMessage(S.Error ?? "");
        lblSession.Text = UiText.Session + ": " + FormatBytes(S.SessionBytes) + (S.Since.HasValue ? "  -  " + S.Since.Value.ToString("HH:mm") : "");
        lblAccount.Text = UiText.AccountLabelText(S.AccountLabel);
        string testMapped = string.IsNullOrEmpty(S.TestMsg) ? null : UiText.MapServiceMessage(S.TestMsg).Replace("\n", "  ·  ");
        if (testMapped != null && lblNoteMsg.Text != testMapped) lblNoteMsg.Text = testMapped;
        SyncAccountCombo();
        btnRestore.Enabled = !busy;
        btnRecheck.Enabled = !busy;
        tray.Text = "Atlan Breaker - " + UiText.StatusFull(on, any, S.HasAdapters);
        if (mini != null) mini.UpdateFromState();
        if (dash != null) dash.UpdateFromState();
    }

    void chipColorUpd(bool on, bool any)
    {
        // dot colour + chip tint via status label parent panel paint is fixed green;
        // keep simple: change dot and status text colour.
        if (!S.HasAdapters) { dot.Dot = Ink.Err; dot.StartStop(false); }
        else if (on) { dot.Dot = Ink.Ok; dot.StartStop(true); }
        else if (any) { dot.Dot = Ink.Warn; dot.StartStop(false); }
        else { dot.Dot = Ink.Tx2; dot.StartStop(false); }
        dot.Invalidate();
        lblStatus.ForeColor = on ? Ink.Tx : (any ? Ink.Warn : Ink.Tx2);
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

    void SyncAccountCombo()
    {
        if (accList == null) return;
        syncingAccounts = true;
        try
        {
            accList.Controls.Clear();
            if (svc.Accounts.Count == 0)
            {
                Label none = new Label(); none.Text = UiText.NoAccountYet; none.Font = Paint2.F(9.5f, FontStyle.Regular); none.ForeColor = Ink.Tx2; none.Location = new Point(4, 14); none.AutoSize = true; none.BackColor = Ink.Surface1; accList.Controls.Add(none);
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
                    row.Location = new Point(0, top); row.Size = new Size(332, 48);
                    row.Pick += delegate { if (svc.SwitchAccount(idx)) { lblNoteMsg.Text = UiText.MapServiceMessage("Account switched."); lblNoteMsg.ForeColor = Ink.Ok; QueueRefresh(true); } };
                    row.Delete += delegate { if (svc.ActiveAccount != idx) { int cur = svc.ActiveAccount; if (svc.SwitchAccount(idx)) { svc.RemoveActiveAccount(); if (svc.Accounts.Count > 0) svc.SwitchAccount(Math.Min(cur, svc.Accounts.Count - 1)); } } else svc.RemoveActiveAccount(); lblNoteMsg.Text = UiText.MapServiceMessage("Account removed."); lblNoteMsg.ForeColor = Ink.Ok; QueueRefresh(true); };
                    accList.Controls.Add(row);
                    top += 54;
                }
            }
        }
        finally { syncingAccounts = false; }
    }

    void AddLinkFromBox()
    {
        string msg;
        string raw = txtLink.RealText;
        if (svc.AddAccountByLink(raw, out msg))
        {
            txtLink.Clear();
            lblNoteMsg.Text = UiText.MapServiceMessage(msg);
            lblNoteMsg.ForeColor = Ink.Ok;
            QueueRefresh(true);
        }
        else
        {
            lblNoteMsg.Text = UiText.MapServiceMessage(msg);
            lblNoteMsg.ForeColor = Ink.Err;
            txtLink.Focus();
        }
        UpdateUi();
    }

    void RunTestUi()
    {
        if (busy) return;
        btnTestLink.Enabled = false;
        lblNoteMsg.Text = UiText.TestConn + "…";
        lblNoteMsg.ForeColor = Ink.Tx2;
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool ok = svc.RunConnectionTest();
            BeginInvoke(new Action(delegate { btnTestLink.Enabled = true; UpdateUi(); lblNoteMsg.ForeColor = ok ? Ink.Ok : Ink.Err; }));
        });
    }

    // Shared power logic used by Compact power button, Mini power button, tray menu.
    public void TogglePower()
    {
        if (busy) return;
        if (S.IsOn) { RestoreDns(); return; } // power off = restore previous DNS
        // turn on
        if (!AtlanCore.IsAdmin())
        {
            if (AtlanCore.ElevateMe()) { S.Error = ""; lblErr.Text = ""; MessageBox.Show(this, UiText.NeedsAdmin + "\n\n" + UiText.ElevateYesNo, "Atlan Breaker", MessageBoxButtons.OK, MessageBoxIcon.Information); }
            else S.Error = "Administrator approval was not given. DNS was not changed.";
            S.Raise(); return;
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
        if (!AtlanCore.IsAdmin())
        {
            if (AtlanCore.ElevateMe()) MessageBox.Show(this, UiText.NeedsAdmin + "\n\n" + UiText.ElevateYesNo, "Atlan Breaker", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else { S.Error = "Administrator approval was not given. DNS was not changed."; S.Raise(); }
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
        if (svc.SwitchAccount(idx)) { UpdateUi(); return true; }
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
        ThreadPool.QueueUserWorkItem(delegate { svc.RunConnectionTest(); });
    }

    public bool RemoveAccountFrom(int idx)
    {
        if (idx < 0 || idx >= svc.Accounts.Count) return false;
        int cur = svc.ActiveAccount;
        if (idx == cur) { bool r = svc.RemoveActiveAccount(); if (r) UpdateUi(); return r; }
        if (svc.SwitchAccount(idx)) { svc.RemoveActiveAccount(); if (svc.Accounts.Count > 0) svc.SwitchAccount(Math.Min(cur, svc.Accounts.Count - 1)); UpdateUi(); return true; }
        return false;
    }
    public int AccountCount() { return svc.Accounts.Count; }
    public string AccountToken(int i) { return (i >= 0 && i < svc.Accounts.Count) ? svc.Accounts[i] : null; }
    public int ActiveAccountIndex() { return svc.ActiveAccount; }
}

// Mini floating widget form. Reads the same AppState via host.
class MiniForm : Form
{ // mini-fix

    CompactForm host;
    PulseDot dot;
    Label lblName, lblDown, lblUp, lblServer, lblStatusMini;
    Button btnPower, btnExpand, btnClose;
    bool dragging; Point dragOff;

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
        BackColor = Ink.Bg2;
        ShowInTaskbar = false;

        // painted border/background
        Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush br = new LinearGradientBrush(ClientRectangle, ColorTranslator.FromHtml("#0D1830"), ColorTranslator.FromHtml("#0A1222"), 90f))
            using (GraphicsPath p = Paint2.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), 14))
            { g.FillPath(br, p); using (Pen pen = new Pen(ColorTranslator.FromHtml("#4A6FA5"))) g.DrawPath(pen, p); }
        };

        Panel mark = new Panel(); mark.Location = new Point(12, 12); mark.Size = new Size(28, 28); mark.BackColor = ColorTranslator.FromHtml("#0E5F86");
        mark.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(mark.ClientRectangle, 8)) { using (SolidBrush b = new SolidBrush(mark.BackColor)) g.FillPath(b, p); using (Pen pen = new Pen(Ink.Cyan, 2)) { pen.LineJoin = LineJoin.Round; g.DrawLines(pen, new Point[] { new Point(6, 18), new Point(11, 18), new Point(14, 9), new Point(17, 18), new Point(22, 18) }); } }
        };
        Controls.Add(mark);

        lblName = new Label(); lblName.Text = "Atlan Breaker"; lblName.Font = Paint2.F(11, FontStyle.Bold); lblName.ForeColor = Ink.Tx;
        lblName.Location = new Point(46, 14); lblName.AutoSize = true; Controls.Add(lblName);

        dot = new PulseDot(); dot.Location = new Point(150, 19); dot.Size = new Size(12, 12); Controls.Add(dot);

        lblStatusMini = new Label(); lblStatusMini.Text = ""; lblStatusMini.Font = Paint2.F(8.5f, FontStyle.Regular); lblStatusMini.ForeColor = Ink.Tx2;
        lblStatusMini.Location = new Point(166, 17); lblStatusMini.AutoSize = true; Controls.Add(lblStatusMini);

        btnPower = new Button(); btnPower.Text = "I"; btnPower.Font = Paint2.F(14, FontStyle.Bold);
        btnPower.Location = new Point(204, 10); btnPower.Size = new Size(38, 38); btnPower.FlatStyle = FlatStyle.Flat;
        btnPower.FlatAppearance.BorderSize = 0; btnPower.Cursor = Cursors.Hand;
        btnPower.Click += delegate(object s, EventArgs e) { host.TogglePower(); };
        btnPower.Paint += delegate(object s, PaintEventArgs e) { PaintMiniPower(e.Graphics, btnPower); };
        Controls.Add(btnPower);

        btnExpand = MiniGlyph(this, 250, "Expand", delegate { host.FocusCompact(); });
        btnClose = MiniGlyph(this, 274, "X", delegate { host.SaveWindowPos(); Hide(); if (!host.Visible) host.SaveWindowPos(); });

        lblDown = MiniStat(this, 14, UiText.Download, Ink.Cyan);
        lblUp = MiniStat(this, 118, UiText.Upload, Ink.Violet);

        lblServer = new Label(); lblServer.Text = AtlanCore.DnsHost; lblServer.Font = Paint2.F(8.5f, FontStyle.Bold); lblServer.ForeColor = Ink.Tx;
        lblServer.Location = new Point(204, 68); lblServer.Size = new Size(92, 18); Controls.Add(lblServer);
        Label capS = new Label(); capS.Text = UiText.Server; capS.Font = Paint2.F(8.5f, FontStyle.Regular); capS.ForeColor = Ink.Tx2;
        capS.Location = new Point(204, 52); capS.AutoSize = true; Controls.Add(capS);

        Shown += delegate { ThemeDwm.RoundWindowCorners(this); };

        // drag by background areas
        MouseDown += Mini_DragDown;
        foreach (Control c in Controls) { c.MouseDown += Mini_DragDown; }
    }

    void PaintMiniPower(Graphics g, Button b)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool on = host.State.IsOn;
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddEllipse(1, 1, b.Width - 2, b.Height - 2);
            using (SolidBrush br = new SolidBrush(on ? Ink.Ok : Ink.Elev)) g.FillPath(br, p);
        }
        using (Pen pen = new Pen(on ? Color.White : Ink.Tx2, 2.5f))
        {
            pen.LineJoin = LineJoin.Round; pen.StartCap = LineCap.Round;
            int cx = b.Width / 2, cy = b.Height / 2;
            g.DrawArc(pen, cx - 8, cy - 9, 16, 16, -55, 250);
            g.DrawLine(pen, cx, cy - 10, cx, cy - 2);
        }
    }

    Button MiniGlyph(Form parent, int x, string text, EventHandler click)
    {
        Button b = new Button(); b.Text = text == "X" ? "x" : "^"; b.Font = Paint2.F(11, FontStyle.Bold); b.ForeColor = Ink.Tx2;
        b.Location = new Point(x, 14); b.Size = new Size(22, 24); b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0;
        b.Cursor = Cursors.Hand; b.Click += click; parent.Controls.Add(b); return b;
    }

    Label MiniStat(Form parent, int x, string cap, Color col)
    {
        Label c = new Label(); c.Text = cap; c.Font = Paint2.F(8.5f, FontStyle.Regular); c.ForeColor = Ink.Tx2; c.Location = new Point(x, 52); c.AutoSize = true; parent.Controls.Add(c);
        Label v = new Label(); v.Text = "-"; v.Font = Paint2.F(15, FontStyle.Bold); v.ForeColor = col; v.Location = new Point(x, 68); v.AutoSize = true; parent.Controls.Add(v);
        return v;
    }

    void Mini_DragDown(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (sender == btnPower || sender == btnExpand || sender == btnClose) return;
        dragging = true;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        dragging = false;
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
        dot.Dot = S.IsOn ? Ink.Ok : (S.AnyOn ? Ink.Warn : Ink.Tx2);
        dot.StartStop(S.IsOn);
        lblStatusMini.Text = UiText.StatusShort(S.IsOn, S.AnyOn, S.HasAdapters);
        btnPower.Invalidate();
        lblName.ForeColor = Ink.Tx;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Mini never truly closes the app; hide instead (host tray owns lifetime).
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }
}

// Small sparkline painting real samples from AppState history.
class SparkCtrl : Control
{
    public List<double> Data;
    public Color LineCol = Ink.Cyan;
    public SparkCtrl() { TabStop = false; BackColor = Ink.Card; }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Data == null || Data.Count < 2)
        {
            using (Pen pen = new Pen(Ink.Line, 1)) g.DrawLine(pen, 0, Height - 3, Width - 1, Height - 3);
            return;
        }
        double max = 0.01;
        foreach (double v in Data) if (v > max) max = v;
        using (Pen pen = new Pen(LineCol, 2))
        {
            Point prev = new Point(0, 0); bool first = true;
            for (int i = 0; i < Data.Count; i++)
            {
                int x = (int)((Width - 1) * i / (Data.Count - 1));
                int y = Height - 3 - (int)((Data[i] / max) * (Height - 8));
                Point pt = new Point(x, y);
                if (!first) g.DrawLine(pen, prev, pt);
                prev = pt; first = false;
            }
        }
    }
}

// Traffic chart: two real series (download cyan, upload violet) from AppState history.
class ChartCtrl : Control
{
    public AppState S;
    public ChartCtrl() { TabStop = false; BackColor = Ink.Card; }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (Pen grid = new Pen(ColorTranslator.FromHtml("#1D3355"), 1))
            for (int i = 0; i < 4; i++)
            {
                int y = 6 + i * (Height - 14) / 3;
                g.DrawLine(grid, 0, y, Width - 1, y);
            }
        if (S == null || S.HistDown.Count < 2) return;
        DrawSeries(g, S.HistDown, Ink.Cyan);
        DrawSeries(g, S.HistUp, Ink.Violet);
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

// Decorative network map panel (visual only; labels carry the real data).
class MapCtrl : Control
{
    public MapCtrl() { TabStop = false; BackColor = ColorTranslator.FromHtml("#0B1526"); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (SolidBrush b = new SolidBrush(ColorTranslator.FromHtml("#27426B")))
            for (int x = 22; x < Width; x += 26)
                for (int y = 8; y < Height; y += 22)
                    g.FillEllipse(b, x, y, 3, 3);
        int cx = Width / 2, cy = Height / 2 - 6;
        using (Pen p1 = new Pen(Ink.Cyan, 1.6f)) g.DrawBezier(p1, 60, cy + 16, 170, 6, 240, 16, cx, cy);
        using (Pen p2 = new Pen(Ink.Violet, 1.6f)) g.DrawBezier(p2, cx, cy, 340, 12, 400, 26, Width - 56, cy + 14);
        using (Pen p3 = new Pen(Ink.Blue, 1.2f)) g.DrawBezier(p3, 60, cy + 16, 210, Height - 8, 360, Height - 14, Width - 56, cy + 14);
        using (SolidBrush b = new SolidBrush(Ink.Blue))
        {
            g.FillEllipse(b, 56, cy + 12, 8, 8);
            g.FillEllipse(b, Width - 60, cy + 10, 8, 8);
        }
        using (SolidBrush b = new SolidBrush(Ink.Cyan)) g.FillEllipse(b, cx - 5, cy - 5, 10, 10);
        using (Pen p = new Pen(Ink.Cyan, 1.2f)) g.DrawEllipse(p, cx - 12, cy - 12, 24, 24);
    }
}

// Dashboard form: reads the same shared AppState via host; power/restore/IP
// actions call the host methods, so nothing is rebuilt here.
class DashboardForm : Form
{
    CompactForm host;
    PulseDot dotD;
    Label lblStatusD, lblTimerD, lblCardSub, lblDCard, lblUpCard, lblPingCard, lblSrvSub;
    Label lblSessBig, lblSessSub, lblIPD, lblRegD, lblMapSub, lblTip2, lblSrvMs, lblSrvState, lblDetailD;
    Label lblSessBig2, lblSessSince, lblDurD, lblErrD, lblElevD, lblSideStatus, lblChartMax, lblAccD, lblTestD;
    DarkBtn btnConnectD;
    LinkTextBox txtLinkD;
    ComboBox cboAccD;
    bool syncingD;
    SparkCtrl sparkD, sparkU, sparkP;
    ChartCtrl chart;
    System.Windows.Forms.Timer uiT;
    Panel barFill;

    public DashboardForm(CompactForm hostForm)
    {
        host = hostForm;
        Text = "Atlan Breaker";
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(1200, 800);
        MinimumSize = new Size(1200, 800);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Ink.Bg;
        Font = Paint2.F(11, FontStyle.Regular);

        // ---- sidebar ----
        Panel side = new Panel(); side.Location = new Point(0, 0); side.Size = new Size(208, 800); side.BackColor = Ink.Bg2;
        side.Paint += delegate(object s, PaintEventArgs e) { using (Pen pen = new Pen(Ink.Line)) e.Graphics.DrawLine(pen, side.Width - 1, 0, side.Width - 1, side.Height); };
        Controls.Add(side);
        Panel mark = new Panel(); mark.Location = new Point(16, 18); mark.Size = new Size(36, 36); mark.BackColor = ColorTranslator.FromHtml("#0E5F86");
        mark.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(mark.ClientRectangle, 10)) { using (SolidBrush b = new SolidBrush(mark.BackColor)) g.FillPath(b, p); using (Pen pen = new Pen(Ink.Cyan, 2)) { pen.LineJoin = LineJoin.Round; g.DrawLines(pen, new Point[] { new Point(7, 24), new Point(14, 24), new Point(18, 12), new Point(22, 24), new Point(29, 24) }); } }
        };
        side.Controls.Add(mark);
        Lab(side, 60, 20, "Atlan Breaker", 12, FontStyle.Bold, Ink.Tx).BackColor = Ink.Bg2;
        Lab(side, 60, 44, UiText.Tagline, 9, FontStyle.Regular, Ink.Tx2).BackColor = Ink.Bg2;
        NavItem(side, 92, UiText.Dashboard, true, null);
        NavItem(side, 136, UiText.Compact, false, delegate { host.FocusCompact(); });
        NavItem(side, 180, UiText.Mini, false, delegate { host.ShowMini(); });
        NavItem(side, 224, UiText.Accounts, false, delegate { });
        BuildSidebarAccounts(side);
        lblSideStatus = Lab(side, 16, 742, "-", 9.5f, FontStyle.Regular, Ink.Tx2); lblSideStatus.BackColor = Ink.Bg2;

        // ---- topbar ----
        Panel chip = new Panel(); chip.BackColor = Ink.OkWeak; chip.Location = new Point(228, 14); chip.Size = new Size(240, 30);
        chip.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(chip.ClientRectangle, 15)) { using (SolidBrush b = new SolidBrush(chip.BackColor)) g.FillPath(b, p); using (Pen pen = new Pen(ColorTranslator.FromHtml("#0E5F86"))) g.DrawPath(pen, p); }
        };
        dotD = new PulseDot(); dotD.Location = new Point(12, 9); chip.Controls.Add(dotD);
        lblStatusD = Lab(chip, 30, 5, UiText.StatusFull(host.State.IsOn, host.State.AnyOn, host.State.HasAdapters), 10.5f, FontStyle.Bold, Ink.Tx); lblStatusD.BackColor = Ink.OkWeak;
        Controls.Add(chip);
        lblTimerD = Lab(this, 480, 19, "00:00:00", 12, FontStyle.Regular, Ink.Tx2); lblTimerD.BackColor = Ink.Bg;
        DashModeCell(822, UiText.Dashboard, true, null);
        DashModeCell(946, UiText.Compact, false, delegate { host.FocusCompact(); });
        DashModeCell(1070, UiText.Mini, false, delegate { host.ShowMini(); });

        // ---- metric cards ----
        Panel cConn = Card(228, 70, 240, 104);
        Panel check = new Panel(); check.Location = new Point(16, 29); check.Size = new Size(46, 46); check.BackColor = Ink.Card;
        check.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pen = new Pen(Ink.Cyan, 2.5f)) { pen.LineJoin = LineJoin.Round; pen.StartCap = LineCap.Round; g.DrawEllipse(pen, 2, 2, 42, 42); g.DrawLines(pen, new Point[] { new Point(14, 24), new Point(21, 31), new Point(33, 16) }); }
        };
        cConn.Controls.Add(check);
        Lab(cConn, 74, 30, UiText.Connection, 11, FontStyle.Bold, Ink.Tx);
        lblCardSub = LabW(cConn, 74, 52, 156, 40, "-", 9.5f, FontStyle.Regular, Ink.Tx2);

        Panel cDown = Card(480, 70, 168, 104);
        Lab(cDown, 16, 12, UiText.Download, 10, FontStyle.Regular, Ink.Tx2);
        lblDCard = Lab(cDown, 16, 30, "-", 20, FontStyle.Bold, Ink.Tx);
        sparkD = new SparkCtrl(); sparkD.Location = new Point(16, 66); sparkD.Size = new Size(136, 26); sparkD.LineCol = Ink.Cyan; sparkD.Data = host.State.HistDown; cDown.Controls.Add(sparkD);

        Panel cUp = Card(660, 70, 168, 104);
        Lab(cUp, 16, 12, UiText.Upload, 10, FontStyle.Regular, Ink.Tx2);
        lblUpCard = Lab(cUp, 16, 30, "-", 20, FontStyle.Bold, Ink.Tx);
        sparkU = new SparkCtrl(); sparkU.Location = new Point(16, 66); sparkU.Size = new Size(136, 26); sparkU.LineCol = Ink.Violet; sparkU.Data = host.State.HistUp; cUp.Controls.Add(sparkU);

        Panel cPing = Card(840, 70, 168, 104);
        Lab(cPing, 16, 12, UiText.Latency, 10, FontStyle.Regular, Ink.Tx2);
        lblPingCard = Lab(cPing, 16, 30, "-", 20, FontStyle.Bold, Ink.Tx);
        sparkP = new SparkCtrl(); sparkP.Location = new Point(16, 66); sparkP.Size = new Size(136, 26); sparkP.LineCol = Ink.Blue; sparkP.Data = host.State.HistPing; cPing.Controls.Add(sparkP);

        Panel cSrv = Card(1020, 70, 160, 104);
        Lab(cSrv, 16, 12, UiText.Server, 10, FontStyle.Regular, Ink.Tx2);
        Lab(cSrv, 16, 32, "Atlan DNS", 15, FontStyle.Bold, Ink.Tx);
        lblSrvSub = LabW(cSrv, 16, 58, 132, 36, "-", 9.5f, FontStyle.Regular, Ink.Tx2);

        // ---- middle row ----
        Panel cSess = Card(228, 186, 200, 218);
        Lab(cSess, 16, 12, UiText.Session, 10, FontStyle.Regular, Ink.Tx2);
        lblSessBig = Lab(cSess, 16, 32, "-", 19, FontStyle.Bold, Ink.Tx);
        lblSessSub = Lab(cSess, 16, 64, UiText.Download + " + " + UiText.Upload, 9.5f, FontStyle.Regular, Ink.Tx2);
        Lab(cSess, 16, 102, UiText.PublicIP, 10, FontStyle.Bold, Ink.Tx2);
        lblIPD = Lab(cSess, 16, 124, "...", 13, FontStyle.Bold, Ink.Tx);
        lblRegD = LabW(cSess, 16, 148, 170, 34, "", 9, FontStyle.Regular, Ink.Tx2);

        Panel cMap = new Panel(); cMap.Location = new Point(440, 186); cMap.Size = new Size(452, 218); cMap.BackColor = ColorTranslator.FromHtml("#0B1526");
        cMap.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(cMap.ClientRectangle, 14)) { using (SolidBrush b = new SolidBrush(cMap.BackColor)) g.FillPath(b, p); using (Pen pen = new Pen(Ink.Line)) g.DrawPath(pen, p); }
        };
        Controls.Add(cMap);
        Lab(cMap, 16, 12, UiText.ServerPerf, 10, FontStyle.Regular, Ink.Tx2).BackColor = ColorTranslator.FromHtml("#0B1526");
        Lab(cMap, 16, 32, AtlanCore.DnsHost, 17, FontStyle.Bold, Ink.Tx).BackColor = ColorTranslator.FromHtml("#0B1526");
        lblMapSub = Lab(cMap, 16, 62, "-", 10, FontStyle.Regular, Ink.Tx2); lblMapSub.BackColor = ColorTranslator.FromHtml("#0B1526");
        MapCtrl map = new MapCtrl(); map.Location = new Point(8, 88); map.Size = new Size(436, 96); cMap.Controls.Add(map);
        Panel tip = new Panel(); tip.Location = new Point(250, 84); tip.Size = new Size(170, 46); tip.BackColor = Ink.Elev;
        tip.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(tip.ClientRectangle, 10)) { using (SolidBrush b = new SolidBrush(Ink.Elev)) g.FillPath(b, p); using (Pen pen = new Pen(ColorTranslator.FromHtml("#4A6FA5"))) g.DrawPath(pen, p); }
        };
        cMap.Controls.Add(tip);
        Lab(tip, 12, 6, AtlanCore.ServerIP, 10.5f, FontStyle.Bold, Ink.Tx).BackColor = Ink.Elev;
        lblTip2 = Lab(tip, 12, 25, "-", 9, FontStyle.Regular, Ink.Tx2); lblTip2.BackColor = Ink.Elev;
        Lab(cMap, 16, 192, UiText.PublicIP + "  ->  Atlan DNS", 9.5f, FontStyle.Regular, Ink.Tx2).BackColor = ColorTranslator.FromHtml("#0B1526");

        Panel cAct = Card(904, 186, 276, 218);
        Lab(cAct, 16, 12, UiText.QuickActions, 12, FontStyle.Bold, Ink.Tx);
        btnConnectD = new DarkBtn(); btnConnectD.Text = UiText.Connect; btnConnectD.Primary = true;
        btnConnectD.Location = new Point(16, 42); btnConnectD.Size = new Size(244, 44);
        btnConnectD.Click += delegate { host.TogglePower(); }; cAct.Controls.Add(btnConnectD);
        DarkBtn bRestore = new DarkBtn(); bRestore.Text = UiText.Restore;
        bRestore.Location = new Point(16, 94); bRestore.Size = new Size(244, 44);
        bRestore.Click += delegate { host.RestoreDns(); }; cAct.Controls.Add(bRestore);
        DarkBtn bReg = new DarkBtn(); bReg.Text = UiText.ReRegister;
        bReg.Location = new Point(16, 146); bReg.Size = new Size(244, 44);
        bReg.Click += delegate { host.QueueRefresh(true); }; cAct.Controls.Add(bReg);

        // ---- bottom row ----
        Panel cChart = Card(228, 416, 412, 196);
        Lab(cChart, 16, 12, UiText.TrafficOverview, 12, FontStyle.Bold, Ink.Tx);
        Label leg1 = Lab(cChart, 16, 34, UiText.Download, 9.5f, FontStyle.Regular, Ink.Cyan);
        Label leg2 = Lab(cChart, 96, 34, UiText.Upload, 9.5f, FontStyle.Regular, Ink.Violet);
        lblChartMax = Lab(cChart, 252, 34, "", 9, FontStyle.Regular, Ink.Tx2); lblChartMax.Location = new Point(cChart.Width - lblChartMax.Width - 16, 34);
        chart = new ChartCtrl(); chart.Location = new Point(16, 56); chart.Size = new Size(380, 124); chart.S = host.State; cChart.Controls.Add(chart);

        Panel cPerf = Card(652, 416, 320, 196);
        Lab(cPerf, 16, 12, UiText.ServerPerf, 12, FontStyle.Bold, Ink.Tx);
        Lab(cPerf, 16, 38, AtlanCore.DnsHost, 12, FontStyle.Bold, Ink.Tx);
        Lab(cPerf, 16, 58, AtlanCore.ServerIP, 9.5f, FontStyle.Regular, Ink.Tx2);
        Panel track = new Panel(); track.Location = new Point(16, 84); track.Size = new Size(288, 8); track.BackColor = ColorTranslator.FromHtml("#1D3355");
        track.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(track.ClientRectangle, 4)) { using (SolidBrush b = new SolidBrush(track.BackColor)) g.FillPath(b, p); }
        };
        cPerf.Controls.Add(track);
        barFill = new Panel(); barFill.Location = new Point(16, 84); barFill.Size = new Size(288, 8); barFill.BackColor = Ink.Ok;
        barFill.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(barFill.ClientRectangle, 4)) { using (SolidBrush b = new SolidBrush(barFill.BackColor)) g.FillPath(b, p); }
        };
        cPerf.Controls.Add(barFill);
        lblSrvMs = Lab(cPerf, 16, 100, "-", 13, FontStyle.Bold, Ink.Tx);
        lblSrvState = Lab(cPerf, 16, 124, "", 9.5f, FontStyle.Regular, Ink.Ok);
        lblDetailD = LabW(cPerf, 16, 146, 288, 36, "", 9, FontStyle.Regular, Ink.Tx2);

        Panel cUse = Card(984, 416, 196, 196);
        Lab(cUse, 16, 12, UiText.Session, 12, FontStyle.Bold, Ink.Tx);
        lblSessBig2 = Lab(cUse, 16, 46, "-", 19, FontStyle.Bold, Ink.Tx); lblSessBig2.TextAlign = ContentAlignment.MiddleCenter; lblSessBig2.Location = new Point(16, 46); lblSessBig2.Size = new Size(164, 26);
        lblSessSince = Lab(cUse, 16, 78, "", 9.5f, FontStyle.Regular, Ink.Tx2); lblSessSince.TextAlign = ContentAlignment.MiddleCenter; lblSessSince.Size = new Size(164, 18);
        lblDurD = Lab(cUse, 16, 118, host.State.DurationText, 10, FontStyle.Regular, Ink.Tx2); lblDurD.TextAlign = ContentAlignment.MiddleCenter; lblDurD.Size = new Size(164, 18);

        lblErrD = LabW(this, 228, 628, 700, 20, "", 9.5f, FontStyle.Regular, Ink.Err); lblErrD.BackColor = Ink.Bg;
        lblElevD = Lab(this, 880, 628, "", 9, FontStyle.Regular, Ink.Tx2); lblElevD.BackColor = Ink.Bg;

        uiT = new System.Windows.Forms.Timer(); uiT.Interval = 1000;
        uiT.Tick += delegate { lblTimerD.Text = host.State.DurationText; lblDurD.Text = host.State.DurationText; };
        uiT.Start();

        UiFix.Fix(this);
        Shown += delegate { ThemeDwm.RoundWindowCorners(this); };
        KeyPreview = true;
        KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.Enter) { host.TogglePower(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.D1) { host.FocusCompact(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.D3) { host.ShowMini(); e.Handled = true; }
        };
    }

    Panel Card(int x, int y, int w, int h)
    {
        Panel p = new Panel(); p.Location = new Point(x, y); p.Size = new Size(w, h); p.BackColor = Ink.Card;
        p.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath gp = Paint2.Rounded(p.ClientRectangle, 14)) { using (SolidBrush b = new SolidBrush(Ink.Card)) g.FillPath(b, gp); using (Pen pen = new Pen(Ink.Line)) g.DrawPath(pen, gp); }
        };
        Controls.Add(p);
        return p;
    }

    Label Lab(Control parent, int x, int y, string text, float size, FontStyle st, Color col)
    {
        Label l = new Label(); l.Text = text; l.Font = Paint2.F(size, st); l.ForeColor = col;
        l.Location = new Point(x, y); l.AutoSize = true; l.BackColor = Color.Transparent;
        parent.Controls.Add(l);
        return l;
    }

    Label LabW(Control parent, int x, int y, int w, int h, string text, float size, FontStyle st, Color col)
    {
        Label l = Lab(parent, x, y, text, size, st, col);
        l.AutoSize = false; l.Size = new Size(w, h);
        return l;
    }

    void NavItem(Panel parent, int y, string text, bool on, EventHandler click)
    {
        Panel p = new Panel(); p.Location = new Point(14, y); p.Size = new Size(180, 36); p.BackColor = on ? ColorTranslator.FromHtml("#0E5F86") : Ink.Bg2;
        p.Cursor = Cursors.Hand;
        p.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            if (on) { using (GraphicsPath gp = Paint2.Rounded(p.ClientRectangle, 10)) { using (SolidBrush b = new SolidBrush(p.BackColor)) g.FillPath(b, gp); using (Pen pen = new Pen(ColorTranslator.FromHtml("#2BB3F0"))) g.DrawPath(pen, gp); } }
        };
        Label l = Lab(p, 12, 8, text, 11, on ? FontStyle.Bold : FontStyle.Regular, on ? Color.White : Ink.Tx2);
        l.BackColor = p.BackColor;
        if (click != null) p.Click += click;
        parent.Controls.Add(p);
    }

    void DashModeCell(int x, string text, bool on, EventHandler click)
    {
        Panel p = new Panel(); p.Location = new Point(x, 13); p.Size = new Size(120, 34); p.Cursor = Cursors.Hand;
        p.BackColor = on ? ColorTranslator.FromHtml("#2BB3F0") : Ink.Surface1;
        p.Paint += delegate(object ss, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rr = new Rectangle(1, 1, p.Width - 2, p.Height - 2);
            if (on) Paint2.SoftShadow(g, rr, 11);
            using (GraphicsPath gp = Paint2.Rounded(rr, 11)) { using (LinearGradientBrush br = new LinearGradientBrush(rr, on ? ColorTranslator.FromHtml("#4CC3FF") : Ink.Surface2, on ? ColorTranslator.FromHtml("#1B9FEF") : Ink.Surface1, 90f)) g.FillPath(br, gp); using (Pen pen = new Pen(on ? ColorTranslator.FromHtml("#7DD3FC") : Ink.Line)) g.DrawPath(pen, gp); }
            using (Font f = Paint2.F(11, on ? FontStyle.Bold : FontStyle.Regular))
            using (SolidBrush b = new SolidBrush(on ? Color.White : Ink.Tx2))
            {
                StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                g.DrawString(text, f, b, p.ClientRectangle, sf);
            }
        };
        if (click != null) p.Click += click;
        Controls.Add(p);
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

    public void UpdateFromState()
    {
        AppState S = host.State;
        lblStatusD.Text = UiText.StatusFull(S.IsOn, S.AnyOn, S.HasAdapters);
        lblTimerD.Text = S.DurationText;
        if (!S.HasAdapters) { dotD.Dot = Ink.Err; dotD.StartStop(false); }
        else if (S.IsOn) { dotD.Dot = Ink.Ok; dotD.StartStop(true); }
        else if (S.AnyOn) { dotD.Dot = Ink.Warn; dotD.StartStop(false); }
        else { dotD.Dot = Ink.Tx2; dotD.StartStop(false); }
        dotD.Invalidate();
        lblCardSub.Text = UiText.StatusFull(S.IsOn, S.AnyOn, S.HasAdapters);
        lblDCard.Text = S.DownMbps < 0 ? "-" : S.DownMbps.ToString("0.0") + " Mbps";
        lblUpCard.Text = S.UpMbps < 0 ? "-" : S.UpMbps.ToString("0.0") + " Mbps";
        lblPingCard.Text = S.Ping < 0 ? "-" : S.Ping + " ms";
        lblSrvSub.Text = AtlanCore.ServerIP + (S.Ping < 0 ? " - " + UiText.NotFound : " - " + S.Ping + " ms");
        lblSessBig.Text = CompactForm.FormatBytes(S.SessionBytes);
        lblSessSub.Text = UiText.Download + " · " + UiText.Upload + (S.Since.HasValue ? " · " + S.Since.Value.ToString("HH:mm") : "");
        lblIPD.Text = S.PublicIP ?? UiText.NotFound;
        lblRegD.Text = UiText.MapServiceMessage(S.RegMsg);
        lblMapSub.Text = AtlanCore.ServerIP + "  -  " + (S.Ping < 0 ? UiText.NotFound : S.Ping + " ms");
        lblTip2.Text = UiText.StatusShort(S.IsOn, S.AnyOn, S.HasAdapters);
        lblSrvMs.Text = S.Ping < 0 ? UiText.NotFound : S.Ping + " ms";
        lblSrvState.Text = S.Ping < 0 ? UiText.ServerNoReply : UiText.ServerReplying;
        lblSrvState.ForeColor = S.Ping < 0 ? Ink.Err : Ink.Ok;
        barFill.BackColor = S.Ping < 0 ? Ink.Err : Ink.Ok;
        barFill.Invalidate();
        lblDetailD.Text = S.Detail;
        lblSessBig2.Text = CompactForm.FormatBytes(S.SessionBytes);
        lblSessSince.Text = S.Since.HasValue ? S.Since.Value.ToString("HH:mm") : "";
        lblDurD.Text = S.DurationText;
        lblErrD.Text = UiText.MapServiceMessage(S.Error ?? "");
        lblElevD.Text = S.Elevated ? UiText.ElevatedNote : UiText.NeedsAdmin;
        lblElevD.Location = new Point(1180 - lblElevD.Width, 628);
        lblSideStatus.Text = UiText.StatusFull(S.IsOn, S.AnyOn, S.HasAdapters);
        btnConnectD.Text = S.IsOn ? UiText.Disconnect : UiText.Connect;
        btnConnectD.Primary = !S.IsOn;
        btnConnectD.Enabled = !host.IsBusy;
        btnConnectD.Invalidate();
        lblAccD.Text = UiText.AccountLabelText(S.AccountLabel).Replace("  ·  ", "  ·\n");
        SyncDashCombo();
        lblTestD.Text = UiText.MapServiceMessage(S.TestMsg);
        double mx = 0;
        foreach (double v in S.HistDown) if (v > mx) mx = v;
        foreach (double v in S.HistUp) if (v > mx) mx = v;
        lblChartMax.Text = mx > 0 ? UiText.ChartMax + " " + mx.ToString("0.0") + " Mbps" : "";
        lblChartMax.Location = new Point(cChartWidth() - lblChartMax.Width - 16, 34);
        sparkD.Invalidate(); sparkU.Invalidate(); sparkP.Invalidate(); chart.Invalidate();
    }

    // Account controls live in the sidebar (shared service, same as Compact).
    Panel accListD;
    void BuildSidebarAccounts(Panel side)
    {
        Lab(side, 16, 232, UiText.Accounts, 11, FontStyle.Bold, Ink.Tx).BackColor = Ink.Bg2;
        lblAccD = LabW(side, 16, 254, 176, 34, "", 9, FontStyle.Regular, Ink.Tx2); lblAccD.BackColor = Ink.Bg2;
        accListD = new FlatScrollPanel(); accListD.Location = new Point(12, 292); accListD.Size = new Size(184, 100); accListD.BackColor = Ink.Bg2; side.Controls.Add(accListD);
        Lab(side, 16, 398, UiText.AccountLink, 9.5f, FontStyle.Bold, Ink.Tx).BackColor = Ink.Bg2;
        txtLinkD = new LinkTextBox(); txtLinkD.Placeholder = UiText.Paste; txtLinkD.Location = new Point(16, 418); txtLinkD.Size = new Size(92, 40); txtLinkD.Enter += delegate { AddDashLink(); }; side.Controls.Add(txtLinkD);
        DarkBtn bAddD = new DarkBtn(); bAddD.Text = UiText.AddAccount; bAddD.Primary = true; bAddD.IconKind = "add"; bAddD.Location = new Point(116, 418); bAddD.Size = new Size(82, 40);
        bAddD.Click += delegate { AddDashLink(); }; side.Controls.Add(bAddD);
        Lab(side, 16, 462, UiText.LinkHelp, 8.5f, FontStyle.Regular, Ink.Tx2).BackColor = Ink.Bg2;
        DarkBtn bTestD = new DarkBtn(); bTestD.Text = UiText.TestConn; bTestD.IconKind = "test"; bTestD.Location = new Point(16, 482); bTestD.Size = new Size(176, 36);
        bTestD.Click += delegate { host.RunTestFromDashboard(); }; side.Controls.Add(bTestD);
        lblTestD = LabW(side, 16, 524, 176, 64, "", 9, FontStyle.Regular, Ink.Tx2); lblTestD.BackColor = Ink.Bg2;
    }

    void SyncDashCombo()
    {
        if (accListD == null) return;
        syncingD = true;
        try
        {
            accListD.Controls.Clear();
            if (host.AccountCount() == 0)
            {
                Label none = new Label(); none.Text = UiText.NoAccountYet; none.Font = Paint2.F(9.5f, FontStyle.Regular); none.ForeColor = Ink.Tx2; none.Location = new Point(4, 14); none.AutoSize = true; none.BackColor = Ink.Bg2; accListD.Controls.Add(none);
            }
            else
            {
                int top = 0;
                for (int i = 0; i < host.AccountCount(); i++)
                {
                    int idx = i;
                    AccountRow row = new AccountRow();
                    row.Index = idx;
                    row.LabelText = UiText.AccountRowLabel(idx + 1);
                    row.SubText = AtlanCore.ShortToken(host.AccountToken(idx));
                    row.Selected = idx == host.ActiveAccountIndex();
                    row.Location = new Point(0, top); row.Size = new Size(176, 48);
                    row.Pick += delegate { if (host.SwitchAccountFrom(idx)) host.QueueRefresh(true); };
                    row.Delete += delegate { host.RemoveAccountFrom(idx); host.QueueRefresh(true); };
                    accListD.Controls.Add(row);
                    top += 54;
                }
            }
        }
        finally { syncingD = false; }
    }

    void AddDashLink()
    {
        string msg;
        if (host.AddAccountFrom(txtLinkD.RealText, out msg)) { txtLinkD.Clear(); lblTestD.Text = UiText.MapServiceMessage(msg); host.QueueRefresh(true); }
        else lblTestD.Text = UiText.MapServiceMessage(msg);
    }

    int cChartWidth() { return 412; }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Dashboard never truly closes the app; hide instead (host tray owns lifetime).
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool d)
    {
        if (d && uiT != null) uiT.Dispose();
        base.Dispose(d);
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
        // honour last mode only on a plain start
        if (!elevated && !mini && !dash)
        {
            Dictionary<string, object> s = AtlanCore.LoadSettings();
            string last = AtlanCore.GetStr(s, "last_mode", "compact");
            if (last == "mini") mini = true;
            else if (last == "dashboard") dash = true;
        }

        ServicePointManager.Expect100Continue = false;
        ServicePointManager.DefaultConnectionLimit = 20;
        try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }

        Theme.Load();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new CompactForm(elevated, mini, dash));
    }
}
