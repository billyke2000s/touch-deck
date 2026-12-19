using System;
using System.Collections.Generic;

namespace TouchDeck.Core
{
    public enum PropKind { Text, Number, Bool, Choice, Multi, File, Folder, Secret }

    public sealed record PropDef(string Key, string Label, PropKind Kind, string Default = "", string[]? Choices = null, string Help = "");

    public sealed record WidgetSchema(WidgetType Type, string Name, string Glyph, int Cols, int Rows, string Description, PropDef[] Props);

    /// <summary>Describes every widget: its name, default size and the options shown in the editor.</summary>
    public static class WidgetSchemas
    {
        public static readonly Dictionary<WidgetType, WidgetSchema> All = new()
        {
            [WidgetType.Key] = new(WidgetType.Key, "Key", "E765", 1, 1, "A button that runs an action.", System.Array.Empty<PropDef>()),

            [WidgetType.NowPlaying] = new(WidgetType.NowPlaying, "Now playing", "E8D6", 2, 2,
                "Album art, song, controls and a seek bar you can drag.",
                new PropDef[]
                {
                    new("controls", "Show play / skip buttons", PropKind.Bool, "true"),
                    new("source", "Show which app is playing", PropKind.Bool, "true"),
                }),

            [WidgetType.Clock] = new(WidgetType.Clock, "Clock", "E823", 2, 1, "Digital or analog clock.",
                new PropDef[]
                {
                    new("analog", "Analog clock face", PropKind.Bool, "false"),
                    new("seconds", "Show seconds", PropKind.Bool, "true"),
                    new("date", "Show date", PropKind.Bool, "true"),
                }),

            [WidgetType.Sensors] = new(WidgetType.Sensors, "PC sensors", "E9D9", 2, 1, "CPU, GPU, temperature, RAM, VRAM, FPS, network.",
                new PropDef[]
                {
                    new("items", "Show", PropKind.Multi, "cpu,gpu,gputemp,ram",
                        new[] { "cpu", "gpu", "gputemp", "ram", "vram", "fps", "netdown", "netup" },
                        "FPS needs RivaTuner Statistics Server (comes with MSI Afterburner) running."),
                    new("style", "Style", PropKind.Choice, "gauges", new[] { "gauges", "bars", "numbers" }),
                }),

            [WidgetType.Graph] = new(WidgetType.Graph, "History graph", "E9D2", 2, 1, "Last 90 seconds of CPU / GPU / FPS.",
                new PropDef[]
                {
                    new("metrics", "Lines", PropKind.Multi, "cpu,gpu", new[] { "cpu", "gpu", "fps" }),
                }),

            [WidgetType.Mixer] = new(WidgetType.Mixer, "Volume mixer", "E767", 3, 2, "Touch sliders for each app's volume. Tap an icon to mute.",
                new PropDef[]
                {
                    new("apps", "Only these apps (comma separated, empty = whatever is playing sound)", PropKind.Text, "",
                        Help: "Use program names, e.g. Discord, Spotify, chrome, FortniteClient-Win64-Shipping"),
                    new("master", "Include master volume", PropKind.Bool, "true"),
                    new("max", "Max sliders", PropKind.Number, "5"),
                }),

            [WidgetType.Visualizer] = new(WidgetType.Visualizer, "Audio visualiser", "E9E9", 3, 1, "Moves to whatever your PC is playing.",
                new PropDef[]
                {
                    new("style", "Style", PropKind.Choice, "bars", new[] { "bars", "mirror", "wave" }),
                    new("bands", "Bars", PropKind.Number, "48"),
                    new("gain", "Sensitivity (0.5 – 3)", PropKind.Number, "1.2"),
                    new("track", "Show song name", PropKind.Bool, "true"),
                }),

            [WidgetType.ObsPreview] = new(WidgetType.ObsPreview, "OBS preview", "E714", 2, 2, "Live view of what your stream shows.",
                new PropDef[]
                {
                    new("source", "Scene / source (empty = current program scene)", PropKind.Text, ""),
                    new("fps", "Updates per second (1 – 30; higher = smoother but more work for OBS)", PropKind.Number, "15"),
                    new("status", "Show LIVE / REC / scene name", PropKind.Bool, "true"),
                }),

            [WidgetType.WebPanel] = new(WidgetType.WebPanel, "Web panel", "E774", 3, 2, "Any web page: Twitch chat, alerts, Proxmox, Crafty…",
                new PropDef[]
                {
                    new("url", "Web address", PropKind.Text, "https://www.twitch.tv/popout/YOURCHANNEL/chat?popout="),
                    new("zoom", "Zoom %", PropKind.Number, "100"),
                    new("interactive", "Let me tap / scroll the page (may move the mouse cursor)", PropKind.Bool, "false"),
                    new("refresh", "Reload every N seconds (0 = never)", PropKind.Number, "0"),
                }),

            [WidgetType.Webcam] = new(WidgetType.Webcam, "Webcam", "E722", 2, 2, "Check your camera before going live.",
                new PropDef[]
                {
                    new("camera", "Camera name (empty = first camera)", PropKind.Text, ""),
                    new("mirror", "Mirror", PropKind.Bool, "true"),
                }),

            [WidgetType.Weather] = new(WidgetType.Weather, "Weather", "E706", 2, 1, "Current weather and forecast (Open-Meteo, no account needed).",
                new PropDef[]
                {
                    new("city", "City (empty = the one in Settings)", PropKind.Text, ""),
                    new("days", "Forecast days (0 – 5)", PropKind.Number, "3"),
                }),

            [WidgetType.Timer] = new(WidgetType.Timer, "Timer", "E916", 2, 1, "Stopwatch, countdown or BRB timer. Tap to start/pause, ↺ to reset.",
                new PropDef[]
                {
                    new("mode", "Mode", PropKind.Choice, "countdown", new[] { "countdown", "stopwatch", "brb" }),
                    new("minutes", "Minutes (countdown / BRB)", PropKind.Number, "5"),
                    new("label", "Label", PropKind.Text, ""),
                    new("startScene", "BRB: OBS scene when started", PropKind.Text, "BRB"),
                    new("endScene", "BRB: OBS scene when finished", PropKind.Text, "Gaming"),
                    new("beep", "Beep when finished", PropKind.Bool, "true"),
                }),

            [WidgetType.Photos] = new(WidgetType.Photos, "Photo frame", "EB9F", 2, 2, "Slideshow from a folder.",
                new PropDef[]
                {
                    new("folder", "Folder", PropKind.Folder, ""),
                    new("seconds", "Seconds per photo", PropKind.Number, "10"),
                    new("shuffle", "Shuffle", PropKind.Bool, "true"),
                    new("fill", "Fill the tile (crop)", PropKind.Bool, "true"),
                }),

            [WidgetType.Twitch] = new(WidgetType.Twitch, "Twitch stats", "E714", 2, 1, "Live status, viewers, uptime and title (via DecAPI).",
                new PropDef[]
                {
                    new("channel", "Channel name", PropKind.Text, ""),
                    new("title", "Show stream title", PropKind.Bool, "true"),
                }),

            [WidgetType.Minecraft] = new(WidgetType.Minecraft, "Minecraft server", "E7FC", 2, 1, "Players online, MOTD and ping (no plugin needed).",
                new PropDef[]
                {
                    new("host", "Server address", PropKind.Text, "localhost"),
                    new("port", "Port", PropKind.Number, "25565"),
                    new("players", "Show player names", PropKind.Bool, "true"),
                }),

            [WidgetType.Scenes] = new(WidgetType.Scenes, "OBS scenes", "E8A9", 6, 2,
                "Buttons for your OBS scenes, loaded live from OBS. Hold a scene to give it an icon. 'Roles' follows the active scene set (Scenes tab) instead.",
                new PropDef[]
                {
                    new("mode", "Show", PropKind.Choice, "all", new[] { "all", "roles" },
                        "all = every scene OBS reports, updated automatically · roles = Gameplay / BRB / … of the active scene set"),
                    new("sets", "Show scene-set switcher", PropKind.Bool, "true"),
                    new("hide", "Hide these scenes (comma separated, 'all' mode)", PropKind.Text, ""),
                    new("helpers", "Hide helper scenes (names starting with [ or containing 'nested')", PropKind.Bool, "true"),
                }),

            [WidgetType.MicMeter] = new(WidgetType.MicMeter, "Mic meter", "E720", 1, 2,
                "See that your mic is picking you up. Tap it to mute / unmute the mic everywhere.",
                new PropDef[]
                {
                    new("source", "OBS audio source (empty = your Windows default mic)", PropKind.Text, "",
                        Help: "Using an OBS source (e.g. Mic/Aux) shows exactly what goes to your stream, after filters."),
                    new("label", "Label", PropKind.Text, "MIC"),
                }),

            [WidgetType.Chat] = new(WidgetType.Chat, "Twitch chat", "E8BD", 3, 2,
                "Read-only Twitch chat. Hold a message to shout out its sender. Works without signing in (reading chat is public).",
                new PropDef[]
                {
                    new("channel", "Channel (empty = the account you signed in with)", PropKind.Text, ""),
                    new("size", "Text size", PropKind.Choice, "medium", new[] { "small", "medium", "large" }),
                }),

            [WidgetType.About] = new(WidgetType.About, "About", "E946", 1, 1,
                "Shows which TouchDeck version you're on and a small thank-you. Does nothing when tapped.",
                new PropDef[]
                {
                    new("credit", "Credit line", PropKind.Text, "made by billyke2000s & Claude"),
                }),

            [WidgetType.StreamHealth] = new(WidgetType.StreamHealth, "Stream health", "E9D9", 2, 1,
                "Live time, bitrate, dropped frames, OBS FPS and CPU. Turns red when frames drop.",
                Array.Empty<PropDef>()),

            [WidgetType.Proxmox] = new(WidgetType.Proxmox, "Proxmox", "E968", 2, 2, "Node CPU, RAM, uptime and VMs.",
                new PropDef[]
                {
                    new("url", "Address", PropKind.Text, "https://192.168.1.10:8006"),
                    new("node", "Node name", PropKind.Text, "pve"),
                    new("tokenId", "API token ID (e.g. root@pam!touchdeck)", PropKind.Text, ""),
                    new("tokenSecret", "API token secret", PropKind.Secret, ""),
                    new("ignoreCert", "Accept self-signed certificate", PropKind.Bool, "true"),
                    new("vms", "Show VMs / containers", PropKind.Bool, "true"),
                }),
        };

        public static string Get(ButtonConfig b, string key)
        {
            if (b.Props.TryGetValue(key, out var v)) return v;
            if (All.TryGetValue(b.Widget, out var s))
                foreach (var p in s.Props) if (p.Key == key) return p.Default;
            return "";
        }

        public static bool GetBool(ButtonConfig b, string key) => bool.TryParse(Get(b, key), out var v) && v;

        public static double GetNumber(ButtonConfig b, string key, double fallback) =>
            double.TryParse(Get(b, key), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }
}
