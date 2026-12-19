using System;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace TouchDeck.Services
{
    /// <summary>Checks a GitHub repo's latest release (e.g. billyke2000s/touch-deck) for a newer version.</summary>
    public static class UpdateChecker
    {
        public sealed record Result(bool Newer, string Latest, string Url, string Message);

        public static Version Current => typeof(UpdateChecker).Assembly.GetName().Version ?? new Version(0, 0, 0);

        public static async Task<Result> CheckAsync(string repo)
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
                return new(newer, tag, url, newer ? $"Update available: {tag} (you have {cur.ToString(3)})" : $"You're up to date ({cur.ToString(3)})");
            }
            catch (Exception ex) { return new(false, "", "", "Couldn't check: " + ex.Message); }
        }
    }
}
