using System;

namespace AtlanBreaker.Linux.Services
{
    // Minimal EN/FA strings for the Linux GUI (WPF app has its own UiText).
    public static class LinuxStrings
    {
        public static bool IsFa = true;

        static string T(string fa, string en) { return IsFa ? fa : en; }

        public static string FaDigits(string s)
        {
            if (s == null || !IsFa) return s ?? "";
            char[] chars = s.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (chars[i] >= '0' && chars[i] <= '9') chars[i] = (char)('۰' + chars[i] - '0');
            return new string(chars);
        }

        public static string Dashboard { get { return T("داشبورد", "Dashboard"); } }
        public static string Connection { get { return T("اتصال", "Connection"); } }
        public static string Settings { get { return T("تنظیمات", "Settings"); } }
        public static string Log { get { return T("لاگ", "Log"); } }
        public static string PowerOnText { get { return T("روشن کردن DNS Atlan Breaker", "Turn on Atlan Breaker DNS"); } }
        public static string PowerOffText { get { return T("خاموش کردن (بازنشانی DNS قبلی)", "Turn off (restore previous DNS)"); } }
        public static string Connected { get { return T("متصل — DNS Atlan Breaker فعال است", "Connected — Atlan Breaker DNS active"); } }
        public static string Disconnected { get { return T("قطع — DNS Atlan Breaker فعال نیست", "Disconnected — Atlan Breaker DNS not active"); } }
        public static string ServerLabel { get { return T("سرور DNS", "DNS server"); } }
        public static string PingLabel { get { return T("پینگ", "Ping"); } }
        public static string NoReply { get { return T("پاسخی نیامد", "no reply"); } }
        public static string AdminHint { get { return T("برای تغییر DNS، برنامه را با دسترسی مدیر (pkexec) اجرا کنید.", "Run the app as administrator (pkexec) to change DNS."); } }
        public static string PanelDns { get { return T("DNS Atlan Breaker", "Atlan Breaker DNS"); } }
        public static string DirectDns { get { return T("DNS مستقیم", "Direct DNS"); } }
        public static string NoDns { get { return T("بدون DNS (پیش‌فرض سیستم)", "No DNS (system default)"); } }
        public static string NoAdapters { get { return T("آداپتور شبکه‌ای پیدا نشد", "No network adapter found"); } }
        public static string ConnViaPanel { get { return T("حل نام‌ها از طریق DNS Atlan Breaker انجام می‌شود", "Name resolution goes through Atlan Breaker DNS"); } }
        public static string ConnDirectOnly { get { return T("DNS Atlan Breaker روی هیچ آداپتوری فعال نیست", "Atlan Breaker DNS is not active on any adapter"); } }
        public static string AccountsTitle { get { return T("حساب‌ها", "Accounts"); } }
        public static string PasteLinkHint { get { return T("لینک پنل یا توکن را اینجا بچسبانید", "Paste the panel link or token here"); } }
        public static string AddAccount { get { return T("افزودن", "Add"); } }
        public static string RemoveAccount { get { return T("حذف انتخاب‌شده", "Remove selected"); } }
        public static string AutoConnect { get { return T("اتصال خودکار هنگام اجرا", "Auto-connect on startup"); } }
        public static string TestConnection { get { return T("تست اتصال", "Test connection"); } }
        public static string Refresh { get { return T("بازخوانی", "Refresh"); } }
        public static string RefreshService { get { return T("بازخوانی اطلاعات اشتراک", "Refresh service info"); } }
        public static string Language { get { return T("زبان: فارسی", "Language: English"); } }
        public static string ToggleLanguage { get { return T("English", "فارسی"); } }
        public static string MyService { get { return T("اشتراک من", "My service"); } }
        public static string ServiceUnavailable { get { return T("اطلاعات اشتراک در دسترس نیست", "Service info unavailable"); } }
        public static string LogEmpty { get { return T("لاگی ثبت نشده است", "No log entries yet"); } }
        public static string RemainingTraffic { get { return T("ترافیک باقیمانده", "Remaining traffic"); } }
        public static string Expiry { get { return T("انقضا", "Expiry"); } }
        public static string DaysLeft(int d) { return IsFa ? d + " روز مانده" : d + " days left"; }
        public static string Unlimited { get { return T("بدون محدودیت", "Unlimited"); } }

        public static string FormatBytes(long b)
        {
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024.0).ToString("0.0") + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString("0.0") + " MB";
            return (b / 1073741824.0).ToString("0.00") + " GB";
        }
    }
}
