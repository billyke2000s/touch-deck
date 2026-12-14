using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using TouchDeck.Core;

namespace TouchDeck.Services
{
    /// <summary>
    /// Runs a macro script: one step per line. Lines starting with # are comments.
    ///   key Ctrl+Shift+M        press a hotkey
    ///   type some text          type text
    ///   wait 500                pause (milliseconds)
    ///   launch C:\path\app.exe [args]
    ///   url https://example.com
    ///   media playpause | next | previous | stop | volumeup | volumedown | mute
    ///   volume 40               set PC volume to 40 %
    ///   mic mute | mic unmute | mic toggle   (Windows-wide microphone mute)
    ///   obs.scene Gaming | obs.stream | obs.record | obs.mute Mic/Aux
    ///   role BRB                show the active scene set's BRB scene · set Christmas   make a set active
    ///   page next | page prev | page 3 | folder 4 | back
    ///   screensaver
    /// </summary>
    public static class MacroRunner
    {
        public static readonly string Help =
            "One step per line. Put  if live:  /  if not live:  in front to make a step conditional\n" +
            "(conditions: live, recording, muted, obs, game, game Apex, set Christmas, scene BRB).\n" +
            "key Ctrl+Shift+M · type hello · wait 500 · launch C:\\path\\app.exe · url https://…\n" +
            "media playpause|next|previous|stop|volumeup|volumedown|mute · volume 40 · mic mute|unmute|toggle\n" +
            "obs.scene Gaming · role BRB · set Christmas · obs.stream · obs.record · obs.mute Mic/Aux\n" +
            "page next|prev|3 · folder 4 · back · screensaver · # comment\n" +
            "powershell <command> · cmd <command>  (runs hidden)";

        public static async Task RunAsync(string script, ActionRunner runner)
        {
            if (string.IsNullOrWhiteSpace(script)) return;
            int lineNo = 0;
            foreach (var raw in script.Replace("\r", "").Split('\n'))
            {
                lineNo++;
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                // conditions:  if live: obs.scene BRB   /   if not game: media playpause
                bool skip = false;
                while (line.StartsWith("if ", StringComparison.OrdinalIgnoreCase))
                {
                    int colon = line.IndexOf(':');
                    if (colon < 0) break;
                    var cond = line[3..colon].Trim();
                    line = line[(colon + 1)..].Trim();
                    bool negate = cond.StartsWith("not ", StringComparison.OrdinalIgnoreCase) || cond.StartsWith("!");
                    if (negate) cond = cond.StartsWith("!") ? cond[1..].Trim() : cond[4..].Trim();
                    if (Check(cond) == negate) skip = true;
                }
                if (skip || line.Length == 0) continue;
                int sp = line.IndexOf(' ');
                string cmd = (sp < 0 ? line : line[..sp]).ToLowerInvariant();
                string arg = sp < 0 ? "" : line[(sp + 1)..].Trim();
                ButtonConfig? step = null;
                switch (cmd)
                {
                    case "key": step = new() { Action = ActionType.Hotkey, Value = arg }; break;
                    case "type": step = new() { Action = ActionType.TypeText, Value = arg }; break;
                    case "wait":
                        if (int.TryParse(arg, out var ms)) await Task.Delay(Math.Clamp(ms, 0, 60000));
                        continue;
                    case "launch":
                        {
                            string path = arg, args = "";
                            if (arg.StartsWith('"'))
                            {
                                int end = arg.IndexOf('"', 1);
                                if (end > 0) { path = arg[1..end]; args = arg[(end + 1)..].Trim(); }
                            }
                            else if (!File.Exists(arg))
                            {
                                int s2 = arg.IndexOf(' ');
                                if (s2 > 0) { path = arg[..s2]; args = arg[(s2 + 1)..]; }
                            }
                            step = new() { Action = ActionType.Launch, Value = path, Args = args };
                            break;
                        }
                    case "url": step = new() { Action = ActionType.OpenUrl, Value = arg }; break;
                    case "powershell":
                    case "cmd":
                        RunHidden(cmd == "cmd" ? "cmd.exe" : "powershell.exe",
                            cmd == "cmd" ? "/c " + arg : "-NoProfile -ExecutionPolicy Bypass -Command " + Quote(arg));
                        continue;
                    case "media":
                        if (Enum.TryParse<MediaCommand>(arg, true, out var mc)) step = new() { Action = ActionType.Media, Media = mc };
                        break;
                    case "mic":
                        // mic mute | mic unmute | mic toggle  (mutes it in Windows for every app)
                        var audio = AppHost.Audio;
                        audio.MicMuted = arg.ToLowerInvariant() switch { "mute" or "off" => true, "unmute" or "on" => false, _ => !audio.MicMuted };
                        continue;
                    case "volume":
                        if (double.TryParse(arg.TrimEnd('%'), out var vol)) AppHost.Audio.MasterVolume = (float)Math.Clamp(vol / 100, 0, 1);
                        continue;
                    case "obs.scene": step = new() { Action = ActionType.ObsScene, Value = arg }; break;
                    case "role": step = new() { Action = ActionType.SceneRole, Value = arg }; break;
                    case "set": step = new() { Action = ActionType.SceneSet, Value = arg }; break;
                    case "obs.stream": step = new() { Action = ActionType.ObsToggleStream }; break;
                    case "obs.record": step = new() { Action = ActionType.ObsToggleRecord }; break;
                    case "obs.mute": step = new() { Action = ActionType.ObsToggleMute, Value = arg }; break;
                    case "page":
                        if (arg.Equals("next", StringComparison.OrdinalIgnoreCase)) step = new() { Action = ActionType.PageNext };
                        else if (arg.StartsWith("prev", StringComparison.OrdinalIgnoreCase)) step = new() { Action = ActionType.PagePrevious };
                        else if (int.TryParse(arg, out var pg)) step = new() { Action = ActionType.PageGoTo, TargetPage = pg - 1 };
                        break;
                    case "folder":
                        if (int.TryParse(arg, out var fd)) step = new() { Action = ActionType.OpenFolder, TargetPage = fd - 1 };
                        break;
                    case "back": step = new() { Action = ActionType.Back }; break;
                    case "screensaver": step = new() { Action = ActionType.ShowAmbient }; break;
                }
                if (step == null) { runner.Report($"Macro line {lineNo}: don't understand \"{line}\""); continue; }
                await runner.RunAsync(step);
            }
        }

        /// <summary>Evaluate a macro condition.</summary>
        public static bool Check(string cond)
        {
            var obs = AppHost.Obs;
            var parts = cond.Split(' ', 2, StringSplitOptions.TrimEntries);
            string what = parts[0].ToLowerInvariant(), arg = parts.Length > 1 ? parts[1] : "";
            return what switch
            {
                "live" or "streaming" => obs.Connected && obs.Streaming,
                "recording" => obs.Connected && obs.Recording,
                "muted" => AppHost.Audio.MicMuted,
                "obs" => obs.Connected,
                "game" => arg.Length == 0 ? AppHost.Games.Current != null
                          : AppHost.Games.Current?.Name.Contains(arg, StringComparison.OrdinalIgnoreCase) == true
                            || (SceneLogic.SetForGame(AppHost.Config, AppHost.Games.Current ?? new GameInfo("", 0, ""))?.Name.Equals(arg, StringComparison.OrdinalIgnoreCase) ?? false),
                "set" => AppHost.Config.ActiveSceneSet.Equals(arg, StringComparison.OrdinalIgnoreCase),
                "scene" => obs.CurrentScene.Equals(arg, StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
        }

        static string Quote(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";

        static void RunHidden(string exe, string args)
        {
            try
            {
                Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
            }
            catch (Exception ex) { AppHost.Log(ex); }
        }
    }

    /// <summary>Optional click sound when a key is pressed.</summary>
    public static class ClickSound
    {
        static byte[]? _click;
        static double _clickVolume = -1;
        static System.Windows.Media.MediaPlayer? _player;
        static string _playerFile = "";

        public static void Play(AppConfig cfg)
        {
            try
            {
                switch (cfg.PressSound)
                {
                    case PressSound.Click:
                        if (_click == null || Math.Abs(_clickVolume - cfg.PressVolume) > 0.01) { _click = MakeClick(cfg.PressVolume); _clickVolume = cfg.PressVolume; }
                        new SoundPlayer(new MemoryStream(_click)).Play();
                        break;
                    case PressSound.Custom when File.Exists(cfg.PressSoundFile):
                        if (_player == null || _playerFile != cfg.PressSoundFile)
                        {
                            _player = new System.Windows.Media.MediaPlayer();
                            _player.Open(new Uri(cfg.PressSoundFile));
                            _playerFile = cfg.PressSoundFile;
                        }
                        _player.Volume = cfg.PressVolume;
                        _player.Position = TimeSpan.Zero;
                        _player.Play();
                        break;
                }
            }
            catch { }
        }

        /// <summary>A short synthesized "tick" as a WAV file in memory.</summary>
        static byte[] MakeClick(double volume)
        {
            const int rate = 44100;
            int n = rate * 28 / 1000;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write("RIFF"u8.ToArray()); w.Write(36 + n * 2); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(n * 2);
            var rng = new Random(7);
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double env = Math.Exp(-t * 260);
                double s = (Math.Sin(2 * Math.PI * 1900 * t) * 0.7 + (rng.NextDouble() * 2 - 1) * 0.3) * env;
                w.Write((short)(Math.Clamp(s * volume, -1, 1) * 30000));
            }
            w.Flush();
            return ms.ToArray();
        }

        public static void Beep()
        {
            try { SystemSounds.Exclamation.Play(); } catch { }
        }
    }

    /// <summary>Reports which program is in front (for per-game pages).</summary>
    public sealed class ForegroundWatcher
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(700) };
        readonly Dictionary<uint, string> _names = new();
        string _current = "";

        public event Action<string>? Changed;
        public string Current => _current;

        public ForegroundWatcher()
        {
            _timer.Tick += (_, _) => Poll();
        }

        public void Start() => _timer.Start();
        public void Stop() => _timer.Stop();

        void Poll()
        {
            try
            {
                GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
                if (pid == 0 || pid == (uint)Environment.ProcessId) return; // our own windows don't count
                if (!_names.TryGetValue(pid, out var name))
                {
                    try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; } catch { name = ""; }
                    if (_names.Count > 300) _names.Clear();
                    _names[pid] = name;
                }
                if (name != _current) { _current = name; Changed?.Invoke(name); }
            }
            catch { }
        }

        /// <summary>Names of programs that currently have a visible window (for the editor's picker).</summary>
        public static List<string> RunningApps()
        {
            var list = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try { if (p.MainWindowHandle != IntPtr.Zero && p.Id != Environment.ProcessId) list.Add(p.ProcessName); } catch { }
                finally { p.Dispose(); }
            }
            return new List<string>(list);
        }
    }
}
