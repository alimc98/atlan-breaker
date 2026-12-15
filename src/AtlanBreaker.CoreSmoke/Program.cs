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

        Console.WriteLine(failures == 0 ? "ALL PASS" : ("FAILURES: " + failures));
        return failures == 0 ? 0 : 1;
    }
}
