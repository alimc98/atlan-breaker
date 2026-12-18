using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AtlanBreaker.Core
{
public class AdapterInfo2
{
    public string Name;
    public int Index;
    public List<string> Servers = new List<string>();
    public bool HasAtlan { get { return Servers.Contains(AtlanCore.ServerIP); } }
    public string ServersText { get { return Servers.Count == 0 ? "-" : string.Join(", ", Servers.ToArray()); } }
}

public static class AtlanCore
{
    public const string PanelHost = "my.atlanbr.ir";
    public const string ServerIP = "94.184.37.126";
    public const string CredsFile = "atlan-dns.txt";
    public const string BackupFile = "atlan-dns-backup.json";
    public const string SettingsFile = "atlan-breaker.json";

    // Shared client (replaces per-request HttpWebRequest in the WinForms build).
    static readonly HttpClient Http = CreateHttpClient();

    static HttpClient CreateHttpClient()
    {
        HttpClient c = new HttpClient();
        c.Timeout = Timeout.InfiniteTimeSpan;
        c.DefaultRequestHeaders.UserAgent.ParseAdd("AtlanBreaker/1.0");
        return c;
    }

    static string GetString(string url, int timeoutMs)
    {
        using (CancellationTokenSource cts = new CancellationTokenSource(timeoutMs))
        using (HttpResponseMessage resp = Http.GetAsync(url, cts.Token).GetAwaiter().GetResult())
        {
            string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            return body;
        }
    }

    static int GetStatus(string url, int timeoutMs, out string body)
    {
        using (CancellationTokenSource cts = new CancellationTokenSource(timeoutMs))
        using (HttpResponseMessage resp = Http.GetAsync(url, cts.Token).GetAwaiter().GetResult())
        {
            body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            return (int)resp.StatusCode;
        }
    }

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
                Dictionary<string, object> d = JsonCompat.Deserialize<Dictionary<string, object>>(text);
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

    static bool IsWindowsPlatform { get { return RuntimeInformation.IsOSPlatform(OSPlatform.Windows); } }

    [DllImport("libc", EntryPoint = "getuid")]
    static extern uint GetUid();

    public static bool IsAdmin()
    {
        try
        {
            if (IsWindowsPlatform)
            {
                using (System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent())
                {
                    System.Security.Principal.WindowsPrincipal p = new System.Security.Principal.WindowsPrincipal(id);
                    return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                }
            }
            return GetUid() == 0;
        }
        catch { return false; }
    }

    public static bool ElevateMe()
    {
        if (!IsWindowsPlatform) return false; // Linux/macOS: run the app via pkexec/sudo instead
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
                    string ip = ParseIP(GetString(u, 6000));
                    lock (gate) { if (found == null && ip != null) found = ip; if (ip == null) fails.Add(u + ": no IP"); }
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
            string body;
            int code = GetStatus("https://" + PanelHost + "/ddns/" + token, 15000, out body);
            if (code >= 200 && code < 300)
            {
                if (!string.IsNullOrEmpty(shownIP) && !body.Contains(shownIP)) { errText = "Panel replied, IP not seen"; return false; }
                return true;
            }
            errText = "Panel reply not OK (" + code + ")"; return false;
        }
        catch (Exception ex) { errText = ex.Message; return false; }
    }

    // Client portal page for a token (same secret as the DDNS link):
    // https://<PanelHost>/my/<token>. Parsed tolerantly; never throws.
    public static ServiceInfo FetchServiceInfo(string token, out string errText)
    {
        errText = null;
        if (string.IsNullOrEmpty(token)) { errText = "No account linked."; return new ServiceInfo(); }
        try
        {
            string body;
            int code = GetStatus("https://" + PanelHost + "/my/" + token, 15000, out body);
            if (code < 200 || code >= 300) { errText = "Panel reply not OK (" + code + ")"; return new ServiceInfo(); }
            return ServiceInfoParser.ParsePortal(body);
        }
        catch (Exception ex) { errText = ex.Message; return new ServiceInfo(); }
    }

    // Run a child process, capturing stdout+stderr concurrently (sequential
    // ReadToEnd can deadlock when the child fills the unread pipe buffer).
    // Never throws; missing binary or timeout yields what was captured ("").
    static string RunCmd(string file, string args, int timeoutMs)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = file;
            psi.Arguments = args;
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                Task<string> errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                try { outTask.Wait(2000); } catch { }
                try { errTask.Wait(2000); } catch { }
                string o = outTask.Status == TaskStatus.RanToCompletion ? outTask.Result : "";
                string e = errTask.Status == TaskStatus.RanToCompletion ? errTask.Result : "";
                return o + e;
            }
        }
        catch { return ""; }
    }

    static string RunPS(string script)
    {
        return RunCmd("powershell.exe",
            "-NoProfile -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"",
            30000);
    }

    public static List<AdapterInfo2> ListAdapters()
    {
        if (!IsWindowsPlatform) return ListAdaptersLinux();
        string script = "Get-NetIPInterface -AddressFamily IPv4 | Where-Object {$_.ConnectionState -eq 'Connected'} | ForEach-Object { $c = $null; try { $c = Get-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue } catch {}; [pscustomobject]@{ Name=$_.InterfaceAlias; Idx=$_.InterfaceIndex; Servers=@($c.ServerAddresses) } } | ConvertTo-Json -Compress";
        string text = (RunPS(script) ?? "").Trim();
        List<AdapterInfo2> list = new List<AdapterInfo2>();
        if (text.Length == 0) return list;
        try
        {
            string json = text.StartsWith("{") ? "[" + text + "]" : text;
            List<Dictionary<string, object>> rows = null;
            if (json.StartsWith("[")) rows = JsonCompat.Deserialize<List<Dictionary<string, object>>>(json);
            else rows = new List<Dictionary<string, object>> { JsonCompat.Deserialize<Dictionary<string, object>>(json) };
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
        if (!IsWindowsPlatform) return AdapterCountersLinux();
        Dictionary<string, long[]> map = new Dictionary<string, long[]>();
        string script = "Get-NetAdapterStatistics -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{ Name=$_.Name; Rx=[long]$_.ReceivedBytes; Tx=[long]$_.SentBytes } } | ConvertTo-Json -Compress";
        string text = (RunPS(script) ?? "").Trim();
        if (text.Length == 0) return map;
        try
        {
            string json = text.StartsWith("{") ? "[" + text + "]" : text;
            List<Dictionary<string, object>> rows = JsonCompat.Deserialize<List<Dictionary<string, object>>>(json);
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
        if (!IsWindowsPlatform) return SetDnsLinux(adapters);
        if (adapters.Count == 0) return "No active adapter found.";
        List<string> parts = new List<string>();
        foreach (AdapterInfo2 a in adapters)
            parts.Add("Set-DnsClientServerAddress -InterfaceIndex " + a.Index + " -ServerAddresses " + ServerIP + " -ErrorAction Stop");
        parts.Add("Get-DnsClientServerAddress -AddressFamily IPv4 | Select-Object InterfaceAlias, ServerAddresses | ConvertTo-Json -Compress");
        return RunPS(string.Join("; ", parts.ToArray()));
    }

    public static string RestoreOne(AdapterInfo2 a, List<string> ips)
    {
        if (!IsWindowsPlatform) return RestoreOneLinux(a, ips);
        if (ips != null && ips.Count > 0)
            return RunPS("Set-DnsClientServerAddress -InterfaceIndex " + a.Index + " -ServerAddresses " + string.Join(",", ips.ToArray()) + " -ErrorAction Stop");
        return RunPS("Set-DnsClientServerAddress -InterfaceIndex " + a.Index + " -ResetServerAddresses -ErrorAction Stop");
    }

    // ---- Linux platform: NetworkManager (nmcli) + systemd-resolved
    // (resolvectl) + /sys/class/net counters. Adapter identity is the
    // interface name (eth0, wlan0...); Index stays 0.

    static string QuoteArg(string s) { return "\"" + (s ?? "").Replace("\"", "\\\"") + "\""; }

    static List<string> SplitIps(string text)
    {
        List<string> ips = new List<string>();
        if (string.IsNullOrEmpty(text)) return ips;
        foreach (string tok in text.Split(new char[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string t = tok.Trim().TrimEnd(':');
            IPAddress ip;
            if (IPAddress.TryParse(t, out ip) && !ips.Contains(ip.ToString())) ips.Add(ip.ToString());
        }
        return ips;
    }

    // device -> NetworkManager connection name (active connections only)
    static Dictionary<string, string> NmcliActiveMap()
    {
        Dictionary<string, string> map = new Dictionary<string, string>();
        string text = RunCmd("nmcli", "-t -f NAME,DEVICE connection show --active", 8000);
        if (string.IsNullOrEmpty(text)) return map;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            int colon = line.LastIndexOf(':');
            if (colon <= 0 || colon >= line.Length - 1) continue;
            string conn = line.Substring(0, colon).Replace("\\:", ":");
            string dev = line.Substring(colon + 1).Trim();
            if (dev.Length > 0 && dev != "--") map[dev] = conn;
        }
        return map;
    }

    static List<string> ResolvectlDns(string iface)
    {
        string text = RunCmd("resolvectl", "dns " + iface, 5000);
        int close = text.IndexOf(')');
        if (close >= 0) text = text.Substring(close + 1);
        return SplitIps(text);
    }

    static List<string> NmcliDns(string conn)
    {
        return SplitIps(RunCmd("nmcli", "-g IP4.DNS connection show " + QuoteArg(conn), 8000));
    }

    static List<string> ResolvConfServers()
    {
        List<string> ips = new List<string>();
        try
        {
            if (File.Exists("/etc/resolv.conf"))
                foreach (string line in File.ReadAllLines("/etc/resolv.conf"))
                {
                    string t = line.Trim();
                    if (t.StartsWith("nameserver "))
                    {
                        IPAddress ip;
                        if (IPAddress.TryParse(t.Substring("nameserver ".Length).Trim(), out ip)) ips.Add(ip.ToString());
                    }
                }
        }
        catch { }
        return ips;
    }

    static List<AdapterInfo2> ListAdaptersLinux()
    {
        List<AdapterInfo2> list = new List<AdapterInfo2>();
        List<string> ifaces = new List<string>();
        try
        {
            foreach (string d in Directory.GetDirectories("/sys/class/net"))
            {
                string n = Path.GetFileName(d);
                if (n != "lo" && n.Length > 0) ifaces.Add(n);
            }
        }
        catch { }
        ifaces.Sort();
        Dictionary<string, string> conns = NmcliActiveMap();
        foreach (string iface in ifaces)
        {
            List<string> servers = ResolvectlDns(iface);
            if (servers.Count == 0 && conns.ContainsKey(iface)) servers = NmcliDns(conns[iface]);
            AdapterInfo2 a = new AdapterInfo2();
            a.Name = iface; a.Index = 0; a.Servers = servers;
            list.Add(a);
        }
        bool anyServers = false;
        foreach (AdapterInfo2 a in list) if (a.Servers.Count > 0) anyServers = true;
        if (!anyServers && list.Count > 0)
        {
            List<string> global = ResolvConfServers();
            foreach (AdapterInfo2 a in list) a.Servers = new List<string>(global);
        }
        return list;
    }

    static long ReadLongFile(string path)
    {
        try { long v; if (long.TryParse(File.ReadAllText(path).Trim(), out v)) return v; } catch { }
        return 0;
    }

    static Dictionary<string, long[]> AdapterCountersLinux()
    {
        Dictionary<string, long[]> map = new Dictionary<string, long[]>();
        try
        {
            foreach (string d in Directory.GetDirectories("/sys/class/net"))
            {
                string n = Path.GetFileName(d);
                if (n == "lo" || n.Length == 0) continue;
                map[n] = new long[] { ReadLongFile(Path.Combine(d, "statistics", "rx_bytes")), ReadLongFile(Path.Combine(d, "statistics", "tx_bytes")) };
            }
        }
        catch { }
        return map;
    }

    static string SetDnsLinux(List<AdapterInfo2> adapters)
    {
        if (adapters == null || adapters.Count == 0) return "No active adapter found.";
        Dictionary<string, string> conns = NmcliActiveMap();
        string log = "";
        foreach (AdapterInfo2 a in adapters)
        {
            string conn;
            if (!conns.TryGetValue(a.Name, out conn))
            {
                log += "Error: no NetworkManager connection for " + a.Name + "\n";
                continue;
            }
            log += RunCmd("nmcli", "connection modify " + QuoteArg(conn) + " ipv4.dns " + ServerIP + " ipv4.ignore-auto-dns yes", 10000);
            log += RunCmd("nmcli", "connection up " + QuoteArg(conn), 20000);
        }
        return log;
    }

    static string RestoreOneLinux(AdapterInfo2 a, List<string> ips)
    {
        Dictionary<string, string> conns = NmcliActiveMap();
        string conn;
        if (a == null || !conns.TryGetValue(a.Name, out conn))
            return "Error: no NetworkManager connection for " + (a == null ? "" : a.Name);
        string modify;
        if (ips != null && ips.Count > 0)
            modify = "connection modify " + QuoteArg(conn) + " ipv4.dns " + string.Join(" ", ips.ToArray()) + " ipv4.ignore-auto-dns yes";
        else
            modify = "connection modify " + QuoteArg(conn) + " ipv4.dns \"\" ipv4.ignore-auto-dns no";
        return RunCmd("nmcli", modify, 10000) + RunCmd("nmcli", "connection up " + QuoteArg(conn), 20000);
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
            File.WriteAllText(Path.Combine(ExeDir, BackupFile), JsonCompat.Serialize(doc));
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
            Dictionary<string, object> doc = JsonCompat.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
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
                return JsonCompat.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
        }
        catch { }
        return new Dictionary<string, object>();
    }
    public static void SaveSettings(Dictionary<string, object> s)
    {
        try { File.WriteAllText(Path.Combine(ExeDir, SettingsFile), JsonCompat.Serialize(s)); } catch { }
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
                    int segLen = 6;
                    int i = p.IndexOf("/ddns/", StringComparison.OrdinalIgnoreCase);
                    if (i < 0) { i = p.IndexOf("/my/", StringComparison.OrdinalIgnoreCase); segLen = 4; }
                    if (i >= 0)
                    {
                        string rest = p.Substring(i + segLen);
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
            try { s = JsonCompat.Deserialize<Dictionary<string, object>>(raw); parsed = s != null; } catch { parsed = false; }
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
}
