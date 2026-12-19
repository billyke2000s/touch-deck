using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using TouchDeck.Core;
using TouchDeck.Services;
using TouchDeck.UI;

namespace TouchDeck
{
    /// <summary>Holds the app's shared state and services.</summary>
    public static class AppHost
    {
        public static AppConfig Config { get; set; } = new();
        public static ObsClient Obs { get; } = new();
        public static MediaService Media { get; } = new();
        public static StatsService Stats { get; private set; } = null!;
        public static AudioService Audio { get; private set; } = null!;
        public static FpsService Fps { get; } = new();
        public static GameWatcher Games { get; } = new();
        public static SceneDirector Scenes { get; private set; } = null!;
        public static TwitchClient Twitch { get; } = new();
        public static RemoteServer Remote { get; } = new();
        public static ActionRunner Runner { get; private set; } = null!;
        public static DeckWindow? Deck { get; private set; }
        public static EditorWindow? Editor { get; private set; }

        static DispatcherTimer? _saveTimer, _rebuildTimer;
        static bool _recoveringDeck;

        /// <summary>Repair the HID touch devices first, then recreate the deck even if Windows declines repair.</summary>
        public static async System.Threading.Tasks.Task<string> RestartDeckAndTouchscreensAsync()
        {
            if (_recoveringDeck) return "Deck recovery is already running.";
            _recoveringDeck = true;
            try
            {
                var result = await TouchscreenRecovery.RestartAsync();
                RecreateDeck();
                return result + " Deck screen re-detected.";
            }
            finally { _recoveringDeck = false; }
        }

        public static void Init(AppConfig cfg)
        {
            Config = cfg;
            Stats = new StatsService();
            Audio = new AudioService();
            Runner = new ActionRunner(Obs, Media);
            Scenes = new SceneDirector(Obs, Games);
            Scenes.Message += m => Deck?.Toast(m);
            Obs.Notice += m => Deck?.Toast(m);
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
            // typing in the editor changes the config on every key press; rebuild the deck once typing pauses
            _rebuildTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _rebuildTimer.Tick += (_, _) => { _rebuildTimer.Stop(); Deck?.Rebuild(); };
            ApplyObsSettings();
        }

        /// <summary>Call after editing Config. Saves shortly after and refreshes the deck.</summary>
        public static void ConfigChanged(bool recreateDeck = false)
        {
            Config.Normalize();
            _saveTimer?.Stop();
            _saveTimer?.Start();
            if (recreateDeck) { _rebuildTimer?.Stop(); RecreateDeck(); }
            else { _rebuildTimer?.Stop(); _rebuildTimer?.Start(); }
        }

        /// <summary>Save soon without rebuilding the deck (e.g. a toggle key changed state).</summary>
        public static void ScheduleSave()
        {
            _saveTimer?.Stop();
            _saveTimer?.Start();
        }

        public static void SaveNow()
        {
            try { ConfigStore.Save(Config); }
            catch (Exception ex) { Log(ex); Deck?.Toast("Couldn't save settings: " + ex.Message); }
        }

        public static void ApplyObsSettings()
        {
            if (Config.ObsEnabled) Obs.Start(Config.ObsHost, Config.ObsPort, Config.ObsPassword);
            else Obs.Stop();
        }

        /// <summary>Close and reopen the deck window (needed when the target monitor or preview mode changes).</summary>
        public static void RecreateDeck()
        {
            var old = Deck;
            Deck = null;
            try { old?.Close(); } catch { }
            Deck = new DeckWindow();
            Deck.Show();
        }

        public static void OpenEditor(int? page = null, int? row = null, int? col = null, bool settings = false)
        {
            if (Editor == null || !Editor.IsLoaded)
            {
                Editor = new EditorWindow();
                Editor.Closed += (_, _) => Editor = null;
                Editor.Show();
            }
            if (Editor.WindowState == WindowState.Minimized) Editor.WindowState = WindowState.Normal;
            Editor.Activate();
            if (page.HasValue && row.HasValue && col.HasValue) Editor.SelectButton(page.Value, row.Value, col.Value);
            if (settings) Editor.ShowSettingsTab();
        }

        /// <summary>
        /// Press a key: handles toggle and cycle keys, then runs the action. Returns true if the key's look
        /// changed (toggle/cycle state), so callers can redraw it. Used by the deck and the phone remote.
        /// </summary>
        public static bool PressItem(ButtonConfig b)
        {
            if (b.Action == ActionType.None && b.Tile != TileKind.NowPlaying && !b.IsToggle) return false;
            ClickSound.Play(Config);
            if (b.Action == ActionType.Cycle)
            {
                if (b.States.Count == 0) return false;
                b.StateIndex = (b.StateIndex + 1) % b.States.Count;
                _ = MacroRunner.RunAsync(b.States[b.StateIndex].Script, Runner);
                ScheduleSave();
                return true;
            }
            if (b.IsToggle)
            {
                if (b.ToggleOn && !string.IsNullOrWhiteSpace(b.OffScript)) _ = MacroRunner.RunAsync(b.OffScript, Runner);
                else _ = Runner.RunAsync(b);
                b.ToggleOn = !b.ToggleOn;
                ScheduleSave();
                return true;
            }
            _ = Runner.RunAsync(b);
            return false;
        }

        /// <summary>Names of OBS inputs used by mute buttons, so their state can be shown.</summary>
        public static string[] MuteInputsInUse() => Config.Pages.SelectMany(p => p.Buttons)
            .Where(b => b.Action == ActionType.ObsToggleMute && !string.IsNullOrWhiteSpace(b.Value))
            .Select(b => b.Value).Distinct().ToArray();

        public static void Log(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(ConfigStore.Folder);
                File.AppendAllText(Path.Combine(ConfigStore.Folder, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
            }
            catch { }
        }
    }
}
