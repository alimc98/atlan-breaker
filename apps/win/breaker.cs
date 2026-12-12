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

// Atlan Breaker (Windows) - Compact + Mini modes, one shared AppState.
// Dashboard mode is intentionally not built in this stage.
// Core networking is carried over from gui.cs unchanged in behaviour:
// register public IP by token, set/restore adapter DNS (94.184.37.126),
// backup before change, UAC elevation when not admin.

static class Ink
{
    public static readonly Color Bg = ColorTranslator.FromHtml("#080D17");
    public static readonly Color Bg2 = ColorTranslator.FromHtml("#0D1523");
    public static readonly Color Card = ColorTranslator.FromHtml("#111C2D");
    public static readonly Color Elev = ColorTranslator.FromHtml("#18263B");
    public static readonly Color Line = ColorTranslator.FromHtml("#1E2E47");
    public static readonly Color Blue = ColorTranslator.FromHtml("#20B9F5");
    public static readonly Color Cyan = ColorTranslator.FromHtml("#19D6D0");
    public static readonly Color Violet = ColorTranslator.FromHtml("#9365F5");
    public static readonly Color Ok = ColorTranslator.FromHtml("#19C995");
    public static readonly Color Warn = ColorTranslator.FromHtml("#E9AA47");
    public static readonly Color Err = ColorTranslator.FromHtml("#EA5C70");
    public static readonly Color Tx = ColorTranslator.FromHtml("#EDF4FF");
    public static readonly Color Tx2 = ColorTranslator.FromHtml("#91A1B8");
    public static readonly Color OkWeak = ColorTranslator.FromHtml("#0D2B22");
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
    public string PublicIP;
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
    string token;
    public StateService()
    {
        token = AtlanCore.ReadToken();
        prevCounters = new Dictionary<string, long[]>();
        prevAt = DateTime.MinValue;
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
            }
        }
        if (cur.Count > 0) { prevCounters = cur; prevAt = now; }

        S.Ping = AtlanCore.PingMs();

        if (announceIP)
        {
            if (token == null) { S.RegMsg = "Token file not found next to the app."; S.PublicIP = null; }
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
        GraphicsPath p = new GraphicsPath(); int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    public static Font F(float s, FontStyle st) { return new Font("Segoe UI", s, st, GraphicsUnit.Point); }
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
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddEllipse(outer);
            using (LinearGradientBrush br = new LinearGradientBrush(outer,
                IsOn ? ColorTranslator.FromHtml("#0E7A5F") : (Hover ? ColorTranslator.FromHtml("#2EA8E8") : Ink.Blue),
                IsOn ? Ink.Ok : ColorTranslator.FromHtml("#0D6FA8"), 60f))
                g.FillPath(br, p);
            using (Pen pen = new Pen(Color.FromArgb(120, Color.White))) g.DrawPath(pen, p);
        }
        using (Pen pen = new Pen(Color.White, 5))
        {
            pen.LineJoin = LineJoin.Round; pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
            g.DrawArc(pen, cx - 26, cy - 30, 52, 52, -55, 250);
            g.DrawLine(pen, cx, cy - 34, cx, cy - 6);
        }
        using (Font f = Paint2.F(11, FontStyle.Bold))
        using (SolidBrush b = new SolidBrush(Color.White))
        {
            StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
            g.DrawString(Busy ? "..." : (IsOn ? "ON" : "OFF"), f, b, new RectangleF(0, cy + 34, Width, 24), sf);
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

// Flat dark button
class DarkBtn : Button
{
    public bool Primary;
    public DarkBtn()
    {
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 1;
        FlatAppearance.BorderColor = Ink.Line; FlatAppearance.MouseOverBackColor = Ink.Elev;
        BackColor = Ink.Card; ForeColor = Ink.Tx; Font = Paint2.F(11, FontStyle.Regular);
        Cursor = Cursors.Hand; Height = 38;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = Paint2.Rounded(ClientRectangle, 10))
        {
            using (SolidBrush b = new SolidBrush(Primary ? (Enabled ? ColorTranslator.FromHtml("#0D7FB8") : Ink.Elev) : BackColor)) g.FillPath(b, p);
            using (Pen pen = new Pen(Primary ? ColorTranslator.FromHtml("#2EA8E8") : Ink.Line)) g.DrawPath(pen, p);
        }
        StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
        g.DrawString(Text, Font, new SolidBrush(ForeColor), ClientRectangle, sf);
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

// Compact form: host window. Owns Mini form, tray icon, timers, AppState.
class CompactForm : Form
{
    StateService svc = new StateService();
    AppState S { get { return svc.S; } }
    MiniForm mini;
    NotifyIcon tray;
    System.Windows.Forms.Timer tickTimer, uiTimer;
    bool busy, elevated, exitApp;
    bool refreshQueued;

    PulseDot dot;
    Label lblStatus, lblTimer, lblServer, lblDown, lblUp, lblPing, lblIP, lblReg, lblDetail, lblErr, lblSession;
    PowerBtn power;
    DarkBtn btnRestore, btnRecheck;
    Panel modeDashboard, modeCompact, modeMini;
    Dictionary<string, object> settings;

    public CompactForm(bool elevatedFlag, bool startMini)
    {
        elevated = elevatedFlag; S.Elevated = elevatedFlag;
        settings = AtlanCore.LoadSettings();

        Text = "Atlan Breaker";
        StartPosition = FormStartPosition.Manual;
        int sx = AtlanCore.GetInt(settings, "compact_x", -1), sy = AtlanCore.GetInt(settings, "compact_y", -1);
        if (sx >= 0) Location = new Point(sx, sy); else StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(420, 640);
        MinimumSize = new Size(400, 600);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Ink.Bg;
        Font = Paint2.F(11, FontStyle.Regular);

        // header
        Panel header = new Panel(); header.Dock = DockStyle.Top; header.Height = 58; header.BackColor = Ink.Bg2;
        header.Paint += delegate(object s, PaintEventArgs e)
        {
            using (Pen pen = new Pen(Ink.Line)) e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        Label mark = new Label(); mark.Text = "AB"; mark.Font = Paint2.F(13, FontStyle.Bold); mark.ForeColor = Ink.Cyan;
        mark.Location = new Point(16, 15); mark.Size = new Size(38, 26); header.Controls.Add(mark);
        Label name = new Label(); name.Text = "Atlan Breaker"; name.Font = Paint2.F(13, FontStyle.Bold); name.ForeColor = Ink.Tx;
        name.Location = new Point(54, 10); name.AutoSize = true; header.Controls.Add(name);
        Label tag = new Label(); tag.Text = "Break the Barriers"; tag.Font = Paint2.F(9, FontStyle.Regular); tag.ForeColor = Ink.Tx2;
        tag.Location = new Point(54, 32); tag.AutoSize = true; header.Controls.Add(tag);
        Controls.Add(header);

        int y = 74;
        // status chip + timer
        Panel chip = new Panel(); chip.BackColor = Ink.OkWeak; chip.Location = new Point(20, y); chip.Size = new Size(150, 30);
        chip.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(chip.ClientRectangle, 15)) { using (SolidBrush b = new SolidBrush(chip.BackColor)) g.FillPath(b, p); using (Pen pen = new Pen(ColorTranslator.FromHtml("#14532D"))) g.DrawPath(pen, p); }
        };
        dot = new PulseDot(); dot.Location = new Point(12, 9); chip.Controls.Add(dot);
        lblStatus = new Label(); lblStatus.Text = "Checking"; lblStatus.Font = Paint2.F(10.5f, FontStyle.Bold); lblStatus.ForeColor = Ink.Tx;
        lblStatus.Location = new Point(30, 5); lblStatus.AutoSize = true; chip.Controls.Add(lblStatus);
        Controls.Add(chip);

        lblTimer = new Label(); lblTimer.Text = "00:00:00"; lblTimer.Font = Paint2.F(11, FontStyle.Regular); lblTimer.ForeColor = Ink.Tx2;
        lblTimer.Location = new Point(182, y + 5); lblTimer.AutoSize = true; Controls.Add(lblTimer);

        // power
        power = new PowerBtn(); power.Location = new Point(420 / 2 - 78, y + 44);
        power.Click += delegate { TogglePower(); };
        Controls.Add(power);

        lblServer = new Label(); lblServer.Text = "Atlan DNS - " + AtlanCore.DnsHost; lblServer.Font = Paint2.F(10, FontStyle.Regular); lblServer.ForeColor = Ink.Tx2;
        lblServer.Location = new Point(20, y + 208); lblServer.Size = new Size(380, 20); lblServer.TextAlign = ContentAlignment.MiddleCenter; Controls.Add(lblServer);

        // stats row
        Panel stats = new Panel(); stats.Location = new Point(20, y + 234); stats.Size = new Size(380, 78); stats.BackColor = Ink.Card;
        stats.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(stats.ClientRectangle, 12)) { using (SolidBrush b = new SolidBrush(Ink.Card)) g.FillPath(b, p); using (Pen pen = new Pen(Ink.Line)) g.DrawPath(pen, p); }
        };
        lblDown = StatCol(stats, 18, "Download", Ink.Cyan);
        lblUp = StatCol(stats, 140, "Upload", Ink.Violet);
        lblPing = StatCol(stats, 262, "Ping", Ink.Blue);
        Controls.Add(stats);

        // IP row
        y = y + 326;
        Label capIP = new Label(); capIP.Text = "Public IP (this line)"; capIP.Font = Paint2.F(10, FontStyle.Bold); capIP.ForeColor = Ink.Tx2; capIP.Location = new Point(20, y); capIP.AutoSize = true; Controls.Add(capIP);
        lblIP = new Label(); lblIP.Text = "..."; lblIP.Font = Paint2.F(15, FontStyle.Bold); lblIP.ForeColor = Ink.Tx; lblIP.Location = new Point(20, y + 22); lblIP.AutoSize = true; Controls.Add(lblIP);
        lblReg = new Label(); lblReg.Text = ""; lblReg.Font = Paint2.F(9.5f, FontStyle.Regular); lblReg.ForeColor = Ink.Tx2; lblReg.Location = new Point(20, y + 50); lblReg.AutoSize = true; Controls.Add(lblReg);
        btnRecheck = new DarkBtn(); btnRecheck.Text = "Register IP again"; btnRecheck.Location = new Point(244, y + 26); btnRecheck.Size = new Size(156, 36);
        btnRecheck.Click += delegate { QueueRefresh(true); }; Controls.Add(btnRecheck);

        lblSession = new Label(); lblSession.Text = "Session traffic: -"; lblSession.Font = Paint2.F(9.5f, FontStyle.Regular); lblSession.ForeColor = Ink.Tx2;
        lblSession.Location = new Point(20, y + 74); lblSession.AutoSize = true; Controls.Add(lblSession);

        btnRestore = new DarkBtn(); btnRestore.Text = "Restore previous DNS";
        btnRestore.Location = new Point(20, y + 98); btnRestore.Size = new Size(380, 40);
        btnRestore.Click += delegate { RestoreDns(); }; Controls.Add(btnRestore);

        lblDetail = new Label(); lblDetail.Font = Paint2.F(9, FontStyle.Regular); lblDetail.ForeColor = Ink.Tx2;
        lblDetail.Location = new Point(20, y + 144); lblDetail.Size = new Size(380, 18); lblDetail.TextAlign = ContentAlignment.MiddleLeft; Controls.Add(lblDetail);
        lblErr = new Label(); lblErr.Font = Paint2.F(9.5f, FontStyle.Regular); lblErr.ForeColor = Ink.Err;
        lblErr.Location = new Point(20, y + 164); lblErr.Size = new Size(380, 18); Controls.Add(lblErr);

        // mode bar: Dashboard comes in the next stage (kept visible, disabled)
        Panel modes = new Panel(); modes.Location = new Point(20, ClientSize.Height - 54); modes.Size = new Size(380, 38); modes.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        modeDashboard = ModeCell(modes, 0, "Dashboard", false);
        modeDashboard.Click += delegate { MessageBox.Show(this, "Dashboard arrives in the next stage.\nCompact and Mini are ready now.", "Atlan Breaker", MessageBoxButtons.OK, MessageBoxIcon.Information); };
        modeCompact = ModeCell(modes, 128, "Compact", true);
        modeCompact.Click += delegate { FocusCompact(); };
        modeMini = ModeCell(modes, 256, "Mini", false);
        modeMini.Click += delegate { ShowMini(); };
        Controls.Add(modes);

        // note about elevation (bottom-left small, above modes is crowded: put in header tooltip area)
        Label note = new Label(); note.Text = elevated ? "Running as administrator" : "DNS change needs administrator";
        note.Font = Paint2.F(8.5f, FontStyle.Regular); note.ForeColor = Ink.Tx2; note.Location = new Point(20, ClientSize.Height - 72); note.AutoSize = true; note.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        Controls.Add(note);

        // tray
        tray = new NotifyIcon();
        tray.Text = "Atlan Breaker";
        try { string ico = Path.Combine(AtlanCore.ExeDir, "icon.ico"); tray.Icon = File.Exists(ico) ? new Icon(ico) : SystemIcons.Application; }
        catch { tray.Icon = SystemIcons.Application; }
        tray.Visible = true;
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("Open Compact", null, delegate { ShowCompactFromTray(); });
        menu.Items.Add("Open Mini", null, delegate { ShowMini(); });
        menu.Items.Add("Connect / Disconnect DNS", null, delegate { TogglePower(); });
        menu.Items.Add("-");
        menu.Items.Add("Exit", null, delegate { exitApp = true; Close(); });
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { ShowCompactFromTray(); };

        mini = new MiniForm(this);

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
            if (startMini) ShowMini();
        };
        FormClosing += Compact_FormClosing;
        Resize += delegate { if (WindowState == FormWindowState.Minimized) HideToTray(); };
    }

    Panel ModeCell(Panel parent, int x, string text, bool on)
    {
        Panel p = new Panel(); p.Location = new Point(x, 0); p.Size = new Size(124, 38); p.Cursor = Cursors.Hand;
        p.BackColor = on ? ColorTranslator.FromHtml("#0E5F86") : Ink.Card;
        p.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath gp = Paint2.Rounded(p.ClientRectangle, 9)) { using (SolidBrush b = new SolidBrush(p.BackColor)) g.FillPath(b, gp); using (Pen pen = new Pen(on ? ColorTranslator.FromHtml("#147FAE") : Ink.Line)) g.DrawPath(pen, gp); }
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
        lblStatus.Text = S.StatusText;
        lblTimer.Text = S.DurationText;
        lblDown.Text = S.DownMbps < 0 ? "-" : S.DownMbps.ToString("0.0") + " Mbps";
        lblUp.Text = S.UpMbps < 0 ? "-" : S.UpMbps.ToString("0.0") + " Mbps";
        lblPing.Text = S.Ping < 0 ? "-" : S.Ping + " ms";
        lblIP.Text = S.PublicIP ?? "not found";
        lblReg.Text = S.RegMsg;
        lblDetail.Text = S.Detail;
        lblErr.Text = S.Error ?? "";
        lblSession.Text = "Session traffic: " + FormatBytes(S.SessionBytes) + (S.Since.HasValue ? "  -  since " + S.Since.Value.ToString("HH:mm") : "");
        btnRestore.Enabled = !busy;
        btnRecheck.Enabled = !busy;
        tray.Text = "Atlan Breaker - " + S.StatusText;
        if (mini != null) mini.UpdateFromState();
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

    static string FormatBytes(long b)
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

    // Shared power logic used by Compact power button, Mini power button, tray menu.
    public void TogglePower()
    {
        if (busy) return;
        if (S.IsOn) { RestoreDns(); return; } // power off = restore previous DNS
        // turn on
        if (!AtlanCore.IsAdmin())
        {
            if (AtlanCore.ElevateMe()) { S.Error = ""; lblErr.Text = ""; MessageBox.Show(this, "Click Yes in the Windows prompt.\nThe app reopens with administrator rights and turns DNS on.", "Atlan Breaker", MessageBoxButtons.OK, MessageBoxIcon.Information); }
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
            if (AtlanCore.ElevateMe()) MessageBox.Show(this, "Click Yes in the Windows prompt.\nThe app reopens with administrator rights.", "Atlan Breaker", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
        mini.ApplySavedPos();
        mini.Show();
        mini.BringToFront();
        Hide();
    }

    public void FocusCompact()
    {
        if (mini.Visible) mini.Hide();
        Show();
        WindowState = FormWindowState.Normal;
        BringToFront(); Activate();
    }

    void ShowCompactFromTray()
    {
        if (mini.Visible) mini.Hide();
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
        if (tickTimer != null) tickTimer.Stop();
        if (uiTimer != null) uiTimer.Stop();
    }

    public void SaveWindowPos()
    {
        try
        {
            if (WindowState == FormWindowState.Normal) { settings["compact_x"] = Location.X; settings["compact_y"] = Location.Y; }
            if (mini != null && mini.Visible) { settings["mini_x"] = mini.Location.X; settings["mini_y"] = mini.Location.Y; }
            settings["last_mode"] = (mini != null && mini.Visible) ? "mini" : "compact";
            AtlanCore.SaveSettings(settings);
        }
        catch { }
    }

    public AppState State { get { return S; } }
    public bool IsBusy { get { return busy; } }
}

// Mini floating widget form. Reads the same AppState via host.
class MiniForm : Form
{
    CompactForm host;
    PulseDot dot;
    Label lblName, lblDown, lblUp, lblServer;
    Button btnPower, btnExpand, btnClose;
    bool dragging; Point dragOff;

    const int WM_NCLBUTTONDOWN = 0xA1; const int HTCAPTION = 0x2;
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    public MiniForm(CompactForm hostForm)
    {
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
            { g.FillPath(br, p); using (Pen pen = new Pen(ColorTranslator.FromHtml("#2B5A83"))) g.DrawPath(pen, p); }
        };

        Panel mark = new Panel(); mark.Location = new Point(12, 12); mark.Size = new Size(28, 28); mark.BackColor = ColorTranslator.FromHtml("#0E2F4A");
        mark.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Paint2.Rounded(mark.ClientRectangle, 8)) { using (SolidBrush b = new SolidBrush(mark.BackColor)) g.FillPath(b, p); using (Pen pen = new Pen(Ink.Cyan, 2)) { pen.LineJoin = LineJoin.Round; g.DrawLines(pen, new Point[] { new Point(6, 18), new Point(11, 18), new Point(14, 9), new Point(17, 18), new Point(22, 18) }); } }
        };
        Controls.Add(mark);

        lblName = new Label(); lblName.Text = "Atlan Breaker"; lblName.Font = Paint2.F(11, FontStyle.Bold); lblName.ForeColor = Ink.Tx;
        lblName.Location = new Point(46, 14); lblName.AutoSize = true; Controls.Add(lblName);

        dot = new PulseDot(); dot.Location = new Point(150, 19); dot.Size = new Size(12, 12); Controls.Add(dot);

        btnPower = new Button(); btnPower.Text = "I"; btnPower.Font = Paint2.F(14, FontStyle.Bold);
        btnPower.Location = new Point(204, 10); btnPower.Size = new Size(38, 38); btnPower.FlatStyle = FlatStyle.Flat;
        btnPower.FlatAppearance.BorderSize = 0; btnPower.Cursor = Cursors.Hand;
        btnPower.Click += delegate(object s, EventArgs e) { host.TogglePower(); };
        btnPower.Paint += delegate(object s, PaintEventArgs e) { PaintMiniPower(e.Graphics, btnPower); };
        Controls.Add(btnPower);

        btnExpand = MiniGlyph(this, 250, "Expand", delegate { host.FocusCompact(); });
        btnClose = MiniGlyph(this, 274, "X", delegate { host.SaveWindowPos(); Hide(); if (!host.Visible) host.SaveWindowPos(); });

        lblDown = MiniStat(this, 14, "Download", Ink.Cyan);
        lblUp = MiniStat(this, 118, "Upload", Ink.Violet);

        lblServer = new Label(); lblServer.Text = AtlanCore.DnsHost; lblServer.Font = Paint2.F(8.5f, FontStyle.Bold); lblServer.ForeColor = Ink.Tx;
        lblServer.Location = new Point(204, 68); lblServer.Size = new Size(92, 18); Controls.Add(lblServer);
        Label capS = new Label(); capS.Text = "Server"; capS.Font = Paint2.F(8.5f, FontStyle.Regular); capS.ForeColor = Ink.Tx2;
        capS.Location = new Point(204, 52); capS.AutoSize = true; Controls.Add(capS);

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

class Program2
{
    [STAThread]
    static void Main(string[] args)
    {
        bool elevated = false, mini = false;
        foreach (string a in args)
        {
            if (a == "--elevated") elevated = true;
            if (a == "--mini") mini = true;
        }
        // honour last mode only on a plain start
        if (!elevated && !mini)
        {
            Dictionary<string, object> s = AtlanCore.LoadSettings();
            if (AtlanCore.GetStr(s, "last_mode", "compact") == "mini") mini = true;
        }

        ServicePointManager.Expect100Continue = false;
        ServicePointManager.DefaultConnectionLimit = 20;
        try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new CompactForm(elevated, mini));
    }
}
