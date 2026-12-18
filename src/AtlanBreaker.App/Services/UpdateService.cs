using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AtlanBreaker.Core;

namespace AtlanBreaker.App.Services
{
    public class UpdateInfo
    {
        public string Tag = "";
        public Version Version;
        public string DownloadUrl = "";
        public long Size;
        public string Sha256 = "";
        public string ReleaseUrl = "";
    }

    // GitHub Releases updater for alimc98/atlan-breaker. The published asset
    // is the single-file AtlanBreaker.exe; installing swaps the exe via a
    // one-shot PowerShell script (a running exe cannot overwrite itself)
    // and relaunches. Check/download never throw; failures surface as
    // LastError / false so the UI can report them in the current language.
    public class UpdateService
    {
        const string Repo = "alimc98/atlan-breaker";

        readonly SettingsStore settings;
        readonly Action requestExit;
        readonly HttpClient http;

        public string LastError = "";

        public UpdateService(SettingsStore settingsStore, Action requestExitAction)
        {
            settings = settingsStore;
            requestExit = requestExitAction;
            http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("AtlanBreaker");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        }

        public static Version CurrentVersion
        {
            get { return ParseVersion(UiText.VersionText); }
        }

        public static Version ParseVersion(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return new Version(0, 0);
            string s = tag.Trim();
            if (s.StartsWith("v") || s.StartsWith("V")) s = s.Substring(1);
            string[] parts = s.Split('.');
            int[] nums = new int[4];
            for (int i = 0; i < parts.Length && i < 4; i++)
            {
                int v;
                nums[i] = int.TryParse(parts[i], out v) ? v : 0;
            }
            return new Version(nums[0], nums[1], nums[2], nums[3]);
        }

        public async Task<UpdateInfo> CheckAsync(CancellationToken ct)
        {
            LastError = "";
            try
            {
                string url = "https://api.github.com/repos/" + Repo + "/releases/latest";
                string body;
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(TimeSpan.FromSeconds(20));
                    body = await http.GetStringAsync(url, cts.Token).ConfigureAwait(false);
                }
                UpdateInfo info = ParseLatest(body);
                if (info == null) return null;
                if (info.Version <= CurrentVersion) return null;
                return info;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null; // no release published yet: treat as up to date
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                AppLog.Write("Update check failed: " + ex.Message);
                return null;
            }
        }

        static UpdateInfo ParseLatest(string json)
        {
            try
            {
                using (JsonDocument doc = JsonDocument.Parse(json))
                {
                    JsonElement root = doc.RootElement;
                    string tag = root.TryGetProperty("tag_name", out JsonElement t) ? t.GetString() : null;
                    if (string.IsNullOrEmpty(tag)) return null;
                    var info = new UpdateInfo { Tag = tag, Version = ParseVersion(tag) };
                    if (root.TryGetProperty("html_url", out JsonElement h)) info.ReleaseUrl = h.GetString() ?? "";
                    string bestUrl = null;
                    long bestSize = 0;
                    string bestSha = "";
                    if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement a in assets.EnumerateArray())
                        {
                            string name = a.TryGetProperty("name", out JsonElement n) ? (n.GetString() ?? "") : "";
                            string dl = a.TryGetProperty("browser_download_url", out JsonElement d) ? (d.GetString() ?? "") : "";
                            if (string.IsNullOrEmpty(dl) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                            long size = a.TryGetProperty("size", out JsonElement sz) && sz.TryGetInt64(out long sv) ? sv : 0;
                            string sha = "";
                            if (a.TryGetProperty("digest", out JsonElement dg))
                            {
                                string dv = dg.GetString() ?? "";
                                int colon = dv.IndexOf(':');
                                if (colon >= 0) dv = dv.Substring(colon + 1);
                                sha = dv.Trim().ToLowerInvariant();
                            }
                            bool preferred = name.Equals("AtlanBreaker.exe", StringComparison.OrdinalIgnoreCase);
                            bool winx64 = name.IndexOf("win-x64", StringComparison.OrdinalIgnoreCase) >= 0;
                            if (bestUrl == null || preferred || (winx64 && !bestUrl.Contains("AtlanBreaker")))
                            {
                                bestUrl = dl; bestSize = size; bestSha = sha;
                                if (preferred) break;
                            }
                        }
                    }
                    if (bestUrl == null) return null;
                    info.DownloadUrl = bestUrl;
                    info.Size = bestSize;
                    info.Sha256 = bestSha;
                    return info;
                }
            }
            catch { return null; }
        }

        // Startup check, throttled to once per 24h via settings. onFound gets
        // the release tag. Runs fully in the background, never throws.
        public void CheckInBackground(Action<string> onFound)
        {
            try
            {
                string last = settings.GetStr("last_update_check", "");
                DateTime when;
                if (DateTime.TryParse(last, out when) && (DateTime.Now - when).TotalHours < 24) return;
                settings.Set("last_update_check", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                settings.Save();
                Task.Run(async delegate
                {
                    UpdateInfo info = await CheckAsync(CancellationToken.None).ConfigureAwait(false);
                    if (info != null)
                    {
                        AppLog.Write("Update available: " + info.Tag);
                        if (onFound != null) onFound(info.Tag);
                    }
                });
            }
            catch { }
        }

        public async Task<bool> DownloadAsync(UpdateInfo info, string dest, IProgress<double> progress, CancellationToken ct)
        {
            LastError = "";
            try
            {
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(TimeSpan.FromMinutes(15));
                    using (HttpResponseMessage resp = await http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false))
                    {
                        resp.EnsureSuccessStatusCode();
                        long total = resp.Content.Headers.ContentLength ?? info.Size;
                        using (Stream src = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false))
                        using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            byte[] buf = new byte[81920];
                            long readTotal = 0;
                            int read;
                            while ((read = await src.ReadAsync(buf, 0, buf.Length, cts.Token).ConfigureAwait(false)) > 0)
                            {
                                await dst.WriteAsync(buf, 0, read, cts.Token).ConfigureAwait(false);
                                readTotal += read;
                                if (progress != null && total > 0)
                                    progress.Report(readTotal * 100.0 / total);
                            }
                        }
                    }
                }
                if (!string.IsNullOrEmpty(info.Sha256))
                {
                    string actual;
                    using (var sha = SHA256.Create())
                    using (var fs = File.OpenRead(dest))
                        actual = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
                    if (actual != info.Sha256)
                    {
                        LastError = "SHA256 mismatch.";
                        return false;
                    }
                }
                if (progress != null) progress.Report(100);
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                AppLog.Write("Update download failed: " + ex.Message);
                return false;
            }
        }

        // Download + verify + swap exe + relaunch + exit this instance.
        // Returns null on success path taken (app exits), else error text kind.
        public async Task<string> DownloadAndInstallAsync(UpdateInfo info, IProgress<double> progress, CancellationToken ct)
        {
            string dest = Path.Combine(Path.GetTempPath(), "AtlanBreaker-update.exe");
            try { if (File.Exists(dest)) File.Delete(dest); } catch { }
            bool ok = await DownloadAsync(info, dest, progress, ct).ConfigureAwait(false);
            if (!ok) return "failed";
            if (!LaunchInstaller(dest)) return "failed";
            AppLog.Write("Update installer launched for " + info.Tag + "; exiting for swap.");
            if (requestExit != null) requestExit();
            return null;
        }

        bool LaunchInstaller(string downloadedPath)
        {
            try
            {
                string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
                string scriptPath = Path.Combine(Path.GetTempPath(), "atlan-update-" + pid + ".ps1");
                string script =
                    "$exe = '" + PsQuote(exe) + "'\r\n" +
                    "$new = '" + PsQuote(downloadedPath) + "'\r\n" +
                    "$owner = " + pid + "\r\n" +
                    "while (Get-Process -Id $owner -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 250 }\r\n" +
                    "Start-Sleep -Milliseconds 300\r\n" +
                    "Copy-Item -LiteralPath $new -Destination $exe -Force\r\n" +
                    "Remove-Item -LiteralPath $new -Force -ErrorAction SilentlyContinue\r\n" +
                    "Start-Process -FilePath $exe\r\n" +
                    "Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue\r\n";
                File.WriteAllText(scriptPath, script, System.Text.Encoding.UTF8);
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                System.Diagnostics.Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                AppLog.Write("Update installer launch failed: " + ex.Message);
                return false;
            }
        }

        static string PsQuote(string s)
        {
            return (s ?? "").Replace("'", "''");
        }
    }
}
