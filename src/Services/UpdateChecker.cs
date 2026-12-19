using System;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace TouchDeck.Services
{
    /// <summary>Checks a GitHub repo's latest release (e.g. billyke2000s/touch-deck) for a newer version.</summary>
    public static class UpdateChecker
    {
        public sealed record Result(bool Newer, string Latest, string Url, string Message, string DownloadUrl = "", string Sha256 = "", long Size = 0);

        public static Result? LastResult { get; private set; }
        public static DateTime LastChecked { get; private set; }

        public static Version Current => typeof(UpdateChecker).Assembly.GetName().Version ?? new Version(0, 0, 0);

        public static async Task<Result> CheckAsync(string repo)
        {
            var r = await CheckCore(repo);
            LastResult = r; LastChecked = DateTime.Now;
            return r;
        }

        static async Task<Result> CheckCore(string repo)
        {
            repo = repo.Trim().Trim('/');
            if (repo.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) repo = repo[19..];
            if (repo.Split('/').Length != 2) return new(false, "", "", "Use the form owner/repo");
            try
            {
                using var resp = await Net.Http.GetAsync($"https://api.github.com/repos/{repo}/releases/latest");
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                    return new(false, "", $"https://github.com/{repo}/releases", $"No releases published on {repo} yet ({Current.ToString(3)} installed)");
                resp.EnsureSuccessStatusCode();
                var j = JsonNode.Parse(await resp.Content.ReadAsStringAsync());
                var tag = j?["tag_name"]?.GetValue<string>() ?? "";
                var url = j?["html_url"]?.GetValue<string>() ?? $"https://github.com/{repo}/releases";
                if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return new(false, tag, url, $"Latest release is \"{tag}\"");
                var cur = Current;
                bool newer = latest > new Version(cur.Major, cur.Minor, Math.Max(0, cur.Build));
                // The exe attached to the release, plus GitHub's SHA-256 digest of it when provided.
                string dl = "", sha = ""; long size = 0;
                if (j?["assets"] is JsonArray assets)
                    foreach (var a in assets)
                        if (string.Equals(a?["name"]?.GetValue<string>(), "TouchDeck.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            dl = a!["browser_download_url"]?.GetValue<string>() ?? "";
                            size = a["size"]?.GetValue<long>() ?? 0;
                            var d = a["digest"]?.GetValue<string>() ?? "";
                            if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = d[7..];
                        }
                return new(newer, tag, url, newer ? $"Update available: {tag} (you have {cur.ToString(3)})" : $"You're up to date ({cur.ToString(3)})", dl, sha, size);
            }
            catch (Exception ex) { return new(false, "", "", "Couldn't check: " + ex.Message); }
        }
    }
}
