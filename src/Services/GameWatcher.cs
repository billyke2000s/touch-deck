using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using Microsoft.Win32;
using TouchDeck.Core;

namespace TouchDeck.Services
{
    /// <summary>
    /// Notices games starting and closing:
    ///  • Steam games: reads Steam's own "running game" status from the registry
    ///    (HKCU\Software\Valve\Steam → RunningAppID), the same status that shows "Running" in your library.
    ///  • Other games: looks for the program names you linked to a scene set.
    /// </summary>
    public sealed class GameWatcher
    {
        readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
        GameInfo? _steamGame;
        readonly Dictionary<string, GameInfo> _exeGames = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<int, (string Name, string InstallDir)>? _library;
        DateTime _libraryLoaded;
        bool _first = true;

        public event Action<GameInfo>? Started, Stopped;

        /// <summary>Most recently started game that's still running.</summary>
        public GameInfo? Current { get; private set; }

        public void Start() { _timer.Tick += (_, _) => Poll(); _timer.Start(); Poll(); }
        public void Stop() => _timer.Stop();

        void Poll()
        {
            try { PollSteam(); } catch { }
            try { PollExes(); } catch { }
            _first = false;
        }

        void PollSteam()
        {
            int id = 0;
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                if (k?.GetValue("RunningAppID") is int v) id = v;

            if (id > 0 && _steamGame?.SteamAppId == id) return;
            if (id <= 0)
            {
                if (_steamGame != null) { var g = _steamGame; _steamGame = null; Fire(false, g); }
                return;
            }
            if (_steamGame != null) { var old = _steamGame; _steamGame = null; Fire(false, old); }

            var (name, installDir) = LookupGame(id);
            // Steam can leave a stale "running" flag after a crash: when TouchDeck starts, only trust it if
            // a process is actually running from the game's folder.
            if (_first && installDir.Length > 0 && !AnyProcessIn(installDir)) return;
            _steamGame = new GameInfo(name, id, "");
            Fire(true, _steamGame);
        }

        void PollExes()
        {
            var wanted = AppHost.Config.SceneSets.SelectMany(s => SceneLogic.SplitApps(s.Apps)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var exe in wanted)
            {
                bool running;
                try { var ps = Process.GetProcessesByName(exe); running = ps.Length > 0; foreach (var p in ps) p.Dispose(); } catch { running = false; }
                if (running && !_exeGames.ContainsKey(exe)) { var g = new GameInfo(exe, 0, exe); _exeGames[exe] = g; Fire(true, g); }
                else if (!running && _exeGames.Remove(exe, out var gone)) Fire(false, gone);
            }
            foreach (var stale in _exeGames.Keys.Where(k => !wanted.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList())
                _exeGames.Remove(stale);
        }

        void Fire(bool started, GameInfo g)
        {
            if (started) Current = g;
            else if (Current == g) Current = _steamGame ?? _exeGames.Values.LastOrDefault();
            try { (started ? Started : Stopped)?.Invoke(g); } catch (Exception ex) { AppHost.Log(ex); }
        }

        (string Name, string InstallDir) LookupGame(int id)
        {
            var lib = Library();
            if (lib.TryGetValue(id, out var info)) return info;
            if ((DateTime.Now - _libraryLoaded).TotalSeconds > 10) { _library = null; lib = Library(); if (lib.TryGetValue(id, out info)) return info; }
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey($@"Software\Valve\Steam\Apps\{id}");
                if (k?.GetValue("Name") is string n && n.Length > 0) return (n, "");
            }
            catch { }
            return ($"Steam game {id}", "");
        }

        static bool AnyProcessIn(string dir)
        {
            foreach (var p in Process.GetProcesses())
            {
                try { if (p.MainModule?.FileName?.StartsWith(dir, StringComparison.OrdinalIgnoreCase) == true) return true; }
                catch { }
                finally { p.Dispose(); }
            }
            return false;
        }

        /// <summary>Installed Steam games (app id → name, install folder), read from Steam's library files.</summary>
        public Dictionary<int, (string Name, string InstallDir)> Library()
        {
            if (_library != null) return _library;
            _library = LoadLibrary();
            _libraryLoaded = DateTime.Now;
            return _library;
        }

        public static Dictionary<int, (string Name, string InstallDir)> LoadLibrary()
        {
            var result = new Dictionary<int, (string, string)>();
            string? steam = null;
            try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"); steam = (k?.GetValue("SteamPath") as string)?.Replace('/', '\\'); } catch { }
            if (string.IsNullOrEmpty(steam) || !Directory.Exists(steam)) return result;
            var libs = new List<string> { steam };
            try
            {
                var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf)) libs.AddRange(SteamFiles.ParseLibraryFolders(File.ReadAllText(vdf)));
            }
            catch { }
            foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var apps = Path.Combine(lib, "steamapps");
                    if (!Directory.Exists(apps)) continue;
                    foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                    {
                        var m = SteamFiles.ParseManifest(File.ReadAllText(acf));
                        if (m == null || SteamFiles.IsTool(m.Value.AppId, m.Value.Name)) continue;
                        result[m.Value.AppId] = (m.Value.Name, Path.Combine(apps, "common", m.Value.InstallDir));
                    }
                }
                catch { }
            }
            return result;
        }
    }
}
