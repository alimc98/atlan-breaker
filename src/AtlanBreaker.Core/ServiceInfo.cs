using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AtlanBreaker.Core
{
    // Remaining subscription data for the active account, parsed from the
    // client portal page (https://my.atlanbr.ir/my/<token>, see
    // internal/panel/portal.go). The portal is Persian HTML; the parser
    // works on tag-stripped, normalized text and degrades to HasData=false
    // when the page shape is not recognized.
    public class ServiceInfo
    {
        public bool HasData;
        public bool Blocked;          // portal state "غیرفعال یا تمام‌شده"
        public string ExpiresText = "";   // raw "yyyy-MM-dd" or ""
        public DateTime? ExpiresDate;
        public int? DaysLeft;         // null when no expiry date

        // volume-based quota
        public bool VolumeLimited;
        public long RemainingBytes;
        public long LimitBytes;
        public int VolumeUsedPct;     // 0..100, -1 when unknown
        public long DownBytes;
        public long UpBytes;
        public bool HasDownUp;

        // DNS-request-based quota (per day)
        public bool RequestsLimited;
        public long DailyReqLimit;
        public long UsedReqToday;
        public long RemainingReqToday;
        public bool HasReqToday;
        public int ReqUsedPct;        // 0..100, -1 when unknown

        public ServiceInfo()
        {
            VolumeUsedPct = -1;
            ReqUsedPct = -1;
        }
    }

    public static class ServiceInfoParser
    {
        static string Normalize(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '‌' || c == '‍') continue;           // ZWNJ/ZWJ
                if (c == 'ي') { sb.Append('ی'); continue; }   // Arabic yeh -> Persian yeh
                if (c == 'ك') { sb.Append('ک'); continue; }   // Arabic kaf -> Persian kaf
                if (c >= '۰' && c <= '۹') { sb.Append((char)('0' + c - '۰')); continue; } // Persian digits
                if (c >= '٠' && c <= '٩') { sb.Append((char)('0' + c - '٠')); continue; } // Arabic-Indic digits
                if (c == '٫') { sb.Append('.'); continue; }    // Arabic decimal separator
                sb.Append(c);
            }
            return sb.ToString();
        }

        static string StripTags(string html)
        {
            if (html == null) return "";
            string t = Regex.Replace(html, "(?is)<(script|style)[^>]*>.*?</\\1>", " ");
            t = Regex.Replace(t, "(?s)<[^>]+>", " ");
            t = t.Replace("&nbsp;", " ").Replace("&amp;", "&").Replace("&lt;", "<")
                 .Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&#39;", "'");
            return t;
        }

        static long ParseHumanBytes(string num, string unit)
        {
            double v;
            if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return 0;
            double mult = 1;
            if (unit == "GB") mult = 1073741824.0;
            else if (unit == "MB") mult = 1048576.0;
            else if (unit == "KB") mult = 1024.0;
            return (long)(v * mult);
        }

        static readonly Regex HumanRx = new Regex(@"([0-9]+(?:\.[0-9]+)?)\s*(GB|MB|KB|B)\b");

        static bool HumanAfter(string text, int start, out long bytes)
        {
            bytes = 0;
            if (start < 0 || start >= text.Length) return false;
            Match m = HumanRx.Match(text, start);
            if (!m.Success) return false;
            bytes = ParseHumanBytes(m.Groups[1].Value, m.Groups[2].Value);
            return true;
        }

        public static ServiceInfo ParsePortal(string html)
        {
            return ParsePortal(html, DateTime.Now);
        }

        public static ServiceInfo ParsePortal(string html, DateTime now)
        {
            ServiceInfo info = new ServiceInfo();
            if (string.IsNullOrEmpty(html)) return info;
            string t = Normalize(StripTags(html));

            int remainIx = t.IndexOf("ترافیک باقیمانده", StringComparison.Ordinal);
            int expiryIx = t.IndexOf("تاریخ انقضا", StringComparison.Ordinal);
            if (remainIx < 0 && expiryIx < 0) return info; // not a portal account page
            info.HasData = true;

            info.Blocked = t.IndexOf("غیرفعال یا تمامشده", StringComparison.Ordinal) >= 0;

            // --- volume quota: remaining value right after its label ---
            if (remainIx >= 0)
            {
                string after = t.Substring(remainIx);
                if (after.IndexOf("بدون محدودیت", StringComparison.Ordinal) == 0 + after.IndexOf("بدون محدودیت", StringComparison.Ordinal) && after.StartsWith("ترافیک باقیمانده"))
                {
                    // label first, then either a size or بدون محدودیت
                    int labEnd = "ترافیک باقیمانده".Length;
                    string tail = after.Substring(labEnd).TrimStart();
                    if (tail.StartsWith("بدون محدودیت")) info.VolumeLimited = false;
                    else
                    {
                        long rem;
                        if (HumanAfter(t, remainIx + labEnd, out rem))
                        {
                            info.VolumeLimited = true;
                            info.RemainingBytes = rem;
                        }
                    }
                }
                // download / upload of this period (stat line after remaining)
                long dl;
                int dlIx = t.IndexOf("دانلود", remainIx, StringComparison.Ordinal);
                if (dlIx >= 0 && HumanAfter(t, dlIx + "دانلود".Length, out dl))
                {
                    long up; int upIx = t.IndexOf("آپلود", dlIx, StringComparison.Ordinal);
                    if (upIx >= 0 && HumanAfter(t, upIx + "آپلود".Length, out up))
                    {
                        info.DownBytes = dl; info.UpBytes = up; info.HasDownUp = true;
                    }
                }
            }

            // used percent + total limit: "مصرف این دوره 42% از 50.0 GB"
            Match m = Regex.Match(t, @"مصرف این دوره\s*([0-9]+)\s*%");
            if (m.Success)
            {
                info.VolumeUsedPct = int.Parse(m.Groups[1].Value);
                long lim;
                if (HumanAfter(t, m.Index + m.Length, out lim) && lim > 0)
                {
                    info.LimitBytes = lim;
                    if (!info.VolumeLimited) { /* pct printed only when limited */ }
                }
            }

            // --- DNS request quota ---
            m = Regex.Match(t, @"([0-9]+) درخواست در روز");
            if (m.Success)
            {
                info.RequestsLimited = true;
                info.DailyReqLimit = long.Parse(m.Groups[1].Value);
            }
            m = Regex.Match(t, @"([0-9]+) درخواست امروز،\s*([0-9]+) باقیمانده");
            if (m.Success)
            {
                info.HasReqToday = true;
                info.UsedReqToday = long.Parse(m.Groups[1].Value);
                info.RemainingReqToday = long.Parse(m.Groups[2].Value);
            }
            else
            {
                m = Regex.Match(t, @"امروز هنوز درخواستی ثبت نشده\s*\(\s*([0-9]+) مجاز\s*\)");
                if (m.Success)
                {
                    info.HasReqToday = true;
                    info.UsedReqToday = 0;
                    info.RemainingReqToday = long.Parse(m.Groups[1].Value);
                    if (!info.RequestsLimited && info.DailyReqLimit == 0) info.DailyReqLimit = info.RemainingReqToday;
                }
                else
                {
                    m = Regex.Match(t, @"([0-9]+) درخواست امروز(?!،)");
                    if (m.Success && !info.HasReqToday)
                    {
                        // unlimited plan still reports today's count
                        info.HasReqToday = true;
                        info.UsedReqToday = long.Parse(m.Groups[1].Value);
                    }
                }
            }
            m = Regex.Match(t, @"درخواست DNS امروز\s*([0-9]+)\s*%");
            if (m.Success) info.ReqUsedPct = int.Parse(m.Groups[1].Value);
            else if (info.RequestsLimited && info.DailyReqLimit > 0 && info.HasReqToday)
            {
                long pct = info.UsedReqToday * 100 / info.DailyReqLimit;
                info.ReqUsedPct = (int)Math.Min(100, pct);
            }

            // --- expiry ---
            if (expiryIx >= 0)
            {
                string tail = t.Substring(expiryIx + "تاریخ انقضا".Length);
                Match dm = Regex.Match(tail, @"([0-9]{4}-[0-9]{2}-[0-9]{2})");
                if (dm.Success)
                {
                    info.ExpiresText = dm.Groups[1].Value;
                    DateTime d;
                    if (DateTime.TryParseExact(info.ExpiresText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                    {
                        info.ExpiresDate = d;
                        info.DaysLeft = (d.Date - now.Date).Days;
                    }
                }
            }
            return info;
        }
    }
}
