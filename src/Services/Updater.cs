using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace TouchDeck.Services
{
    /// <summary>
    /// Installs an update in place: downloads the release's TouchDeck.exe next to the running one, checks it
    /// (size, exe header, and GitHub's SHA-256 when given), swaps the files (Windows lets a running exe be
    /// renamed), then starts the new version, which waits for this one to close.
    /// </summary>
    public static class Updater
    {
        const string OldSuffix = ".old.exe", NewSuffix = ".update.exe";

        public static async Task<string?> InstallAsync(UpdateChecker.Result r, IProgress<double>? progress, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(r.DownloadUrl)) return "This release has no TouchDeck.exe attached.";
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return "Can't find TouchDeck's own exe.";
            string dir = Path.GetDirectoryName(exe)!, baseName = Path.Combine(dir, Path.GetFileNameWithoutExtension(exe));
            string tmp = baseName + NewSuffix, old = baseName + OldSuffix;
            try
            {
                using (var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("TouchDeck-updater");
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromMinutes(10));
                    using var resp = await http.GetAsync(r.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength ?? r.Size;
                    await using var src = await resp.Content.ReadAsStreamAsync(cts.Token);
                    await using var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
                    var buf = new byte[1 << 16]; long done = 0; int n;
                    while ((n = await src.ReadAsync(buf, cts.Token)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n), cts.Token);
                        done += n;
                        if (total > 0) progress?.Report((double)done / total);
                    }
                }
                if (Verify(tmp, r) is string bad) { TryDelete(tmp); return bad; }

                // Swap: running exe -> .old.exe, download -> exe. Roll back if the second step fails.
                TryDelete(old);
                File.Move(exe, old);
                try { File.Move(tmp, exe); }
                catch { File.Move(old, exe); throw; }

                Process.Start(new ProcessStartInfo(exe, $"--after-update {Environment.ProcessId}") { UseShellExecute = false, WorkingDirectory = dir });
                return null; // success: caller exits so the new version can take over
            }
            catch (UnauthorizedAccessException)
            {
                TryDelete(tmp);
                return "TouchDeck's folder isn't writable (e.g. Program Files). Move TouchDeck.exe to a folder you own, or download it from the release page.";
            }
            catch (OperationCanceledException) { TryDelete(tmp); return "Download timed out."; }
            catch (Exception ex) { AppHost.Log(ex); TryDelete(tmp); return "Update failed: " + ex.Message; }
        }

        static string? Verify(string path, UpdateChecker.Result r)
        {
            var fi = new FileInfo(path);
            if (fi.Length < 1_000_000) return "The download was too small to be TouchDeck.";
            if (r.Size > 0 && fi.Length != r.Size) return "The download is incomplete.";
            using var f = File.OpenRead(path);
            if (f.ReadByte() != 'M' || f.ReadByte() != 'Z') return "The download isn't a Windows program.";
            if (!string.IsNullOrEmpty(r.Sha256))
            {
                f.Position = 0;
                var hash = Convert.ToHexString(SHA256.HashData(f));
                if (!hash.Equals(r.Sha256, StringComparison.OrdinalIgnoreCase)) return "The download didn't match GitHub's checksum, so it wasn't installed.";
            }
            return null;
        }

        /// <summary>Run at startup: wait for the previous version to close, then clean up its leftover file.</summary>
        public static void AfterUpdate(string[] args)
        {
            int i = Array.IndexOf(args, "--after-update");
            if (i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int pid))
            {
                try { using var p = Process.GetProcessById(pid); p.WaitForExit(15000); } catch { }
            }
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            var old = Path.Combine(Path.GetDirectoryName(exe)!, Path.GetFileNameWithoutExtension(exe) + OldSuffix);
            for (int k = 0; k < 10 && File.Exists(old); k++) { TryDelete(old); if (File.Exists(old)) Thread.Sleep(300); }
        }

        public static bool JustUpdated(string[] args) => Array.IndexOf(args, "--after-update") >= 0;

        static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
    }
}
