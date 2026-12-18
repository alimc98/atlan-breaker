using System;
using System.IO;
using System.Text;
using AtlanBreaker.Core;

namespace AtlanBreaker.App.Services
{
    // Append-only file log next to the exe (atlan-breaker.log), capped at
    // ~1 MB by trimming to the last ~512 KB. Thread-safe, never throws.
    public static class AppLog
    {
        static readonly object Gate = new object();

        public static string FilePath
        {
            get { return Path.Combine(AtlanCore.ExeDir, "atlan-breaker.log"); }
        }

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    string path = FilePath;
                    try
                    {
                        var fi = new FileInfo(path);
                        if (fi.Exists && fi.Length > 1024 * 1024) Trim(path);
                    }
                    catch { }
                    File.AppendAllText(path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + (message ?? "") + "\r\n",
                        Encoding.UTF8);
                }
            }
            catch { }
        }

        static void Trim(string path)
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            int keep = 512 * 1024;
            if (text.Length > keep) text = text.Substring(text.Length - keep);
            int nl = text.IndexOf('\n');
            if (nl >= 0) text = text.Substring(nl + 1);
            File.WriteAllText(path, text, Encoding.UTF8);
        }

        public static string ReadTail()
        {
            try
            {
                lock (Gate)
                {
                    string path = FilePath;
                    if (!File.Exists(path)) return "";
                    return File.ReadAllText(path, Encoding.UTF8);
                }
            }
            catch { return ""; }
        }
    }
}
