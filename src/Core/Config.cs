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
    }

    public enum MediaCommand { PlayPause, Next, Previous, Stop, VolumeUp, VolumeDown, Mute }

    /// <summary>What the button face shows. Normal = icon + label; others are live tiles.</summary>
    public enum TileKind { Normal, Clock, Cpu, Gpu, Ram, NowPlaying }

    public enum AmbientStyle { Auto, Dashboard, NowPlaying, Clock }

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

        public ButtonConfig Clone() => (ButtonConfig)MemberwiseClone();

        [JsonIgnore]
        public bool IsEmpty => Action == ActionType.None && Tile == TileKind.Normal
                               && string.IsNullOrWhiteSpace(Label) && string.IsNullOrWhiteSpace(Icon);
    }

    public sealed class PageConfig
    {
        public string Name { get; set; } = "Page";
        public List<ButtonConfig> Buttons { get; set; } = new();

        public ButtonConfig? Get(int row, int col) => Buttons.FirstOrDefault(b => b.Row == row && b.Col == col);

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
        public int Version { get; set; } = 1;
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
        public bool LongPressToEdit { get; set; } = true;
        public string Accent { get; set; } = "#7C5CFF";

        public bool ObsEnabled { get; set; } = true;
        public string ObsHost { get; set; } = "localhost";
        public int ObsPort { get; set; } = 4455;
        /// <summary>OBS websocket password, encrypted with Windows DPAPI for the current user.</summary>
        public string ObsPasswordProtected { get; set; } = "";

        public List<PageConfig> Pages { get; set; } = new();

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
            Pages ??= new();
            if (Pages.Count == 0) Pages.AddRange(Defaults.CreatePages());
            foreach (var p in Pages)
            {
                p.Buttons ??= new();
                p.Buttons.RemoveAll(b => b == null);
            }
        }
    }

    public static class Defaults
    {
        static ButtonConfig B(int r, int c, string label, string icon, string color, ActionType a,
            string value = "", MediaCommand media = MediaCommand.PlayPause, TileKind tile = TileKind.Normal, int page = 0)
            => new() { Row = r, Col = c, Label = label, Icon = icon, Color = color, Action = a, Value = value, Media = media, Tile = tile, TargetPage = page };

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
                    B(1,2,"Scene: Gaming","glyph:E7FC",pink,ActionType.ObsScene,"Gaming"),
                    B(1,3,"Scene: BRB","glyph:E823",pink,ActionType.ObsScene,"BRB"),
                    B(1,4,"Mute mic","glyph:E720",amber,ActionType.ObsToggleMute,"Mic/Aux"),
                    B(1,5,"Mute all","glyph:E74F",cyan,ActionType.Media, media: MediaCommand.Mute),

                    B(2,0,"Clock","",slate,ActionType.ShowAmbient, tile: TileKind.Clock),
                    B(2,1,"CPU","",slate,ActionType.None, tile: TileKind.Cpu),
                    B(2,2,"GPU","",slate,ActionType.None, tile: TileKind.Gpu),
                    B(2,3,"RAM","",slate,ActionType.None, tile: TileKind.Ram),
                    B(2,4,"Discord mute","glyph:E720",green,ActionType.Hotkey,"Ctrl+Shift+M"),
                    B(2,5,"More","glyph:E72A",slate,ActionType.PageNext),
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
                    B(2,0,"Back","glyph:E72B",slate,ActionType.PagePrevious),
                }
            };
            return new List<PageConfig> { main, apps };
        }
    }

    public static class ConfigStore
    {
        public static string Folder { get; } = Path.Combine(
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

        /// <summary>Atomic save: write to a temp file, then swap it in.</summary>
        public static void Save(AppConfig cfg)
        {
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, Options));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
    }
}
