using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TouchDeck.Core
{
    public enum ActionType
    {
        None,
        Hotkey,      // send a key combo to whatever window has focus (your game)
        TypeText,    // type a piece of text
        Launch,      // start a program / file
        OpenUrl,     // open a web link
        Media,       // play/pause, next, volume...
        ObsScene,
        ObsToggleStream,
        ObsToggleRecord,
        ObsToggleMute,
        PageNext,
        PagePrevious,
        PageGoTo,
        ShowAmbient, // show the screensaver now
        Macro,       // several steps from a small script (see MacroRunner)
        OpenFolder,  // open a folder page (TargetPage)
        Back,        // leave a folder / go back to the previous page
        MicMute,     // mute/unmute the microphone in Windows (every app: Discord, OBS, games…)
        SceneRole,   // OBS: show the active scene set's scene for a role (Value = role, e.g. "BRB")
        SceneSet,    // OBS: make a scene set active (Value = set name)
        ObsSaveReplay,       // save the replay buffer ("clip that" locally)
        ObsToggleReplay,     // start/stop the replay buffer
        ObsToggleSource,     // show/hide a source (Value = source, Args = scene; empty = current scene)
        ObsToggleFilter,     // turn a filter on/off (Value = source, Args = filter name)
        ObsToggleVirtualCam,
        ObsToggleStudioMode,
        TwitchClip,          // create a Twitch clip
        TwitchMarker,        // add a stream marker (Value = description)
        TwitchAd,            // run an ad (Value = seconds)
        TwitchShoutout,      // shout out a channel (Value = name)
        TwitchChannel,       // set title (Value) and/or category (Args)
        Cycle,               // multi-state key: each press moves to the next state and runs its steps
        ClipBookmark,        // local timestamp log, no replay buffer
        ClipBookmarkScreenshot, // local timestamp log plus one OBS program-scene image
    }

    /// <summary>One state of a cycle key.</summary>
    public sealed class KeyState
    {
        public string Label { get; set; } = "";
        public string Icon { get; set; } = "";
        public string Color { get; set; } = "";
        /// <summary>Macro steps run when the key moves INTO this state.</summary>
        public string Script { get; set; } = "";
    }

    /// <summary>What a cell on the deck is. Keys are 1 widget type; the rest can span several cells.</summary>
    public enum WidgetType
    {
        Key, NowPlaying, Clock, Sensors, Graph, Mixer, Visualizer,
        ObsPreview, WebPanel, Webcam, Weather, Timer, Photos, Twitch, Minecraft, Proxmox,
        Scenes, MicMeter, StreamHealth, About, Chat,
    }

    public enum MediaCommand { PlayPause, Next, Previous, Stop, VolumeUp, VolumeDown, Mute }

    /// <summary>What the button face shows. Normal = icon + label; others are live tiles.</summary>
    public enum TileKind { Normal, Clock, Cpu, Gpu, Ram, NowPlaying }

    public enum AmbientStyle { Auto, Dashboard, NowPlaying, Clock, Visualizer, Sensors, Photos, Cycle }

    public enum BackgroundStyle { Glow, Solid, Image, Aurora }

    public enum PressSound { Off, Click, Custom }

    /// <summary>Protect the desktop cursor during native touch and mouse-emulating touch panel input.</summary>
    public enum PanelMouseMode { Auto, Off, On }

    public enum AnimationLevel { Full, Reduced, Off }

    public sealed class ButtonConfig
    {
        public int Row { get; set; }
        public int Col { get; set; }
        public string Label { get; set; } = "";
        /// <summary>"glyph:E768" (Segoe icon), a path to an image file, or plain text / emoji.</summary>
        public string Icon { get; set; } = "";
        public string Color { get; set; } = "#7C5CFF";
        public TileKind Tile { get; set; } = TileKind.Normal;
        public ActionType Action { get; set; } = ActionType.None;
        /// <summary>Hotkey: "Ctrl+Shift+F13". TypeText: the text. OpenUrl: the URL.
        /// ObsScene: scene name. ObsToggleMute: input name. Launch: program path.</summary>
        public string Value { get; set; } = "";
        /// <summary>Launch: command-line arguments.</summary>
        public string Args { get; set; } = "";
        public MediaCommand Media { get; set; } = MediaCommand.PlayPause;
        /// <summary>PageGoTo: zero-based page index.</summary>
        public int TargetPage { get; set; }

        /// <summary>Key (default) or a bigger widget.</summary>
        public WidgetType Widget { get; set; } = WidgetType.Key;
        public int RowSpan { get; set; } = 1;
        public int ColSpan { get; set; } = 1;
        /// <summary>Widget options (see WidgetSchemas). Secrets are stored DPAPI-encrypted with a "dpapi:" prefix.</summary>
        public Dictionary<string, string> Props { get; set; } = new();

        // ---- toggle keys ----
        public bool IsToggle { get; set; }
        /// <summary>Current toggle state (remembered between restarts).</summary>
        public bool ToggleOn { get; set; }
        public string OnLabel { get; set; } = "";
        public string OnIcon { get; set; } = "";
        public string OnColor { get; set; } = "";
        /// <summary>Macro script run when switching OFF. Empty = run the normal action again.</summary>
        public string OffScript { get; set; } = "";

        /// <summary>Swipe up/down on this key to change the PC volume.</summary>
        public bool SwipeVolume { get; set; }

        /// <summary>Macro run when you HOLD the key (about half a second). Empty = holding opens the editor.</summary>
        public string HoldScript { get; set; } = "";

        /// <summary>Cycle keys: the states and which one is showing.</summary>
        public List<KeyState> States { get; set; } = new();
        public int StateIndex { get; set; }

        public ButtonConfig Clone()
        {
            var c = (ButtonConfig)MemberwiseClone();
            c.Props = new Dictionary<string, string>(Props ?? new());
            c.States = (States ?? new()).Select(s => new KeyState { Label = s.Label, Icon = s.Icon, Color = s.Color, Script = s.Script }).ToList();
            return c;
        }

        public string Prop(string key, string fallback = "") =>
            Props != null && Props.TryGetValue(key, out var v) && v != null ? v : fallback;

        public int PropInt(string key, int fallback) => int.TryParse(Prop(key), out var v) ? v : fallback;
        public double PropDouble(string key, double fallback) =>
            double.TryParse(Prop(key), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
        public bool PropBool(string key, bool fallback) => bool.TryParse(Prop(key), out var v) ? v : fallback;

        [JsonIgnore]
        public bool IsEmpty => Widget == WidgetType.Key && Action == ActionType.None && Tile == TileKind.Normal
                               && string.IsNullOrWhiteSpace(Label) && string.IsNullOrWhiteSpace(Icon) && !SwipeVolume;

        [JsonIgnore]
        public bool IsWidget => Widget != WidgetType.Key;

        public bool Covers(int row, int col) =>
            row >= Row && row < Row + Math.Max(1, RowSpan) && col >= Col && col < Col + Math.Max(1, ColSpan);
    }

    public sealed class PageConfig
    {
        public string Name { get; set; } = "Page";
        /// <summary>Folder pages are hidden from swiping; open them with an "Open folder" key.</summary>
        public bool IsFolder { get; set; }
        /// <summary>Comma-separated program names (e.g. "FortniteClient-Win64-Shipping, cs2"). When one of them
        /// is the active window, the deck jumps to this page.</summary>
        public string AutoApps { get; set; } = "";
        public List<ButtonConfig> Buttons { get; set; } = new();

        /// <summary>The item whose top-left cell is (row, col).</summary>
        public ButtonConfig? Get(int row, int col) => Buttons.FirstOrDefault(b => b.Row == row && b.Col == col);

        /// <summary>The item covering (row, col), including multi-cell widgets.</summary>
        public ButtonConfig? ItemAt(int row, int col) => Buttons.FirstOrDefault(b => b.Covers(row, col));

        /// <summary>True if a rows×cols item anchored at (row, col) would overlap anything except <paramref name="self"/>.</summary>
        public bool Overlaps(int row, int col, int rows, int cols, ButtonConfig? self) =>
            Buttons.Any(b => b != self && b.Row < row + rows && row < b.Row + Math.Max(1, b.RowSpan)
                                         && b.Col < col + cols && col < b.Col + Math.Max(1, b.ColSpan));

        public void Set(ButtonConfig? button, int row, int col)
        {
            Buttons.RemoveAll(b => b.Row == row && b.Col == col);
            if (button == null || button.IsEmpty) return;
            button.Row = row;
            button.Col = col;
            Buttons.Add(button);
        }
    }

    public sealed class AppConfig
    {
        public int Version { get; set; } = 9;
        public int Rows { get; set; } = 3;
        public int Cols { get; set; } = 6;
        /// <summary>Windows device name of the touchscreen, e.g. \\.\DISPLAY2. Empty = auto-detect.</summary>
        public string MonitorDevice { get; set; } = "";
        /// <summary>Show the deck as a normal window on your main screen (for testing before the screen arrives).</summary>
        public bool PreviewWindow { get; set; } = false;
        public int IdleSeconds { get; set; } = 60;
        public AmbientStyle AmbientStyle { get; set; } = AmbientStyle.Auto;
        public AnimationLevel Animations { get; set; } = AnimationLevel.Full;
        /// <summary>0 = full brightness, 0.8 = very dim. Applied while the screensaver shows.</summary>
        public double AmbientDim { get; set; } = 0.0;
        public bool Clock24h { get; set; } = true;
        public bool StartWithWindows { get; set; } = true;
        public bool RecoverTouchscreensOnStartup { get; set; } = false;
        /// <summary>Red LIVE strip across the top of the deck (and screensaver) while OBS is streaming; grey REC while recording.</summary>
        public bool LiveStrip { get; set; } = true;
        /// <summary>Darken the deck between NightFrom and NightTo (hours, 0–23; may wrap past midnight).</summary>
        public bool NightDim { get; set; } = false;
        public int NightFrom { get; set; } = 23;
        public int NightTo { get; set; } = 7;
        /// <summary>0 = no dimming, 0.85 = very dark.</summary>
        public double NightLevel { get; set; } = 0.6;
        public bool LongPressToEdit { get; set; } = true;
        public string Accent { get; set; } = "#7C5CFF";

        public BackgroundStyle Background { get; set; } = BackgroundStyle.Glow;
        public string BackgroundColor { get; set; } = "#0B0C12";
        public string BackgroundImage { get; set; } = "";
        public double BackgroundDim { get; set; } = 0.4;

        public PressSound PressSound { get; set; } = PressSound.Off;
        public string PressSoundFile { get; set; } = "";
        public double PressVolume { get; set; } = 0.5;

        /// <summary>Jump to a page when its program is the active window (per-game pages).</summary>
        public bool AutoPages { get; set; } = true;
        public PanelMouseMode PanelMouse { get; set; } = PanelMouseMode.Auto;

        public int CycleSeconds { get; set; } = 20;
        public string PhotosFolder { get; set; } = "";
        public string WeatherCity { get; set; } = "";
        public bool Fahrenheit { get; set; } = false;

        public bool ObsEnabled { get; set; } = true;
        public string ObsHost { get; set; } = "localhost";
        public int ObsPort { get; set; } = 4455;
        /// <summary>OBS websocket password, encrypted with Windows DPAPI for the current user.</summary>
        public string ObsPasswordProtected { get; set; } = "";

        public List<PageConfig> Pages { get; set; } = new();

        // ---- scene sets (all assigned by hand in the Scenes tab) ----
        public List<SceneSet> SceneSets { get; set; } = new();
        public List<string> SceneRoles { get; set; } = new();
        public string DefaultSceneSet { get; set; } = "Default";
        /// <summary>The set currently in use (remembered between restarts).</summary>
        public string ActiveSceneSet { get; set; } = "Default";
        /// <summary>Switch OBS scenes when a linked game starts / closes.</summary>
        public bool AutoSceneSwitch { get; set; } = true;
        public bool AutoSwitchOnlyWhenLive { get; set; } = false;
        /// <summary>Don't interrupt Starting Soon / BRB / Ending when a game starts or closes.</summary>
        public bool ProtectBreakScenes { get; set; } = true;
        /// <summary>Role to switch to when the game closes ("" = stay on the current scene).</summary>
        public string OnGameCloseRole { get; set; } = "Just Chatting";
        /// <summary>When a Steam game with no set starts, create a scene + set for it in OBS.</summary>
        public bool CreateScenesForNewGames { get; set; } = false;
        /// <summary>Jump to a deck page whose "show when playing" list has the game.</summary>
        public bool GamePagesFromSteam { get; set; } = true;

        // ---- Twitch (sign in with your own free "Public" app Client ID) ----
        public string TwitchClientId { get; set; } = "";
        public string TwitchAccessProtected { get; set; } = "";
        public string TwitchRefreshProtected { get; set; } = "";
        public string TwitchUserId { get; set; } = "";
        public string TwitchLogin { get; set; } = "";
        public bool TwitchAlerts { get; set; } = true;
        /// <summary>Which alerts to show: follow, sub, cheer, raid (comma separated).</summary>
        public string TwitchAlertKinds { get; set; } = "follow,sub,cheer,raid";
        public bool TwitchAlertSound { get; set; } = true;
        /// <summary>When a game's scene set activates, update the stream title/category too.</summary>
        public bool TwitchAutoChannel { get; set; } = true;
        /// <summary>If a set has no category, use the game's name as the Twitch category.</summary>
        public bool TwitchCategoryFromGame { get; set; } = true;

        // ---- phone remote ----
        public bool RemoteEnabled { get; set; } = false;
        public int RemotePort { get; set; } = 8787;
        public string RemotePin { get; set; } = "";

        // ---- updates ----
        /// <summary>GitHub "owner/repo" to check for new releases ("" = don't check).</summary>
        public string UpdateRepo { get; set; } = "billyke2000s/touch-deck";
        public bool SetupDone { get; set; } = false;

        [JsonIgnore]
        public string ObsPassword
        {
            get
            {
                if (string.IsNullOrEmpty(ObsPasswordProtected)) return "";
                try
                {
                    var bytes = ProtectedData.Unprotect(Convert.FromBase64String(ObsPasswordProtected), null, DataProtectionScope.CurrentUser);
                    return Encoding.UTF8.GetString(bytes);
                }
                catch { return ""; }
            }
            set
            {
                ObsPasswordProtected = string.IsNullOrEmpty(value)
                    ? ""
                    : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
            }
        }

        public void Normalize()
        {
            Rows = Math.Clamp(Rows, 1, 8);
            Cols = Math.Clamp(Cols, 1, 10);
            IdleSeconds = Math.Clamp(IdleSeconds, 0, 3600);
            AmbientDim = Math.Clamp(AmbientDim, 0, 0.9);
            if (ObsPort <= 0 || ObsPort > 65535) ObsPort = 4455;
            CycleSeconds = Math.Clamp(CycleSeconds, 5, 600);
            BackgroundDim = Math.Clamp(BackgroundDim, 0, 0.95);
            PressVolume = Math.Clamp(PressVolume, 0, 1);
            NightFrom = Math.Clamp(NightFrom, 0, 23); NightTo = Math.Clamp(NightTo, 0, 23); NightLevel = Math.Clamp(NightLevel, 0, 0.85);
            Pages ??= new();
            if (Pages.Count == 0) Pages.AddRange(Defaults.CreatePages());
            if (Version < 2)
            {
                // v0.1 → v0.2: add the new widget showcase pages without touching the user's own pages
                foreach (var p in Defaults.CreatePages().Skip(2))
                    if (!Pages.Any(x => x.Name == p.Name)) Pages.Add(p);
                Version = 2;
            }
            SceneSets ??= new();
            SceneRoles ??= new();
            foreach (var r in SceneLogic.DefaultRoles) if (!SceneRoles.Contains(r, StringComparer.OrdinalIgnoreCase)) SceneRoles.Add(r);
            if (SceneSets.Count == 0) SceneSets.Add(new SceneSet { Name = "Default" });
            RemotePort = RemotePort is > 1024 and < 65536 ? RemotePort : 8787;
            if (string.IsNullOrEmpty(RemotePin)) RemotePin = Random.Shared.Next(100000, 1000000).ToString();
            foreach (var set in SceneSets)
            {
                set.Scenes = new Dictionary<string, string>(set.Scenes ?? new(), StringComparer.OrdinalIgnoreCase);
                set.SteamGames ??= new();
                set.Apps ??= "";
            }
            if (SceneLogic.FindSet(this, DefaultSceneSet) == null) DefaultSceneSet = SceneSets[0].Name;
            if (SceneLogic.FindSet(this, ActiveSceneSet) == null) ActiveSceneSet = DefaultSceneSet;
            if (Version < 3)
            {
                // v0.2 → v0.3: the default "Mute mic" keys were OBS-only; make them mute the mic everywhere
                foreach (var b in Pages.SelectMany(p => p.Buttons))
                    if (b.Action == ActionType.ObsToggleMute && b.Label == "Mute mic" && b.Value == "Mic/Aux")
                    {
                        b.Action = ActionType.MicMute;
                        b.Value = "";
                    }
                Version = 3;
            }
            if (Version < 4)
            {
                // v0.3 → v0.4: the default per-scene keys become role keys that follow the active scene set
                var map = new Dictionary<string, string> { ["Gaming"] = "Gameplay", ["BRB"] = "BRB", ["Starting Soon"] = "Starting Soon" };
                foreach (var b in Pages.SelectMany(p => p.Buttons))
                    if (b.Action == ActionType.ObsScene && map.TryGetValue(b.Value, out var role)
                        && (b.Label is "Gaming" or "BRB" or "Starting" or "Scene: Gaming" or "Scene: BRB"))
                    {
                        b.Action = ActionType.SceneRole;
                        b.Value = role;
                        if (b.Label == "Scene: Gaming") b.Label = "Gameplay";
                        if (b.Label == "Scene: BRB") b.Label = "BRB";
                        if (b.Label == "Gaming") b.Label = "Gameplay";
                    }
                if (!Pages.Any(x => x.Name == "Scenes")) Pages.Add(Defaults.CreatePages().First(x => x.Name == "Scenes"));
                Version = 4;
            }
            if (Version < 5)
            {
                // v0.4 → v0.5: add the "Live" page (stream health, mic meter, clip / marker / replay keys)
                if (!Pages.Any(x => x.Name == "Live")) Pages.Add(Defaults.CreatePages().First(x => x.Name == "Live"));
                Version = 5;
            }
            if (Version < 6)
            {
                // v0.5 → v0.6: the default "More" key on Main (swiping does that) becomes the About tile
                var mainPage = Pages.FirstOrDefault(x => x.Name == "Main");
                var more = mainPage?.Buttons.FirstOrDefault(b => b.Label == "More" && b.Action == ActionType.PageNext && b.Widget == WidgetType.Key);
                if (mainPage != null && more != null)
                {
                    mainPage.Buttons.Remove(more);
                    mainPage.Buttons.Add(new ButtonConfig { Row = more.Row, Col = more.Col, Label = "About", Color = more.Color, Action = ActionType.None, Widget = WidgetType.About });
                }
                Version = 6;
            }
            if (Version < 7)
            {
                // v0.6.4 → v0.6.5: OBS preview default went from 4 to 15 updates a second; lift tiles still on the old default
                foreach (var b in Pages.SelectMany(p => p.Buttons))
                    if (b.Widget == WidgetType.ObsPreview && b.Props != null && b.Props.TryGetValue("fps", out var f) && f == "4")
                        b.Props["fps"] = "15";
                Version = 7;
            }
            if (Version < 8)
            {
                // v0.6.5 → v0.6.6: the default Scenes page shows the scenes OBS reports (no matching needed)
                var sp = Pages.FirstOrDefault(x => x.Name == "Scenes");
                foreach (var b in sp?.Buttons ?? new())
                    if (b.Widget == WidgetType.Scenes && b.Props != null && b.Props.TryGetValue("mode", out var m) && m == "roles")
                        b.Props["mode"] = "all";
                Version = 8;
            }
            foreach (var p in Pages)
            {
                p.Buttons ??= new();
                p.Buttons.RemoveAll(b => b == null);
                foreach (var b in p.Buttons)
                {
                    b.Props ??= new();
                    b.States ??= new();
                    if (b.States.Count > 0) b.StateIndex = Math.Clamp(b.StateIndex, 0, b.States.Count - 1);
                    b.RowSpan = Math.Clamp(b.RowSpan, 1, 8);
                    b.ColSpan = Math.Clamp(b.ColSpan, 1, 10);
                }
            }
            if (Version < 9)
            {
                // Add to a free slot only; never overwrite a customised key or widget.
                if (!Pages.SelectMany(p => p.Buttons).Any(b => b.Action is ActionType.ClipBookmark or ActionType.ClipBookmarkScreenshot))
                {
                    var page = Pages.FirstOrDefault(p => p.Name == "Apps" && !p.IsFolder);
                    if (page != null)
                    {
                        for (int row = 0; row < Rows; row++)
                        {
                            int col = Enumerable.Range(0, Cols).FirstOrDefault(c => !page.Overlaps(row, c, 1, 1, null), -1);
                            if (col < 0) continue;
                            page.Buttons.Add(Defaults.ClipBookmarkButton(row, col));
                            break;
                        }
                    }
                }
                Version = 9;
            }
        }
    }

    public static class Defaults
    {
        static ButtonConfig B(int r, int c, string label, string icon, string color, ActionType a,
            string value = "", MediaCommand media = MediaCommand.PlayPause, TileKind tile = TileKind.Normal, int page = 0)
            => new() { Row = r, Col = c, Label = label, Icon = icon, Color = color, Action = a, Value = value, Media = media, Tile = tile, TargetPage = page };

        public static ButtonConfig ClipBookmarkButton(int row, int col) =>
            B(row, col, "Clip Bookmark", "glyph:E734", "#7C5CFF", ActionType.ClipBookmark);

        public static List<PageConfig> CreatePages()
        {
            const string purple = "#7C5CFF", cyan = "#00B4FF", pink = "#FF4F8B", green = "#2ED47A", amber = "#FFB020", slate = "#3A4256", red = "#FF3B4E";
            var main = new PageConfig
            {
                Name = "Main",
                Buttons =
                {
                    B(0,0,"Now playing","",purple,ActionType.Media, tile: TileKind.NowPlaying),
                    B(0,1,"Previous","glyph:E892",purple,ActionType.Media, media: MediaCommand.Previous),
                    B(0,2,"Play / Pause","glyph:E768",purple,ActionType.Media, media: MediaCommand.PlayPause),
                    B(0,3,"Next","glyph:E893",purple,ActionType.Media, media: MediaCommand.Next),
                    B(0,4,"Volume -","glyph:E993",cyan,ActionType.Media, media: MediaCommand.VolumeDown),
                    B(0,5,"Volume +","glyph:E995",cyan,ActionType.Media, media: MediaCommand.VolumeUp),

                    B(1,0,"Go live","glyph:E714",red,ActionType.ObsToggleStream),
                    B(1,1,"Record","glyph:E7C8",red,ActionType.ObsToggleRecord),
                    B(1,2,"Gameplay","glyph:E7FC",pink,ActionType.SceneRole,"Gameplay"),
                    B(1,3,"BRB","glyph:E823",pink,ActionType.SceneRole,"BRB"),
                    B(1,4,"Mute mic","glyph:E720",amber,ActionType.MicMute),
                    B(1,5,"Mute all","glyph:E74F",cyan,ActionType.Media, media: MediaCommand.Mute),

                    B(2,0,"Clock","",slate,ActionType.ShowAmbient, tile: TileKind.Clock),
                    B(2,1,"CPU","",slate,ActionType.None, tile: TileKind.Cpu),
                    B(2,2,"GPU","",slate,ActionType.None, tile: TileKind.Gpu),
                    B(2,3,"RAM","",slate,ActionType.None, tile: TileKind.Ram),
                    B(2,4,"Discord mute","glyph:E720",green,ActionType.Hotkey,"Ctrl+Shift+M"),
                    new ButtonConfig { Row = 2, Col = 5, Label = "About", Color = slate, Action = ActionType.None, Widget = WidgetType.About },
                }
            };
            var apps = new PageConfig
            {
                Name = "Apps",
                Buttons =
                {
                    B(0,0,"Task Manager","glyph:E9D9",slate,ActionType.Hotkey,"Ctrl+Shift+Escape"),
                    B(0,1,"Screenshot","glyph:E722",cyan,ActionType.Hotkey,"Win+Shift+S"),
                    B(0,2,"YouTube","glyph:E774",red,ActionType.OpenUrl,"https://www.youtube.com"),
                    B(0,3,"Explorer","glyph:E8B7",amber,ActionType.Launch,"explorer.exe"),
                    new ButtonConfig { Row = 0, Col = 4, Label = "Lock PC", Icon = "glyph:E72E", Color = slate, Action = ActionType.Launch, Value = "rundll32.exe", Args = "user32.dll,LockWorkStation" },
                    B(0,5,"Screensaver","glyph:E7F4",purple,ActionType.ShowAmbient),
                    ClipBookmarkButton(1,0),
                    B(2,0,"Back","glyph:E72B",slate,ActionType.PagePrevious),
                }
            };
            static ButtonConfig W(WidgetType w, int r, int c, int cs, int rs, params (string k, string v)[] props)
            {
                var b = new ButtonConfig { Widget = w, Row = r, Col = c, ColSpan = cs, RowSpan = rs, Color = "" };
                foreach (var (k, v) in props) b.Props[k] = v;
                return b;
            }
            var widgets = new PageConfig
            {
                Name = "Widgets",
                Buttons =
                {
                    W(WidgetType.NowPlaying, 0, 0, 2, 2),
                    W(WidgetType.Visualizer, 0, 2, 4, 1, ("style", "mirror")),
                    W(WidgetType.Mixer, 1, 2, 2, 2),
                    W(WidgetType.Sensors, 1, 4, 2, 1, ("items", "cpu,gpu,gputemp,ram")),
                    W(WidgetType.Clock, 2, 4, 2, 1),
                    W(WidgetType.Timer, 2, 0, 2, 1, ("mode", "stopwatch")),
                }
            };
            var stream = new PageConfig
            {
                Name = "Stream",
                Buttons =
                {
                    W(WidgetType.ObsPreview, 0, 0, 3, 2),
                    B(0,3,"Go live","glyph:E714",red,ActionType.ObsToggleStream),
                    B(0,4,"Record","glyph:E7C8",red,ActionType.ObsToggleRecord),
                    B(0,5,"Mute mic","glyph:E720",amber,ActionType.MicMute),
                    B(1,3,"Gameplay","glyph:E7FC",pink,ActionType.SceneRole,"Gameplay"),
                    B(1,4,"BRB","glyph:E823",pink,ActionType.SceneRole,"BRB"),
                    B(1,5,"Starting","glyph:E768",pink,ActionType.SceneRole,"Starting Soon"),
                    W(WidgetType.Timer, 2, 0, 3, 1, ("mode", "brb"), ("minutes", "5")),
                    W(WidgetType.Graph, 2, 3, 3, 1, ("metrics", "cpu,gpu,fps")),
                }
            };
            var scenes = new PageConfig
            {
                Name = "Scenes",
                Buttons =
                {
                    W(WidgetType.Scenes, 0, 0, 6, 2, ("mode", "all"), ("sets", "true")),
                    B(2,0,"Go live","glyph:E714",red,ActionType.ObsToggleStream),
                    B(2,1,"Record","glyph:E7C8",red,ActionType.ObsToggleRecord),
                    B(2,2,"Mute mic","glyph:E720",amber,ActionType.MicMute),
                    W(WidgetType.Timer, 2, 3, 3, 1, ("mode", "brb"), ("minutes", "5")),
                }
            };
            var volumeCycle = new ButtonConfig
            {
                Row = 2, Col = 5, Label = "Volume", Icon = "glyph:E767", Color = cyan, Action = ActionType.Cycle,
                States =
                {
                    new KeyState { Label = "Quiet", Icon = "glyph:E993", Color = "#00B4FF", Script = "volume 20" },
                    new KeyState { Label = "Normal", Icon = "glyph:E994", Color = "#2ED47A", Script = "volume 50" },
                    new KeyState { Label = "Loud", Icon = "glyph:E995", Color = "#FF3B4E", Script = "volume 85" },
                },
                StateIndex = 1,
            };
            var live = new PageConfig
            {
                Name = "Live",
                Buttons =
                {
                    W(WidgetType.StreamHealth, 0, 0, 2, 1),
                    W(WidgetType.MicMeter, 0, 2, 1, 2),
                    B(0,3,"Clip that","glyph:E714",purple,ActionType.TwitchClip),
                    B(0,4,"Marker","glyph:E734",purple,ActionType.TwitchMarker,"Highlight"),
                    B(0,5,"Save replay","glyph:E72C",green,ActionType.ObsSaveReplay),
                    W(WidgetType.Twitch, 1, 0, 2, 1),
                    B(1,3,"Run ad","glyph:E8A5",amber,ActionType.TwitchAd,"60"),
                    B(1,4,"Replay buffer","glyph:E7C8",green,ActionType.ObsToggleReplay),
                    B(1,5,"Mute mic","glyph:E720",amber,ActionType.MicMute),
                    B(2,0,"Gameplay","glyph:E7FC",pink,ActionType.SceneRole,"Gameplay"),
                    B(2,1,"BRB","glyph:E823",pink,ActionType.SceneRole,"BRB"),
                    B(2,2,"Studio mode","glyph:E7F4",slate,ActionType.ObsToggleStudioMode),
                    B(2,3,"Go live","glyph:E714",red,ActionType.ObsToggleStream),
                    B(2,4,"Virtual cam","glyph:E722",slate,ActionType.ObsToggleVirtualCam),
                    volumeCycle,
                }
            };
            return new List<PageConfig> { main, apps, widgets, stream, scenes, live };
        }
    }

    public static class ConfigStore
    {
        public static string Folder { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TouchDeck");

        public static string FilePath => Path.Combine(Folder, "config.json");

        static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
            PropertyNameCaseInsensitive = true,
        };

        /// <summary>Loads config. If the file is corrupt it is kept as a backup and defaults are used.</summary>
        public static AppConfig Load(out bool isFirstRun, out string? warning)
        {
            isFirstRun = false;
            warning = null;
            Directory.CreateDirectory(Folder);
            AppConfig? cfg = null;
            if (File.Exists(FilePath))
            {
                try
                {
                    cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), Options);
                }
                catch (Exception ex)
                {
                    var backup = Path.Combine(Folder, $"config.broken-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                    try { File.Copy(FilePath, backup, true); } catch { }
                    warning = $"Your config file couldn't be read ({ex.Message}). It was backed up to {backup} and defaults were loaded.";
                }
            }
            else
            {
                isFirstRun = true;
            }
            cfg ??= new AppConfig();
            cfg.Normalize();
            return cfg;
        }

        public static string Serialize(AppConfig cfg) => JsonSerializer.Serialize(cfg, Options);

        /// <summary>Reads a layout file for import. Throws if it isn't a valid TouchDeck file.</summary>
        public static AppConfig LoadFrom(string path)
        {
            var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("Empty file");
            if (cfg.Pages == null || cfg.Pages.Count == 0) throw new InvalidDataException("No pages in that file");
            cfg.Normalize();
            return cfg;
        }

        // ---- automatic backups: a copy of the previous config at most every 10 minutes, the newest 10 kept ----
        public static string BackupFolder => Path.Combine(Folder, "backups");
        public const int BackupsKept = 10;
        public static TimeSpan BackupEvery = TimeSpan.FromMinutes(10);

        public sealed record Backup(string Path, DateTime Time, int Pages, int Tiles);

        /// <summary>Newest first.</summary>
        public static List<Backup> ListBackups()
        {
            var list = new List<Backup>();
            if (!Directory.Exists(BackupFolder)) return list;
            foreach (var f in Directory.GetFiles(BackupFolder, "config-*.json"))
            {
                int pages = 0, tiles = 0;
                try
                {
                    var c = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(f), Options);
                    pages = c?.Pages?.Count ?? 0; tiles = c?.Pages?.Sum(p => p.Buttons?.Count ?? 0) ?? 0;
                }
                catch { }
                list.Add(new Backup(f, File.GetLastWriteTime(f), pages, tiles));
            }
            return list.OrderByDescending(b => b.Time).ToList();
        }

        /// <summary>Copies the current config file into backups/ if the newest backup is old enough, then prunes.</summary>
        public static void BackupIfDue(DateTime? now = null)
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var t = now ?? DateTime.Now;
                Directory.CreateDirectory(BackupFolder);
                var existing = Directory.GetFiles(BackupFolder, "config-*.json").OrderByDescending(File.GetLastWriteTime).ToList();
                if (existing.Count > 0 && t - File.GetLastWriteTime(existing[0]) < BackupEvery) return;
                var dest = Path.Combine(BackupFolder, $"config-{t:yyyyMMdd-HHmmss}.json");
                File.Copy(FilePath, dest, true);
                File.SetLastWriteTime(dest, t);
                existing.Insert(0, dest);
                foreach (var old in existing.Skip(BackupsKept)) { try { File.Delete(old); } catch { } }
            }
            catch { /* backups must never break saving */ }
        }

        /// <summary>Atomic save: write to a temp file, then swap it in.</summary>
        public static void Save(AppConfig cfg)
        {
            Directory.CreateDirectory(Folder);
            BackupIfDue();
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, Options));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
    }

    public static class NightSchedule
    {
        /// <summary>True if hour-of-day `now` is inside [from, to), wrapping past midnight (e.g. 23 → 7). from == to means never.</summary>
        public static bool IsNight(DateTime now, int from, int to)
        {
            if (from == to) return false;
            int h = now.Hour;
            return from < to ? h >= from && h < to : h >= from || h < to;
        }
    }

    /// <summary>Encrypts secrets (tokens, passwords) for the current Windows user with DPAPI.</summary>
    public static class Secrets
    {
        const string Prefix = "dpapi:";

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
            return Prefix + Convert.ToBase64String(bytes);
        }

        public static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return "";
            if (!stored.StartsWith(Prefix)) return stored;
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored[Prefix.Length..]), null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch { return ""; }
        }
    }
}
