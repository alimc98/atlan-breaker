using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

// Atlan DNS helper for Windows — graphical version.
// Brand palette mirrors the panel (web/css/base.css): blue accent #2563eb,
// light slate background. Persian UI, right-to-left.
// Holds no DNS client of its own: registers the line's public IP with the
// panel and sets the preferred DNS address on the active adapters. Setting
// DNS needs administrator rights, so the app asks Windows (UAC) to restart
// itself elevated, like the console version.

static class Brand
{
    public static readonly Color Bg = ColorTranslator.FromHtml("#f4f6f8");
    public static readonly Color Surface = Color.White;
    public static readonly Color Surface2 = ColorTranslator.FromHtml("#eef2f4");
    public static readonly Color Border = ColorTranslator.FromHtml("#e4e9ee");
    public static readonly Color Text = ColorTranslator.FromHtml("#1b2430");
    public static readonly Color Text2 = ColorTranslator.FromHtml("#5a6675");
    public static readonly Color Text3 = ColorTranslator.FromHtml("#6b7787");
    public static readonly Color Accent = ColorTranslator.FromHtml("#2563eb");
    public static readonly Color AccentWeak = ColorTranslator.FromHtml("#e8effd");
    public static readonly Color Ok = ColorTranslator.FromHtml("#1c7a45");
    public static readonly Color OkWeak = ColorTranslator.FromHtml("#e6f4ec");
    public static readonly Color Warn = ColorTranslator.FromHtml("#8a6008");
    public static readonly Color WarnWeak = ColorTranslator.FromHtml("#fdf3e0");
    public static readonly Color Error = ColorTranslator.FromHtml("#b3261e");
    public static readonly Color ErrorWeak = ColorTranslator.FromHtml("#fdecea");
    public static readonly Color Off = ColorTranslator.FromHtml("#6b7787");
    public static readonly Color OffWeak = ColorTranslator.FromHtml("#eef2f4");
    public static readonly Color OnAccent = Color.White;
}

static class Fonts
{
    public static FontFamily Family;
    public static void Load(string ttfPath)
    {
        // Embedded font first (single-file exe), then the file next to the exe.
        try
        {
            System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream("AtlanFont.ttf"))
            {
                if (s != null)
                {
                    MemoryStream ms = new MemoryStream();
                    s.CopyTo(ms);
                    byte[] bytes = ms.ToArray();
                    IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
                    Marshal.Copy(bytes, 0, ptr, bytes.Length);
                    PrivateFontCollection pfc = new PrivateFontCollection();
                    pfc.AddMemoryFont(ptr, bytes.Length);
                    Marshal.FreeHGlobal(ptr);
                    if (pfc.Families.Length > 0) { Family = pfc.Families[0]; return; }
                }
            }
        }
        catch { }
        if (File.Exists(ttfPath))
        {
            PrivateFontCollection pfc = new PrivateFontCollection();
            pfc.AddFontFile(ttfPath);
            if (pfc.Families.Length > 0) { Family = pfc.Families[0]; return; }
        }
        Family = new FontFamily("Tahoma");
    }
    public static Font Of(float size, FontStyle style) { return new Font(Family, size, style, GraphicsUnit.Point); }
}

class AdapterInfo
{
    public string Name;
    public int Index;
    public List<string> Servers = new List<string>();
    public bool HasAtlan { get { return Servers.Contains(AtlanDns.ServerIP); } }
    public string ServersText { get { return Servers.Count == 0 ? "—" : string.Join("، ", Servers.ToArray()); } }
}

static class AtlanDns
{
    public const string PanelHost = "my.atlanbr.ir";
    public const string ServerIP = "94.184.37.126";
    public const string DnsHost = "plus.atlanbr.ir";
    public const string DohUrl = "https://plus.atlanbr.ir/dns-query";
    public const string CredsFile = "atlan-dns.txt";
    public const string BackupFile = "atlan-dns-backup.json";

    public static string ExeDir
    {
        get
        {
            string p = AppDomain.CurrentDomain.BaseDirectory;
            return string.IsNullOrEmpty(p) ? "." : p;
        }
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
            if (t.Length > 0 && !t.Contains(" ") && !t.Contains("	")) return t;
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

    // --- network: probe public IP (several sources, first success) ---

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
            "https://checkip.amazonaws.com",
            "https://api64.ipify.org",
            "https://api.ipify.org",
            "https://one.one.one.one/cdn-cgi/trace",
            "https://ident.me",
            "https://icanhazip.com",
            "https://ifconfig.me/ip",
            "http://checkip.amazonaws.com",
            "http://api64.ipify.org"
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
                    req.Timeout = 6000;
                    req.ReadWriteTimeout = 6000;
                    req.UserAgent = "AtlanDNS/1.0";
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                        {
                            string body = sr.ReadToEnd();
                            string ip = ParseIP(body);
                            lock (gate)
                            {
                                if (found == null && ip != null) found = ip;
                                if (ip == null) fails.Add(u + ": no IP");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (gate) { fails.Add(u + ": " + ex.Message); }
                }
                finally
                {
                    if (Interlocked.Decrement(ref remaining) == 0) done.Set();
                }
            });
        }
        done.Wait(TimeSpan.FromSeconds(9));
        if (found != null) return found;
        errText = "IP عمومی پیدا نشد (" + string.Join("؛ ", fails.ToArray()) + ")";
        return null;
    }

    public static bool Announce(string token, string shownIP, out string errText)
    {
        errText = null;
        try
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://" + PanelHost + "/ddns/" + token);
            req.Timeout = 15000;
            req.UserAgent = "AtlanDNS/1.0";
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
            {
                string body = sr.ReadToEnd();
                int code = (int)resp.StatusCode;
                if (code >= 200 && code < 300)
                {
                    if (!string.IsNullOrEmpty(shownIP) && !body.Contains(shownIP))
                    {
                        errText = "پنل پاسخ داد ولی آدرس دیده نشد";
                        return false;
                    }
                    return true;
                }
                errText = "پنل پاسخ کافی نداد (" + code + ")";
                return false;
            }
        }
        catch (Exception ex)
        {
            errText = ex.Message;
            return false;
        }
    }

    // --- adapters via PowerShell (same commands as the console version) ---

    static string RunPS(string script)
    {
        ProcessStartInfo psi = new ProcessStartInfo();
        psi.FileName = "powershell.exe";
        psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"";
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        using (Process p = Process.Start(psi))
        {
            string outText = p.StandardOutput.ReadToEnd();
            string errText = p.StandardError.ReadToEnd();
            p.WaitForExit();
            return outText + errText;
        }
    }

    public static List<AdapterInfo> ListAdapters()
    {
        string script = "Get-NetIPInterface -AddressFamily IPv4 | Where-Object {$_.ConnectionState -eq 'Connected'} | ForEach-Object { $c = $null; try { $c = Get-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue } catch {}; [pscustomobject]@{ Name=$_.InterfaceAlias; Idx=$_.InterfaceIndex; Servers=@($c.ServerAddresses) } } | ConvertTo-Json -Compress";
        string text = (RunPS(script) ?? "").Trim();
        List<AdapterInfo> list = new List<AdapterInfo>();
        if (text.Length == 0) return list;
        try
        {
            string json = text.StartsWith("{") ? "[" + text + "]" : text;
            List<Dictionary<string, object>> rows = null;
            if (json.StartsWith("["))
                rows = new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(json);
            else
                rows = new List<Dictionary<string, object>> { new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json) };
            foreach (Dictionary<string, object> r in rows)
            {
                AdapterInfo a = new AdapterInfo();
                object v;
                if (r.TryGetValue("Name", out v) && v != null) a.Name = v.ToString();
                if (r.TryGetValue("Idx", out v) && v != null) a.Index = Convert.ToInt32(v);
                if (r.TryGetValue("Servers", out v) && v != null)
                {
                    if (v is System.Collections.ICollection && !(v is string))
                    {
                        foreach (object x in (System.Collections.ICollection)v) a.Servers.Add(x.ToString());
                    }
                    else a.Servers.Add(v.ToString());
                }
                if (a.Index == 0 || string.IsNullOrEmpty(a.Name) || a.Name.StartsWith("Loopback")) continue;
                list.Add(a);
            }
        }
        catch { }
        return list;
    }

    public static string SetDns(List<AdapterInfo> adapters)
    {
        if (adapters.Count == 0) return "کارت شبکه فعال پیدا نشد.";
        List<string> parts = new List<string>();
        foreach (AdapterInfo a in adapters)
            parts.Add("Set-DnsClientServerAddress -InterfaceIndex " + a.Index + " -ServerAddresses " + AtlanDns.ServerIP + " -ErrorAction Stop");
        parts.Add("Get-DnsClientServerAddress -AddressFamily IPv4 | Select-Object InterfaceAlias, ServerAddresses | ConvertTo-Json -Compress");
        return RunPS(string.Join("; ", parts.ToArray()));
    }

    public static string RestoreOne(AdapterInfo a, List<string> ips)
    {
        if (ips != null && ips.Count > 0)
            return RunPS("Set-DnsClientServerAddress -InterfaceIndex " + a.Index + " -ServerAddresses " + string.Join(",", ips.ToArray()) + " -ErrorAction Stop");
        return RunPS("Set-DnsClientServerAddress -InterfaceIndex " + a.Index + " -ResetServerAddresses -ErrorAction Stop");
    }

    public static void SaveBackup(List<AdapterInfo> adapters)
    {
        try
        {
            Dictionary<string, object> before = new Dictionary<string, object>();
            Dictionary<string, object> index = new Dictionary<string, object>();
            foreach (AdapterInfo a in adapters)
            {
                before[a.Name] = a.Servers.ToArray();
                index[a.Name] = a.Index;
            }
            Dictionary<string, object> doc = new Dictionary<string, object>();
            doc["when"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            doc["before"] = before;
            doc["index"] = index;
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
            before = new Dictionary<string, List<string>>();
            index = new Dictionary<string, int>();
            object v;
            if (doc.TryGetValue("before", out v) && v is Dictionary<string, object>)
            {
                foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)v)
                {
                    List<string> ips = new List<string>();
                    if (kv.Value is System.Collections.ICollection && !(kv.Value is string))
                        foreach (object x in (System.Collections.ICollection)kv.Value) ips.Add(x.ToString());
                    else if (kv.Value != null) ips.Add(kv.Value.ToString());
                    before[kv.Key] = ips;
                }
            }
            if (doc.TryGetValue("index", out v) && v is Dictionary<string, object>)
            {
                foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)v)
                    index[kv.Key] = Convert.ToInt32(kv.Value);
            }
            return true;
        }
        catch { return false; }
    }
}

// --- custom-painted controls (brand look, no default grey chrome) ---

class CardPanel : Panel
{
    public CardPanel() { BackColor = Brand.Surface; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = Rounded(Rectangle.Inflate(ClientRectangle, -1, -1), 16))
        using (Pen pen = new Pen(Brand.Border))
            g.DrawPath(pen, p);
    }
    public static GraphicsPath Rounded(Rectangle r, int rad)
    {
        GraphicsPath p = new GraphicsPath();
        int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

class PrimaryButton : Button
{
    public bool ActiveState = false;
    public PrimaryButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Brand.Accent;
        ForeColor = Brand.OnAccent;
        Font = Fonts.Of(13, FontStyle.Bold);
        Cursor = Cursors.Hand;
        Height = 52;
        TextAlign = ContentAlignment.MiddleCenter;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = CardPanel.Rounded(ClientRectangle, 14))
        using (SolidBrush b = new SolidBrush(ActiveState ? Brand.Ok : (Enabled ? BackColor : Brand.Off)))
            g.FillPath(b, p);
        StringFormat sf = new StringFormat(StringFormatFlags.DirectionRightToLeft);
        sf.LineAlignment = StringAlignment.Center;
        sf.Alignment = StringAlignment.Center;
        g.DrawString(Text, Font, new SolidBrush(ForeColor), ClientRectangle, sf);
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (Enabled) BackColor = ColorTranslator.FromHtml("#1d4ed8"); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); BackColor = Brand.Accent; Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

class GhostButton : Button
{
    public GhostButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderColor = Brand.Border;
        FlatAppearance.BorderSize = 1;
        BackColor = Brand.Surface;
        ForeColor = Brand.Text2;
        Font = Fonts.Of(11, FontStyle.Regular);
        Cursor = Cursors.Hand;
        Height = 40;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = CardPanel.Rounded(ClientRectangle, 12))
        using (SolidBrush b = new SolidBrush(BackColor))
        using (Pen pen = new Pen(Brand.Border))
        { g.FillPath(b, p); g.DrawPath(pen, p); }
        StringFormat sf = new StringFormat(StringFormatFlags.DirectionRightToLeft);
        sf.LineAlignment = StringAlignment.Center;
        sf.Alignment = StringAlignment.Center;
        g.DrawString(Text, Font, new SolidBrush(ForeColor), ClientRectangle, sf);
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); BackColor = Brand.Surface2; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); BackColor = Brand.Surface; Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
}

// Pulsing status dot + label, brand colors.
class StatusChip : Control
{
    public string Caption = "";
    public Color DotColor = Brand.Off;
    public Color ChipBg = Brand.OffWeak;
    public Color ChipFg = Brand.Text2;
    int phase = 0;
    System.Windows.Forms.Timer timer;
    public StatusChip()
    {
        Height = 30;
        Width = 150;
        timer = new System.Windows.Forms.Timer();
        timer.Interval = 60;
        timer.Tick += delegate { phase = (phase + 1) % 20; Invalidate(); };
    }
    public void StartPulse() { timer.Start(); }
    public void StopPulse() { timer.Stop(); phase = 0; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle r = ClientRectangle;
        using (GraphicsPath p = CardPanel.Rounded(r, r.Height / 2))
        using (SolidBrush b = new SolidBrush(ChipBg))
            g.FillPath(b, p);
        // dot at right (RTL: label reads from the right)
        int cx = r.Right - 22, cy = r.Height / 2;
        float t = phase / 20f;
        int ringR = 6 + (int)(4 * t);
        using (SolidBrush rb = new SolidBrush(Color.FromArgb((int)(90 * (1 - t)), DotColor)))
            g.FillEllipse(rb, cx - ringR, cy - ringR, ringR * 2, ringR * 2);
        using (SolidBrush db = new SolidBrush(DotColor))
            g.FillEllipse(db, cx - 5, cy - 5, 10, 10);
        using (Font f = Fonts.Of(10.5f, FontStyle.Bold))
        using (SolidBrush tb = new SolidBrush(ChipFg))
        {
            StringFormat sf = new StringFormat(StringFormatFlags.DirectionRightToLeft);
            sf.LineAlignment = StringAlignment.Center;
            sf.Alignment = StringAlignment.Near;
            RectangleF tr = new RectangleF(16, 0, r.Width - 44, r.Height);
            g.DrawString(Caption, f, tb, tr, sf);
        }
    }
}

// Big circular power button painted in brand blue.
class PowerButton : Button
{
    public bool IsOn = false;
    public bool Hover = false;
    public PowerButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Brand.Surface;
        Cursor = Cursors.Hand;
        Size = new Size(150, 150);
        TabStop = false;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (SolidBrush bg = new SolidBrush(Brand.Surface)) g.FillRectangle(bg, ClientRectangle);
        Rectangle r = new Rectangle(4, 4, Width - 8, Height - 8);
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddEllipse(r);
            using (SolidBrush b = new SolidBrush(IsOn ? Brand.Ok : (Hover ? ColorTranslator.FromHtml("#1d4ed8") : Brand.Accent)))
            {
                g.FillPath(b, p);
            }
        }
        // pulse line (icon) in white
        int cx = Width / 2, cy = Height / 2;
        Point[] pts = new Point[] {
            new Point(cx - 38, cy), new Point(cx - 16, cy), new Point(cx - 6, cy - 22),
            new Point(cx + 12, cy + 26), new Point(cx + 20, cy), new Point(cx + 38, cy)
        };
        using (Pen pen = new Pen(Color.White, 5))
        {
            pen.LineJoin = LineJoin.Round;
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            g.DrawLines(pen, pts);
        }
        // state text under the line
        string t = IsOn ? "فعال است" : "غیرفعال";
        using (Font f = Fonts.Of(11, FontStyle.Bold))
        using (SolidBrush tb = new SolidBrush(Color.White))
        {
            StringFormat sf = new StringFormat(StringFormatFlags.DirectionRightToLeft);
            sf.LineAlignment = StringAlignment.Center;
            sf.Alignment = StringAlignment.Center;
            g.DrawString(t, f, tb, new RectangleF(20, cy + 34, Width - 40, 26), sf);
        }
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover = false; Invalidate(); }
}

class MainForm : Form
{
    Label lblTitle, lblSub, lblNote, lblStatus, lblIP, lblReg, lblAdapters, lblErr;
    StatusChip chip;
    PowerButton power;
    PrimaryButton btnPower;
    GhostButton btnRestore, btnRecheck;
    Panel cardStatus, cardIP;
    string token;
    string publicIP;
    bool busy;
    bool elevated;

    public MainForm(bool elevated)
    {
        this.elevated = elevated;
        Text = "DNS اطلس";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(460, 672);
        MinimumSize = new Size(440, 624);
        MaximumSize = new Size(560, 790);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Brand.Bg;
        RightToLeft = RightToLeft.Yes;
        Font = Fonts.Of(11, FontStyle.Regular);

        token = AtlanDns.ReadToken();

        // Header: brand mark + name
        Panel header = new Panel();
        header.Dock = DockStyle.Top;
        header.Height = 72;
        header.BackColor = Brand.Surface;
        Panel brandBox = new Panel();
        brandBox.Location = new Point(Width - 76, 14);
        brandBox.Size = new Size(44, 44);
        brandBox.BackColor = Brand.AccentWeak;
        brandBox.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = brandBox.Width, h = brandBox.Height;
            Point[] pts = new Point[] {
                new Point(10, h / 2), new Point(w / 2 - 8, h / 2),
                new Point(w / 2 - 2, h / 2 - 11), new Point(w / 2 + 7, h / 2 + 12),
                new Point(w / 2 + 11, h / 2), new Point(w - 10, h / 2)
            };
            using (Pen pen = new Pen(Brand.Accent, 3)) { pen.LineJoin = LineJoin.Round; pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; g.DrawLines(pen, pts); }
        };
        header.Controls.Add(brandBox);
        lblTitle = MakeLabel("DNS اطلس", 17, true, Brand.Text);
        lblTitle.AutoSize = false;
        lblTitle.Location = new Point(Width - 76 - 150, 14);
        lblTitle.Size = new Size(140, 28);
        lblTitle.TextAlign = ContentAlignment.MiddleRight;
        header.Controls.Add(lblTitle);
        lblSub = MakeLabel("plus.atlanbr.ir", 9.5f, false, Brand.Text3);
        lblSub.AutoSize = false;
        lblSub.Location = new Point(Width - 76 - 150, 42);
        lblSub.Size = new Size(140, 20);
        lblSub.TextAlign = ContentAlignment.MiddleRight;
        header.Controls.Add(lblSub);
        Panel bottomLine = new Panel();
        bottomLine.Dock = DockStyle.Bottom;
        bottomLine.Height = 1;
        bottomLine.BackColor = Brand.Border;
        header.Controls.Add(bottomLine);
        Controls.Add(header);

        // Status card
        cardStatus = new CardPanel();
        cardStatus.Location = new Point(24, 96);
        cardStatus.Size = new Size(Width - 48, 240);
        Controls.Add(cardStatus);

        chip = new StatusChip();
        chip.Location = new Point(cardStatus.Width - 170, 16);
        chip.Size = new Size(154, 30);
        cardStatus.Controls.Add(chip);

        power = new PowerButton();
        power.Location = new Point(cardStatus.Width / 2 - 75, 58);
        power.Click += Power_Click;
        cardStatus.Controls.Add(power);

        lblStatus = MakeLabel("", 11, false, Brand.Text2);
        lblStatus.AutoSize = false;
        lblStatus.Location = new Point(16, 216);
        lblStatus.Size = new Size(cardStatus.Width - 32, 22);
        lblStatus.TextAlign = ContentAlignment.MiddleCenter;
        cardStatus.Controls.Add(lblStatus);

        // Big primary action
        btnPower = new PrimaryButton();
        btnPower.Text = "فعال‌کردن DNS اطلس";
        btnPower.Location = new Point(24, 352);
        btnPower.Size = new Size(Width - 48, 52);
        btnPower.Click += Power_Click;
        Controls.Add(btnPower);

        // IP card
        cardIP = new CardPanel();
        cardIP.Location = new Point(24, 420);
        cardIP.Size = new Size(Width - 48, 108);
        Controls.Add(cardIP);

        Label capIP = MakeLabel("آدرس عمومی این خط", 11, true, Brand.Text2);
        capIP.Location = new Point(16, 12);
        cardIP.Controls.Add(capIP);

        lblIP = MakeLabel("…در حال بررسی", 16, true, Brand.Text);
        lblIP.AutoSize = false;
        lblIP.Location = new Point(16, 34);
        lblIP.Size = new Size(200, 28);
        cardIP.Controls.Add(lblIP);

        lblReg = MakeLabel("", 10, false, Brand.Text3);
        lblReg.AutoSize = false;
        lblReg.Location = new Point(16, 64);
        lblReg.Size = new Size(240, 20);
        cardIP.Controls.Add(lblReg);

        btnRecheck = new GhostButton();
        btnRecheck.Text = "ثبت دوباره IP";
        btnRecheck.Location = new Point(cardIP.Width - 150, 62);
        btnRecheck.Size = new Size(134, 36);
        btnRecheck.Click += Recheck_Click;
        cardIP.Controls.Add(btnRecheck);

        // Secondary actions
        btnRestore = new GhostButton();
        btnRestore.Text = "برگرداندن DNS قبلی";
        btnRestore.Location = new Point(24, 544);
        btnRestore.Size = new Size(Width - 48, 42);
        btnRestore.Click += Restore_Click;
        Controls.Add(btnRestore);

        // Details / error line
        lblAdapters = MakeLabel("", 9.5f, false, Brand.Text3);
        lblAdapters.AutoSize = false;
        lblAdapters.Location = new Point(24, 594);
        lblAdapters.Size = new Size(Width - 48, 20);
        lblAdapters.TextAlign = ContentAlignment.MiddleCenter;
        Controls.Add(lblAdapters);

        lblErr = MakeLabel("", 9.5f, false, Brand.Error);
        lblErr.AutoSize = false;
        lblErr.Location = new Point(24, 614);
        lblErr.Size = new Size(Width - 48, 20);
        lblErr.TextAlign = ContentAlignment.MiddleCenter;
        Controls.Add(lblErr);

        lblNote = MakeLabel("", 9, false, Brand.Text3);
        lblNote.AutoSize = false;
        lblNote.Location = new Point(24, 636);
        lblNote.Size = new Size(Width - 48, 18);
        lblNote.TextAlign = ContentAlignment.MiddleCenter;
        Controls.Add(lblNote);

        Load += delegate { BeginRefresh(); };
    }

    Label MakeLabel(string text, float size, bool bold, Color color)
    {
        Label l = new Label();
        l.Text = text;
        l.Font = Fonts.Of(size, bold ? FontStyle.Bold : FontStyle.Regular);
        l.ForeColor = color;
        l.AutoSize = true;
        l.BackColor = Brand.Surface;
        return l;
    }

    void SetBusy(bool b)
    {
        busy = b;
        btnPower.Enabled = !b;
        btnRestore.Enabled = !b;
        btnRecheck.Enabled = !b;
        power.Enabled = !b;
        if (b) btnPower.Text = "در حال انجام…";
    }

    void ShowError(string msg)
    {
        lblErr.Text = msg ?? "";
    }

    void RefreshState()
    {
        List<AdapterInfo> adapters = AtlanDns.ListAdapters();
        bool any = false, all = adapters.Count > 0;
        foreach (AdapterInfo a in adapters)
        {
            any = any || a.HasAtlan;
            all = all && a.HasAtlan;
        }
        Dictionary<string, List<string>> before;
        Dictionary<string, int> idx;
        bool hasBackup = AtlanDns.LoadBackup(out before, out idx);

        chip.StopPulse();
        if (adapters.Count == 0)
        {
            chip.Caption = "کارت شبکه نیست";
            chip.DotColor = Brand.Error;
            chip.ChipBg = Brand.ErrorWeak;
            chip.ChipFg = Brand.Error;
            power.IsOn = false;
            btnPower.Text = "فعال‌کردن DNS اطلس";
            lblStatus.Text = "کارت شبکه فعالی پیدا نشد.";
        }
        else if (all)
        {
            chip.Caption = "DNS اطلس فعال است";
            chip.DotColor = Brand.Ok;
            chip.ChipBg = Brand.OkWeak;
            chip.ChipFg = Brand.Ok;
            chip.StartPulse();
            power.IsOn = true;
            btnPower.ActiveState = true;
            btnPower.Text = "DNS اطلس فعال است";
            btnPower.Enabled = false;
            lblStatus.Text = "DNS این کامپیوتر روی اطلس تنظیم شده است.";
        }
        else if (any)
        {
            chip.Caption = "بعضی کارت‌ها اطلس‌اند";
            chip.DotColor = Brand.Warn;
            chip.ChipBg = Brand.WarnWeak;
            chip.ChipFg = Brand.Warn;
            power.IsOn = false;
            btnPower.Text = "فعال‌کردن روی همه کارت‌ها";
            lblStatus.Text = "بعضی کارت‌های شبکه هنوز DNS اطلس ندارند.";
        }
        else
        {
            chip.Caption = "DNS اطلس غیرفعال است";
            chip.DotColor = Brand.Off;
            chip.ChipBg = Brand.OffWeak;
            chip.ChipFg = Brand.Text2;
            power.IsOn = false;
            btnPower.Text = "فعال‌کردن DNS اطلس";
            lblStatus.Text = "DNS این کامپیوتر الان اطلس نیست.";
        }
        power.Invalidate();
        chip.Invalidate();
        btnPower.Invalidate();

        btnRestore.Enabled = hasBackup && !busy;
        string details = "";
        foreach (AdapterInfo a in adapters)
            details += a.Name + ": " + a.ServersText + (a.HasAtlan ? "  ✓" : "") + "   ";
        lblAdapters.Text = details.Trim();

        if (!elevated) lblNote.Text = "برای تغییر DNS، ویندوز اجازه مدیریت می‌خواهد.";
        else lblNote.Text = "با دسترسی مدیریت اجرا شده است.";
        if (!all) btnPower.ActiveState = false;
    }

    void BeginRefresh()
    {
        SetBusy(true);
        ShowError("");
        ThreadPool.QueueUserWorkItem(delegate
        {
            string ipErr;
            string ip = null;
            string regMsg = "";
            if (token == null)
            {
                regMsg = "فایل توکن کنار برنامه نیست.";
            }
            else
            {
                ip = AtlanDns.ProbePublicIP(out ipErr);
                if (ip != null)
                {
                    string aErr;
                    if (AtlanDns.Announce(token, ip, out aErr)) regMsg = "IP در حساب شما ثبت شد.";
                    else regMsg = "ثبت IP نشد. دوباره تلاش کنید.";
                }
                else regMsg = "IP عمومی پیدا نشد. دوباره تلاش کنید.";
            }
            BeginInvoke(new Action(delegate
            {
                publicIP = ip;
                lblIP.Text = ip ?? "پیدا نشد";
                lblReg.Text = regMsg;
                SetBusy(false);
                RefreshState();
            }));
        });
    }

    void Recheck_Click(object sender, EventArgs e)
    {
        if (busy) return;
        if (token == null) { ShowError("فایل atlan-dns.txt کنار برنامه نیست یا توکن ندارد."); return; }
        BeginRefresh();
    }

    void Power_Click(object sender, EventArgs e)
    {
        if (busy) return;
        // Already on?
        List<AdapterInfo> adapters = AtlanDns.ListAdapters();
        bool all = adapters.Count > 0;
        foreach (AdapterInfo a in adapters) all = all && a.HasAtlan;
        if (all)
        {
            MessageBox.Show(this, "DNS اطلس همین حالا روی همه کارت‌های شبکه فعال است.", "DNS اطلس", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!AtlanDns.IsAdmin())
        {
            if (AtlanDns.ElevateMe())
            {
                ShowError("");
                lblStatus.Text = "پنجره تأیید ویندوز را بزنید؛ برنامه با دسترسی مدیریت باز می‌شود.";
            }
            else ShowError("اجازه مدیریت داده نشد. DNS عوض نشد.");
            return;
        }
        SetBusy(true);
        ShowError("");
        ThreadPool.QueueUserWorkItem(delegate
        {
            string errLine = null;
            try
            {
                List<AdapterInfo> cur = AtlanDns.ListAdapters();
                AtlanDns.SaveBackup(cur);
                string outText = AtlanDns.SetDns(cur);
                if (string.IsNullOrEmpty(outText) || outText.Contains("not found") || outText.Contains("ErrorAction") || outText.Contains("Exception"))
                    errLine = (outText ?? "").Trim();
            }
            catch (Exception ex) { errLine = ex.Message; }
            BeginInvoke(new Action(delegate
            {
                SetBusy(false);
                if (errLine != null && errLine.Length > 0 && errLine.Contains("Exception"))
                    ShowError("تنظیم DNS نشد. دوباره امتحان کنید.");
                RefreshState();
            }));
        });
    }

    void Restore_Click(object sender, EventArgs e)
    {
        if (busy) return;
        Dictionary<string, List<string>> before;
        Dictionary<string, int> idx;
        if (!AtlanDns.LoadBackup(out before, out idx))
        {
            MessageBox.Show(this, "تنظیم قبلی برای برگرداندن پیدا نشد.", "DNS اطلس", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!AtlanDns.IsAdmin())
        {
            if (!AtlanDns.ElevateMe()) ShowError("اجازه مدیریت داده نشد. DNS عوض نشد.");
            else lblStatus.Text = "پنجره تأیید ویندوز را بزنید؛ برنامه با دسترسی مدیریت باز می‌شود.";
            return;
        }
        SetBusy(true);
        ShowError("");
        ThreadPool.QueueUserWorkItem(delegate
        {
            List<AdapterInfo> cur = AtlanDns.ListAdapters();
            foreach (AdapterInfo a in cur)
            {
                List<string> ips;
                bool seen = false;
                foreach (KeyValuePair<string, int> kv in idx)
                    if (kv.Value == a.Index) { seen = true; bool okk = before.TryGetValue(kv.Key, out ips); break; }
                if (!seen) continue;
                bool ok2 = before.TryGetValue(a.Name, out ips);
                if (!ok2)
                {
                    foreach (KeyValuePair<string, int> kv in idx)
                        if (kv.Value == a.Index) ok2 = before.TryGetValue(kv.Key, out ips);
                }
                if (ok2) AtlanDns.RestoreOne(a, ips);
            }
            BeginInvoke(new Action(delegate { SetBusy(false); RefreshState(); }));
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        chip.StopPulse();
        base.OnFormClosing(e);
    }
}

class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool elevated = false;
        foreach (string a in args) if (a == "--elevated") elevated = true;

        ServicePointManager.Expect100Continue = false;
        ServicePointManager.DefaultConnectionLimit = 20;
        try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; }
        catch { }
        string fontPath = Path.Combine(AtlanDns.ExeDir, "Vazirmatn.ttf");
        Fonts.Load(fontPath);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm(elevated));
    }
}
