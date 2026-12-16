using System;
using System.Text;

namespace AtlanBreaker.App.Services
{
public static class UiText
{
    public static bool IsFa = true;

    public static string StatusFull(bool on, bool any, bool has)
    {
        if (IsFa)
        {
            if (!has) return "بدون شبکه";
            if (on) return "وصل";
            if (any) return "نیمه‌وصل";
            return "قطع";
        }
        if (!has) return "No network";
        if (on) return "Connected";
        if (any) return "Partial";
        return "Disconnected";
    }

    // Short status: same words as StatusFull (mini widget, tray).
    public static string StatusShort(bool on, bool any, bool has)
    {
        return StatusFull(on, any, has);
    }

    public static string HeroHeadline(bool on, bool any, bool has)
    {
        if (IsFa)
        {
            if (!has) return "آداپتور شبکه پیدا نشد";
            if (on) return "DNS فعال است";
            if (any) return "DNS نیمه‌فعال است";
            return "DNS غیرفعال است";
        }
        if (!has) return "No network adapter found";
        if (on) return "DNS is active";
        if (any) return "DNS is partially active";
        return "DNS is off";
    }

    public static string TurnOn { get { return IsFa ? "فعال کردن" : "Turn on"; } }
    public static string TurnOff { get { return IsFa ? "خاموش کردن" : "Turn off"; } }
    public static string OffHint { get { return IsFa ? "برای فعال شدن، روی «فعال کردن» بزنید" : "Press \"Turn on\" to activate DNS"; } }
    public static string Restore { get { return IsFa ? "بازگردانی DNS قبلی" : "Restore previous DNS"; } }
    public static string ReRegister { get { return IsFa ? "ثبت دوباره IP" : "Register IP again"; } }
    public static string TestConn { get { return IsFa ? "تست اتصال" : "Test connection"; } }
    public static string AddAccount { get { return IsFa ? "افزودن حساب" : "Add account"; } }
    public static string Cancel { get { return IsFa ? "انصراف" : "Cancel"; } }
    public static string Paste { get { return IsFa ? "چسباندن" : "Paste"; } }
    public static string AccountLink { get { return IsFa ? "لینک حساب" : "Account link"; } }
    public static string Accounts { get { return IsFa ? "حساب‌ها" : "Accounts"; } }
    public static string PublicIP { get { return IsFa ? "IP عمومی" : "Public IP"; } }
    public static string Download { get { return IsFa ? "دانلود" : "Download"; } }
    public static string Upload { get { return IsFa ? "آپلود" : "Upload"; } }
    public static string Latency { get { return IsFa ? "تأخیر" : "Latency"; } }
    public static string Server { get { return IsFa ? "سرور" : "Server"; } }
    public static string Traffic { get { return IsFa ? "نمای ترافیک" : "Traffic"; } }
    public static string Dashboard { get { return IsFa ? "داشبورد" : "Dashboard"; } }
    public static string Compact { get { return IsFa ? "فشرده" : "Compact"; } }
    public static string Mini { get { return IsFa ? "مینی" : "Mini"; } }
    public static string NoAccountYet { get { return IsFa ? "حسابی ثبت نشده" : "No account yet"; } }
    public static string ServerReplying { get { return IsFa ? "سرور پاسخ می‌دهد" : "Server is replying"; } }
    public static string ServerNoReply { get { return IsFa ? "سرور پاسخی نداد" : "Server did not reply"; } }
    public static string Tagline { get { return "BREAK THE LIMITS"; } }
    public static string AppTitle { get { return "Atlan Breaker"; } }
    public static string SettingsTitle { get { return IsFa ? "تنظیمات" : "Settings"; } }
    public static string Appearance { get { return IsFa ? "ظاهر" : "Appearance"; } }
    public static string ThemeAuto { get { return IsFa ? "خودکار" : "Auto"; } }
    public static string ThemeLight { get { return IsFa ? "روشن" : "Light"; } }
    public static string ThemeDark { get { return IsFa ? "تیره" : "Dark"; } }
        public static string ThemeOled { get { return "OLED"; } }
    public static string Startup { get { return IsFa ? "شروع برنامه" : "Startup"; } }
    public static string RememberWindow { get { return IsFa ? "حفظ مد پنجره" : "Remember window"; } }
    public static string AutoConnect { get { return IsFa ? "اتصال خودکار هنگام اجرا" : "Auto-connect on startup"; } }
    public static string AlreadyRunning { get { return IsFa ? "برنامه در حال اجرا است." : "Atlan Breaker is already running."; } }
    public static string Connection { get { return IsFa ? "اتصال" : "Connection"; } }
    public static string Log { get { return IsFa ? "لاگ" : "Log"; } }
    public static string WindowMode { get { return IsFa ? "حالت پنجره" : "Window mode"; } }
    public static string PanelDns { get { return IsFa ? "DNS Atlan Breaker" : "Atlan Breaker DNS"; } }
    public static string DirectDns { get { return IsFa ? "DNS مستقیم" : "Direct DNS"; } }
    public static string NoDns { get { return IsFa ? "بدون DNS (پیش‌فرض سیستم)" : "No DNS (system default)"; } }
    public static string ConnViaPanel { get { return IsFa ? "حل نام‌ها از طریق DNS Atlan Breaker انجام می‌شود" : "Name resolution goes through Atlan Breaker DNS"; } }
    public static string ConnDirectOnly { get { return IsFa ? "DNS Atlan Breaker روی هیچ آداپتوری فعال نیست" : "Atlan Breaker DNS is not active on any adapter"; } }
    public static string NoAdaptersText { get { return IsFa ? "آداپتور شبکه‌ای پیدا نشد" : "No network adapter found"; } }
    public static string LogRefresh { get { return IsFa ? "بازخوانی" : "Refresh"; } }
    public static string LogCopy { get { return IsFa ? "کپی" : "Copy"; } }
    public static string LogOpenFolder { get { return IsFa ? "باز کردن پوشه" : "Open folder"; } }
    public static string LogEmpty { get { return IsFa ? "لاگی ثبت نشده است" : "No log entries yet"; } }
    public static string Updates { get { return IsFa ? "به‌روزرسانی" : "Updates"; } }
    public static string CheckUpdate { get { return IsFa ? "بررسی به‌روزرسانی" : "Check for updates"; } }
    public static string UpdateChecking { get { return IsFa ? "در حال بررسی…" : "Checking…"; } }
    public static string UpdateUpToDate { get { return IsFa ? "نسخه شما به‌روز است" : "You are up to date"; } }
    public static string UpdateAvailable(string version) { return IsFa ? "نسخه " + version + " منتشر شده است" : "Version " + version + " is available"; }
    public static string DownloadInstall { get { return IsFa ? "دانلود و نصب" : "Download & install"; } }
    public static string UpdateDownloading { get { return IsFa ? "در حال دانلود…" : "Downloading…"; } }
    public static string UpdateInstalling { get { return IsFa ? "در حال نصب و راه‌اندازی مجدد…" : "Installing and restarting…"; } }
    public static string UpdateFailed { get { return IsFa ? "به‌روزرسانی ناموفق بود" : "Update failed"; } }

    // Converts ASCII digits to Persian digits in FA mode (keeps numbers in a
    // line consistent: volume/bytes use Latin digits, counts already Persian).
    public static string FaDigits(string s)
    {
        if (s == null || !IsFa) return s;
        StringBuilder sb = new StringBuilder(s.Length);
        foreach (char c in s)
            sb.Append(c >= '0' && c <= '9' ? "۰۱۲۳۴۵۶۷۸۹"[c - '0'] : c);
        return sb.ToString();
    }
    public static string VersionText { get { return "v2.3"; } }
    public static string Exit { get { return IsFa ? "خروج" : "Exit"; } }
    public static string ChartMax { get { return IsFa ? "بیشترین" : "max"; } }
    public static string ServiceTitle { get { return IsFa ? "سرویس من" : "My service"; } }
    public static string ServiceVolumeLeft { get { return IsFa ? "حجم باقی‌مانده" : "Remaining traffic"; } }
    public static string ServiceRequestsLeft { get { return IsFa ? "درخواست DNS امروز" : "DNS requests today"; } }
    public static string ServiceExpiry { get { return IsFa ? "تاریخ انقضا" : "Expiry"; } }
    public static string ServiceUnlimited { get { return IsFa ? "بدون محدودیت" : "Unlimited"; } }
    public static string ServiceNoExpiry { get { return IsFa ? "بدون پایان" : "No expiry"; } }
    public static string ServiceUnknown { get { return IsFa ? "اطلاعات سرویس دریافت نشد؛ اتصال اینترنت را بررسی کنید" : "Service info unavailable; check your connection"; } }
    public static string ServiceBlocked { get { return IsFa ? "غیرفعال یا تمام‌شده" : "Inactive or finished"; } }
    public static string ServiceActive { get { return IsFa ? "اشتراک فعال" : "Active subscription"; } }
    public static string ServiceExpired { get { return IsFa ? "تمام شده" : "Expired"; } }
    public static string ServiceDaysLeft(int days)
    {
        if (IsFa) return days == 1 ? "۱ روز مانده" : days + " روز مانده";
        return days == 1 ? "1 day left" : days + " days left";
    }
    public static string ServiceTodayLeft(long left) { return IsFa ? Num(left) + " درخواست مانده" : Num(left) + " requests left"; }
    public static string ServiceReqToday(long used) { return IsFa ? Num(used) + " درخواست امروز" : Num(used) + " requests today"; }
    public static string ServiceOfLimit(string usedPctText, string limitText) { return IsFa ? "از " + limitText : "of " + limitText; }
    public static string ServiceUsedPct(int pct) { return IsFa ? Num(pct) + "٪ مصرف شده" : Num(pct) + "% used"; }
    public static string ServiceReqSub(long used, long limit) { return IsFa ? Num(limit) + " درخواست در روز · امروز " + Num(used) : Num(limit) + " requests/day · " + Num(used) + " today"; }
    public static string ServiceDownUp(string down, string up) { return IsFa ? "دانلود " + down + " · آپلود " + up : "Down " + down + " · Up " + up; }
    static string Num(long v)
    {
        if (!IsFa) return v.ToString();
        const string fa = "۰۱۲۳۴۵۶۷۸۹";
        string en = v.ToString();
        StringBuilder sb = new StringBuilder(en.Length);
        foreach (char c in en) sb.Append(c >= '0' && c <= '9' ? fa[c - '0'] : c);
        return sb.ToString();
    }
    public static string NotFound { get { return IsFa ? "یافت نشد" : "not found"; } }
    public static string AccountRowLabel(int n) { return IsFa ? "حساب " + n : "Account " + n; }

    // --- administrator hint / gate ---
    public static string AdminHint { get { return IsFa ? "برای تغییر DNS دسترسی مدیر لازم است" : "Changing DNS requires administrator access"; } }
    public static string AdminAction { get { return IsFa ? "اجرای مجدد با دسترسی مدیر" : "Restart as administrator"; } }
    public static string AdminDialogTitle { get { return IsFa ? "دسترسی مدیر لازم است" : "Administrator access needed"; } }
    public static string AdminDialogBody { get { return IsFa ? "برای تغییر DNS ویندوز، برنامه باید با دسترسی مدیر اجرا شود." : "Changing Windows DNS requires administrator access."; } }
    public static string AdminDialogContinue { get { return IsFa ? "ادامه" : "Continue"; } }
    public static string AdminStatusOn { get { return IsFa ? "فعال" : "Enabled"; } }
    public static string AdminStatusOff { get { return IsFa ? "غیرفعال" : "Disabled"; } }
    public static string AdminRow { get { return IsFa ? "دسترسی مدیر" : "Administrator access"; } }
    public static string About { get { return IsFa ? "درباره" : "About"; } }

    // --- onboarding (first run) ---
    public static string WelcomeTitle { get { return IsFa ? "به Atlan Breaker خوش آمدید" : "Welcome to Atlan Breaker"; } }
    public static string WelcomeBody { get { return IsFa ? "برای شروع، حساب کاربری خود را اضافه کنید." : "Add your account to get started."; } }
    public static string AddAccountCta { get { return IsFa ? "افزودن حساب کاربری" : "Add account"; } }
    public static string Quit { get { return IsFa ? "خروج" : "Quit"; } }
    public static string ConnectTitle { get { return IsFa ? "حساب خود را وصل کنید" : "Connect your account"; } }
    public static string ConnectCaption { get { return IsFa ? "لینک حساب را از پنل بگیرید و اینجا بچسبانید." : "Copy your account link from the panel and paste it here."; } }
    public static string LinkPlaceholder { get { return IsFa ? "لینک پنل یا توکن" : "Panel link or token"; } }
    public static string VerifyContinue { get { return IsFa ? "بررسی و ورود" : "Verify and continue"; } }
    public static string Back { get { return IsFa ? "بازگشت" : "Back"; } }
    public static string Checking { get { return IsFa ? "در حال بررسی لینک…" : "Checking your link…"; } }
    public static string VerifiedOpening { get { return IsFa ? "حساب تأیید شد؛ در حال ورود…" : "Account verified. Opening…"; } }
    public static string ErrLinkInvalid { get { return IsFa ? "این لینک معتبر نیست. لینک پنل یا توکن را وارد کنید." : "This link isn't valid. Paste your panel link or token."; } }
    public static string ErrNoPublicIp { get { return IsFa ? "آدرس عمومی اینترنت پیدا نشد. اتصال را بررسی و دوباره تلاش کنید." : "Couldn't find your public IP. Check your connection and try again."; } }
    public static string ErrPanelRejected { get { return IsFa ? "پنل این لینک را نپذیرفت. درست بودن لینک را بررسی کنید." : "The panel didn't accept this link. Check that it's correct."; } }
    public static string Bullet1 { get { return IsFa ? "اتصال امن DNS" : "Secure DNS access"; } }
    public static string Bullet2 { get { return IsFa ? "مدیریت چند حساب" : "Multiple accounts"; } }
    public static string Bullet3 { get { return IsFa ? "تست واقعی اتصال" : "Real connection test"; } }

    // Maps a service-owned AccountLabel ("No account linked" / "Account N of M · token")
    // to single-language display text. FA drops the token fragment.
    public static string AccountLabelText(string label)
    {
        if (string.IsNullOrEmpty(label)) return label;
        if (!IsFa) return label;
        if (label == "No account linked") return "حسابی ثبت نشده";
        const string pfx = "Account ";
        const string mid = " of ";
        if (label.StartsWith(pfx, StringComparison.Ordinal))
        {
            int dotIx = label.IndexOf("  ·  ", StringComparison.Ordinal);
            int midIx = label.IndexOf(mid, StringComparison.Ordinal);
            if (midIx > pfx.Length && dotIx > midIx + mid.Length)
            {
                string n = label.Substring(pfx.Length, midIx - pfx.Length);
                string m = label.Substring(midIx + mid.Length, dotIx - midIx - mid.Length);
                return "حساب " + n + " از " + m;
            }
        }
        return "حسابی ثبت نشده";
    }

    // Line-based mapping: TestMsg is multi-line ("\r\n" chunks), each line maps on its
    // own prefix, lines are re-joined with '\n'. Unknown lines pass through unchanged.
    public static string MapServiceMessage(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return msg;
        if (!IsFa) return msg;
        string[] lines = msg.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++) lines[i] = MapLineFa(lines[i]);
        return string.Join("\n", lines);
    }

    static string MapLineFa(string line)
    {
        if (string.IsNullOrEmpty(line)) return line;
        // longest prefixes first so every branch stays reachable
        if (Prefix(line, "No account linked yet")) return "حسابی ثبت نشده";
        if (Prefix(line, "No account linked")) return "حسابی ثبت نشده";
        if (Prefix(line, "That account is already saved")) return "این حساب قبلاً ذخیره شده است";
        if (Prefix(line, "Account switched")) return "حساب عوض شد";
        if (Prefix(line, "Account removed")) return "حساب حذف شد";
        if (Prefix(line, "Account added")) return "حساب ذخیره شد";
        if (Prefix(line, "IP registration failed")) return "ثبت IP ناموفق بود؛ دوباره تلاش کنید";
        if (Prefix(line, "IP registered")) return "IP ثبت شد";
        if (Prefix(line, "Public IP not found")) return "آدرس عمومی پیدا نشد";
        if (Prefix(line, "Public IP:")) return "آدرس عمومی: " + line.Substring("Public IP:".Length).Trim();
        if (Prefix(line, "Panel register:")) return "ثبت در پنل: " + line.Substring("Panel register:".Length).Trim();
        if (Prefix(line, "DNS server ")) return "سرور DNS: " + line.Substring("DNS server ".Length);
        if (Prefix(line, "Result:")) return "نتیجه: " + line.Substring("Result:".Length).Trim();
        if (Prefix(line, "Link not recognized")) return "این لینک معتبر نیست";
        if (Prefix(line, "Administrator approval")) return "دسترسی مدیر داده نشد؛ DNS تغییر نکرد";
        if (Prefix(line, "DNS was not set")) return "DNS تنظیم نشد؛ دوباره تلاش کنید";
        return line;
    }

    static bool Prefix(string s, string p) { return s != null && s.StartsWith(p, StringComparison.Ordinal); }
}
    
}
