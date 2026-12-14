using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TouchDeck.Core
{
    /// <summary>
    /// A scene set: which OBS scene plays each role (Gameplay, BRB, …) for one game or theme.
    /// Everything here is assigned by hand in the Scenes tab.
    /// </summary>
    public sealed class SceneSet
    {
        public string Name { get; set; } = "Default";
        /// <summary>role → OBS scene name. Missing / empty = use the default set's scene for that role.</summary>
        public Dictionary<string, string> Scenes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>OBS transition to use while this set is active ("" = leave OBS as it is).</summary>
        public string Transition { get; set; } = "";
        /// <summary>Steam game names that activate this set (as shown in your Steam library).</summary>
        public List<string> SteamGames { get; set; } = new();
        /// <summary>Non-Steam games: program names, comma separated (e.g. "FortniteClient-Win64-Shipping").</summary>
        public string Apps { get; set; } = "";
        /// <summary>Twitch stream title while this set is active ("" = don't change).</summary>
        public string TwitchTitle { get; set; } = "";
        /// <summary>Twitch category while this set is active ("" = the game's name, or don't change for non-game sets).</summary>
        public string TwitchCategory { get; set; } = "";
    }

    /// <summary>A game that started or stopped.</summary>
    public sealed record GameInfo(string Name, int SteamAppId, string Exe)
    {
        public bool IsSteam => SteamAppId > 0;
    }

    /// <summary>What the scene director should do in response to an event. Pure data so it can be tested.</summary>
    public sealed record SceneDecision(string? ActivateSet, string? SwitchToScene, string Reason);

    /// <summary>The rules, kept free of OBS/Windows code so they can be unit-tested.</summary>
    public static class SceneLogic
    {
        public static readonly string[] DefaultRoles = { "Gameplay", "Starting Soon", "BRB", "Ending", "Just Chatting" };

        /// <summary>Roles that mean "I'm away / not playing right now" — a game starting won't interrupt these.</summary>
        public static readonly string[] BreakRoles = { "Starting Soon", "BRB", "Ending" };

        public static SceneSet? DefaultSet(AppConfig cfg) =>
            cfg.SceneSets.FirstOrDefault(s => s.Name.Equals(cfg.DefaultSceneSet, StringComparison.OrdinalIgnoreCase)) ?? cfg.SceneSets.FirstOrDefault();

        public static SceneSet? FindSet(AppConfig cfg, string? name) =>
            name == null ? null : cfg.SceneSets.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The OBS scene for a role in a set, falling back to the default set.</summary>
        public static string? SceneFor(AppConfig cfg, string? setName, string role)
        {
            var set = FindSet(cfg, setName) ?? DefaultSet(cfg);
            if (set != null && set.Scenes.TryGetValue(role, out var s) && !string.IsNullOrWhiteSpace(s)) return s;
            var def = DefaultSet(cfg);
            if (def != null && def.Scenes.TryGetValue(role, out var d) && !string.IsNullOrWhiteSpace(d)) return d;
            return null;
        }

        /// <summary>Which role a scene plays in any set (first match), or null.</summary>
        public static string? RoleOf(AppConfig cfg, string? scene)
        {
            if (string.IsNullOrEmpty(scene)) return null;
            foreach (var set in cfg.SceneSets)
                foreach (var kv in set.Scenes)
                    if (string.Equals(kv.Value, scene, StringComparison.Ordinal)) return kv.Key;
            return null;
        }

        /// <summary>The set linked to a game (Steam name or program name), or null.</summary>
        public static SceneSet? SetForGame(AppConfig cfg, GameInfo game)
        {
            foreach (var set in cfg.SceneSets)
            {
                if (game.IsSteam && set.SteamGames.Any(g => g.Equals(game.Name, StringComparison.OrdinalIgnoreCase))) return set;
                if (SplitApps(set.Apps).Any(a => (!string.IsNullOrEmpty(game.Exe) && a.Equals(StripExe(game.Exe), StringComparison.OrdinalIgnoreCase))
                                                 || a.Equals(game.Name, StringComparison.OrdinalIgnoreCase))) return set;
            }
            return null;
        }

        public static IEnumerable<string> SplitApps(string apps) =>
            (apps ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(StripExe);

        public static string StripExe(string s) => s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;

        /// <summary>Decide what to do when a game starts.</summary>
        public static SceneDecision OnGameStarted(AppConfig cfg, GameInfo game, string currentScene, bool liveOrRecording)
        {
            var set = SetForGame(cfg, game);
            if (set == null) return new(null, null, $"{game.Name}: no scene set linked");
            if (!cfg.AutoSceneSwitch) return new(set.Name, null, $"{game.Name}: set {set.Name} (auto scene switch is off)");
            if (cfg.AutoSwitchOnlyWhenLive && !liveOrRecording) return new(set.Name, null, $"{game.Name}: set {set.Name} (not live, scene unchanged)");
            var role = RoleOf(cfg, currentScene);
            if (cfg.ProtectBreakScenes && role != null && BreakRoles.Contains(role, StringComparer.OrdinalIgnoreCase))
                return new(set.Name, null, $"{game.Name}: set {set.Name} (you're on {role}, not interrupting)");
            var scene = SceneFor(cfg, set.Name, "Gameplay");
            return new(set.Name, scene, scene == null ? $"{game.Name}: set {set.Name} has no Gameplay scene" : $"{game.Name} started → {scene}");
        }

        /// <summary>Decide what to do when the game that activated a set closes.</summary>
        public static SceneDecision OnGameStopped(AppConfig cfg, GameInfo game, string currentScene, bool liveOrRecording)
        {
            var set = SetForGame(cfg, game);
            var def = DefaultSet(cfg);
            if (set == null) return new(null, null, $"{game.Name} closed");
            string? target = null;
            if (cfg.AutoSceneSwitch && !string.IsNullOrWhiteSpace(cfg.OnGameCloseRole) && (!cfg.AutoSwitchOnlyWhenLive || liveOrRecording))
            {
                var role = RoleOf(cfg, currentScene);
                bool onBreak = cfg.ProtectBreakScenes && role != null && BreakRoles.Contains(role, StringComparer.OrdinalIgnoreCase);
                if (!onBreak) target = SceneFor(cfg, def?.Name, cfg.OnGameCloseRole);
            }
            return new(def?.Name, target, target == null ? $"{game.Name} closed → back to {def?.Name}" : $"{game.Name} closed → {target}");
        }

        /// <summary>
        /// Optional helper behind the "Fill empty from names" button (never runs by itself):
        /// for each empty role, find a scene whose name mentions the set name and a role word.
        /// </summary>
        public static Dictionary<string, string> SuggestScenes(SceneSet set, IEnumerable<string> obsScenes, bool isDefaultSet)
        {
            var words = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["Gameplay"] = new[] { "gameplay", "in game", "ingame", "game", "playing" },
                ["Starting Soon"] = new[] { "starting", "intro", "soon" },
                ["BRB"] = new[] { "brb", "be right back", "break", "afk" },
                ["Ending"] = new[] { "ending", "outro", "end" },
                ["Just Chatting"] = new[] { "just chatting", "chatting" },
            };
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var scenes = obsScenes.ToList();
            string setWord = Normalize(set.Name);
            foreach (var (role, keys) in words)
            {
                if (set.Scenes.TryGetValue(role, out var existing) && !string.IsNullOrWhiteSpace(existing)) continue;
                var match = scenes.FirstOrDefault(sc =>
                {
                    var n = Normalize(sc);
                    bool mentionsSet = isDefaultSet || (setWord.Length > 0 && Regex.IsMatch(n, $@"\b{Regex.Escape(setWord)}\b"));
                    return mentionsSet && keys.Any(k => Regex.IsMatch(n, $@"\b{Regex.Escape(k)}\b"));
                });
                if (match != null) result[role] = match;
            }
            return result;
        }

        static string Normalize(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9 ]+", " ").Trim();
    }

    /// <summary>Reads Steam's library files (libraryfolders.vdf, appmanifest_*.acf).</summary>
    public static class SteamFiles
    {
        public static List<string> ParseLibraryFolders(string vdf) =>
            Regex.Matches(vdf, "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"").Select(m => m.Groups[1].Value.Replace("\\\\", "\\")).ToList();

        public static (int AppId, string Name, string InstallDir)? ParseManifest(string acf)
        {
            string? Get(string key) { var m = Regex.Match(acf, $"\"{key}\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : null; }
            if (!int.TryParse(Get("appid"), out var id)) return null;
            return (id, Get("name") ?? $"App {id}", Get("installdir") ?? "");
        }

        /// <summary>Tools and redistributables that aren't games.</summary>
        public static bool IsTool(int appId, string name) =>
            appId is 228980 or 1070560 or 1391110 or 1628350 or 250820 ||
            name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase) || name.Contains("Soundtrack", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase);
    }
}
