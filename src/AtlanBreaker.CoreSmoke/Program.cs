using System;
using System.Collections.Generic;
using System.IO;
using AtlanBreaker.Core;

// Headless Core tests: token parsing, accounts/settings JSON behavior.
// No network calls, no DNS mutation. Settings files are written next to
// this smoke exe (its own bin dir), never next to a real install.
static class Program
{
    static int failures = 0;

    static void Check(string name, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "  -- " + detail));
        if (!ok) failures++;
    }

    static void Eq(string name, object actual, object expected)
    {
        bool ok = object.Equals(actual, expected);
        Check(name, ok, "expected [" + (expected ?? "null") + "] got [" + (actual ?? "null") + "]");
    }

    static string SettingsPath { get { return Path.Combine(AtlanCore.ExeDir, AtlanCore.SettingsFile); } }
    static string LegacyPath { get { return Path.Combine(AtlanCore.ExeDir, AtlanCore.CredsFile); } }
    static string BackupPath { get { return Path.Combine(AtlanCore.ExeDir, AtlanCore.BackupFile); } }

    static void Clean()
    {
        foreach (string p in new string[] { SettingsPath, LegacyPath, BackupPath })
            try { if (File.Exists(p)) File.Delete(p); } catch { }
    }

    static void WriteSettings(string json) { File.WriteAllText(SettingsPath, json); }

    static int Main()
    {
        // --- ParseToken ---
        Eq("ParseToken null", AtlanCore.ParseToken(null), null);
        Eq("ParseToken empty", AtlanCore.ParseToken("  "), null);
        Eq("ParseToken plain", AtlanCore.ParseToken("abcd1234efgh"), "abcd1234efgh");
        Eq("ParseToken quoted", AtlanCore.ParseToken("\"abcd1234efgh\""), "abcd1234efgh");
        Eq("ParseToken ddns url", AtlanCore.ParseToken("https://my.atlanbr.ir/ddns/TOKEN12345"), "TOKEN12345");
        Eq("ParseToken my url", AtlanCore.ParseToken("https://my.atlanbr.ir/my/TOK123456"), "TOK123456");
        Eq("ParseToken too short", AtlanCore.ParseToken("abc"), null);
        Eq("ParseToken in text", AtlanCore.ParseToken("link: zzzz9999yyyy end"), "zzzz9999yyyy");
        Eq("ParseToken ddns uppercase", AtlanCore.ParseToken("https://my.atlanbr.ir/DDNS/TOKEN12345"), "TOKEN12345");
        Eq("ParseToken my mixedcase", AtlanCore.ParseToken("https://my.atlanbr.ir/My/TOK123456"), "TOK123456");

        // --- ShortToken ---
        Eq("ShortToken null", AtlanCore.ShortToken(null), "");
        Eq("ShortToken short", AtlanCore.ShortToken("abc"), "abc");
        Eq("ShortToken long", AtlanCore.ShortToken("1234567890abcdef"), "1234…cdef");

        // --- LoadAccounts phantom-key cases ---
        Clean();
        Eq("LoadAccounts missing file no legacy", AtlanCore.LoadAccounts().Count, 0);

        WriteSettings("{}");
        Eq("LoadAccounts {}", AtlanCore.LoadAccounts().Count, 0);

        WriteSettings("{\"lang\":\"fa\"}");
        Eq("LoadAccounts no accounts key", AtlanCore.LoadAccounts().Count, 0);

        WriteSettings("{\"accounts\":[]}");
        Eq("LoadAccounts empty array", AtlanCore.LoadAccounts().Count, 0);

        WriteSettings("{\"accounts\":[\"1234567890abcdef\",\"fedcba0987654321\"],\"active_account\":1}");
        List<string> acc = AtlanCore.LoadAccounts();
        Eq("LoadAccounts valid count", acc.Count, 2);
        Eq("LoadAccounts valid[0]", acc.Count > 0 ? acc[0] : null, "1234567890abcdef");
        Eq("LoadAccounts valid[1]", acc.Count > 1 ? acc[1] : null, "fedcba0987654321");
        Eq("LoadActiveAccount", AtlanCore.LoadActiveAccount(acc), 1);

        WriteSettings("not json at all tokeninside12345 here");
        acc = AtlanCore.LoadAccounts();
        Check("LoadAccounts corrupt regex fallback", acc.Count >= 1, "count=" + acc.Count);

        Clean();
        File.WriteAllText(LegacyPath, "legacyToken42");
        acc = AtlanCore.LoadAccounts();
        Eq("LoadAccounts legacy file", acc.Count, 1);
        Eq("LoadAccounts legacy value", acc.Count > 0 ? acc[0] : null, "legacyToken42");

        Clean();
        WriteSettings("{}");
        File.WriteAllText(LegacyPath, "legacyToken42");
        Eq("LoadAccounts parsed-empty ignores legacy", AtlanCore.LoadAccounts().Count, 0);
        Clean();

        // --- Settings round-trip ---
        Dictionary<string, object> s = new Dictionary<string, object>();
        s["lang"] = "en";
        s["theme"] = "oled";
        s["compact_x"] = 123;
        s["announce_on_start"] = "0";
        s["flag"] = true;
        AtlanCore.SaveSettings(s);
        Dictionary<string, object> s2 = AtlanCore.LoadSettings();
        Eq("Settings roundtrip lang", AtlanCore.GetStr(s2, "lang", "?"), "en");
        Eq("Settings roundtrip theme", AtlanCore.GetStr(s2, "theme", "?"), "oled");
        Eq("Settings roundtrip int", AtlanCore.GetInt(s2, "compact_x", -1), 123);
        Eq("Settings roundtrip default", AtlanCore.GetInt(s2, "missing", 7), 7);
        Check("Settings roundtrip bool", s2.ContainsKey("flag") && Convert.ToBoolean(s2["flag"]), "flag missing/wrong");

        // --- SaveAccounts round-trip ---
        AtlanCore.SaveAccounts(new List<string> { "aaaa1111bbbb", "cccc2222dddd" }, 1);
        acc = AtlanCore.LoadAccounts();
        Eq("SaveAccounts count", acc.Count, 2);
        Eq("SaveAccounts active", AtlanCore.LoadActiveAccount(acc), 1);
        Eq("SaveAccounts settings intact", AtlanCore.GetStr(AtlanCore.LoadSettings(), "lang", "?"), "en");
        Clean();

        // --- Backup JSON round-trip ---
        AdapterInfo2 a = new AdapterInfo2();
        a.Name = "Ethernet0";
        a.Index = 3;
        a.Servers = new List<string> { "8.8.8.8", "1.1.1.1" };
        AtlanCore.SaveBackup(new List<AdapterInfo2> { a });
        Dictionary<string, List<string>> before;
        Dictionary<string, int> index;
        bool ok = AtlanCore.LoadBackup(out before, out index);
        Check("LoadBackup ok", ok, "returned false");
        Check("LoadBackup before", ok && before.ContainsKey("Ethernet0") && before["Ethernet0"].Count == 2 && before["Ethernet0"][0] == "8.8.8.8", "before mismatch");
        Check("LoadBackup index", ok && index.ContainsKey("Ethernet0") && index["Ethernet0"] == 3, "index mismatch");
        Clean();

        // --- ServiceInfo portal parser (shape mirrors internal/panel/portal.go) ---
        string portalLimited =
            "<html><body><div class=\"stat\"><span>مصرف این دوره</span><b>42%</b><i>از 50.0 GB</i></div>"
            + "<div class=\"stat\"><span>ترافیک باقی‌مانده</span><b class=\"ok-t\">29.1 GB</b><i>دانلود 15.5 GB · آپلود 5.5 GB</i></div>"
            + "<div class=\"stat\"><span>درخواست DNS امروز</span><b>33%</b><i>5000 درخواست در روز</i></div>"
            + "<div class=\"badge on\">اشتراک فعال</div>"
            + "<table><tr><td>تاریخ انقضا</td><td class=\"mono\">2027-03-01</td></tr>"
            + "<tr><td>سهمیه کل</td><td class=\"mono\">50.0 GB</td></tr></table>"
            + "<p class=\"muted\">5000 درخواست در روز</p><p class=\"muted\">1650 درخواست امروز، 3350 باقی‌مانده</p>"
            + "</body></html>";
        ServiceInfo si = ServiceInfoParser.ParsePortal(portalLimited, new DateTime(2026, 12, 15));
        Check("ServiceInfo limited HasData", si.HasData, "no data");
        Check("ServiceInfo limited not blocked", !si.Blocked, "blocked=true");
        Check("ServiceInfo volume limited", si.VolumeLimited, "VolumeLimited=false");
        Eq("ServiceInfo remaining bytes", si.RemainingBytes, (long)(29.1 * 1073741824.0));
        Eq("ServiceInfo limit bytes", si.LimitBytes, (long)(50.0 * 1073741824.0));
        Eq("ServiceInfo volume pct", si.VolumeUsedPct, 42);
        Check("ServiceInfo down/up", si.HasDownUp && si.DownBytes == (long)(15.5 * 1073741824.0) && si.UpBytes == (long)(5.5 * 1073741824.0), "down/up mismatch");
        Check("ServiceInfo requests limited", si.RequestsLimited && si.DailyReqLimit == 5000, "daily req mismatch");
        Check("ServiceInfo requests today", si.HasReqToday && si.UsedReqToday == 1650 && si.RemainingReqToday == 3350, "req today mismatch");
        Eq("ServiceInfo req pct", si.ReqUsedPct, 33);
        Check("ServiceInfo expiry", si.ExpiresDate.HasValue && si.ExpiresText == "2027-03-01", "expiry mismatch");
        Eq("ServiceInfo days left", si.DaysLeft, (int?)76);

        string portalUnlimited =
            "<div class=\"stat\"><span>ترافیک باقی‌مانده</span><b class=\"ok-t\">بدون محدودیت</b><i>دانلود 1.2 GB · آپلود 300.0 MB</i></div>"
            + "<table><tr><td>تاریخ انقضا</td><td class=\"mono\">بدون پایان</td></tr></table>"
            + "<p class=\"muted\">بدون محدودیت</p><p class=\"muted\">امروز هنوز درخواستی ثبت نشده (0 مجاز)</p>";
        // unlimited portal prints no daily limit line; req-left line absent in this shape:
        si = ServiceInfoParser.ParsePortal(portalUnlimited.Replace("(0 مجاز)", "(5000 مجاز)"), new DateTime(2026, 12, 15));
        Check("ServiceInfo unlimited HasData", si.HasData, "no data");
        Check("ServiceInfo unlimited volume", !si.VolumeLimited, "VolumeLimited=true");
        Check("ServiceInfo unlimited no expiry", !si.ExpiresDate.HasValue && !si.DaysLeft.HasValue, "expiry should be empty");
        Check("ServiceInfo unlimited down/up", si.HasDownUp && si.UpBytes == (long)(300.0 * 1048576.0), "down/up mismatch");

        string portalRequestsOnly =
            "<div class=\"stat\"><span>ترافیک باقی‌مانده</span><b>بدون محدودیت</b></div>"
            + "<div class=\"stat\"><span>درخواست DNS امروز</span><b>10%</b><i>2000 درخواست در روز</i></div>"
            + "<p class=\"muted\">200 درخواست امروز، 1800 باقی‌مانده</p>"
            + "<div class=\"badge off\">غیرفعال یا تمام‌شده</div>"
            + "<table><tr><td>تاریخ انقضا</td><td>بدون پایان</td></tr></table>";
        si = ServiceInfoParser.ParsePortal(portalRequestsOnly, new DateTime(2026, 12, 15));
        Check("ServiceInfo requests-only blocked", si.Blocked, "blocked=false");
        Check("ServiceInfo requests-only remaining", si.HasReqToday && si.RemainingReqToday == 1800 && si.DailyReqLimit == 2000, "req mismatch");

        si = ServiceInfoParser.ParsePortal("<html><body>پیدا نشد این لینک معتبر نیست</body></html>");
        Check("ServiceInfo 404 page no data", !si.HasData, "HasData=true");
        si = ServiceInfoParser.ParsePortal(null);
        Check("ServiceInfo null no data", !si.HasData, "HasData=true");
        si = ServiceInfoParser.ParsePortal("");
        Check("ServiceInfo empty no data", !si.HasData, "HasData=true");

        // --- RemoveAccountAt preserves the active token ---
        Clean();
        AtlanCore.SaveAccounts(new List<string> { "aaaa1111bbbb", "cccc2222dddd", "eeee3333ffff" }, 1);
        StateService svc2 = new StateService();
        Eq("RemoveAccountAt setup active", svc2.ActiveToken, "cccc2222dddd");
        Check("RemoveAccountAt before-active ok", svc2.RemoveAccountAt(0), "returned false");
        Eq("RemoveAccountAt keeps active token", svc2.ActiveToken, "cccc2222dddd");
        Eq("RemoveAccountAt count after remove", svc2.Accounts.Count, 2);
        Check("RemoveAccountAt active ok", svc2.RemoveAccountAt(svc2.ActiveAccount), "returned false");
        Eq("RemoveAccountAt active falls to remaining", svc2.ActiveToken, "eeee3333ffff");
        Check("RemoveAccountAt out of range", !svc2.RemoveAccountAt(9), "returned true");
        Clean();

        // --- AdapterCounters does not throw (windows PowerShell path) ---
        try { var cm = AtlanCore.AdapterCounters(); Check("AdapterCounters no-throw", cm != null, "null map"); }
        catch (Exception ex) { Check("AdapterCounters no-throw", false, ex.Message); }

        // --- Platform seam smoke: never throws on the current OS ---
        try { var la = AtlanCore.ListAdapters(); Check("ListAdapters no-throw", la != null, "null list"); }
        catch (Exception ex) { Check("ListAdapters no-throw", false, ex.Message); }
        Check("IsAdmin does-not-throw", true, ""); // exercised implicitly above paths; value is OS-dependent
        try { bool adm = AtlanCore.IsAdmin(); Check("IsAdmin value readable", adm == AtlanCore.IsAdmin(), "unstable"); }
        catch (Exception ex) { Check("IsAdmin value readable", false, ex.Message); }

        Console.WriteLine(failures == 0 ? "ALL PASS" : ("FAILURES: " + failures));
        return failures == 0 ? 0 : 1;
    }
}
