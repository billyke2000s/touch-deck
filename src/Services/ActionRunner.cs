using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using TouchDeck.Core;

namespace TouchDeck.Services
{
    /// <summary>Runs a button's action. Navigation actions are handed back to the deck.</summary>
    public sealed class ActionRunner
    {
        readonly ObsClient _obs;
        readonly MediaService _media;

        public event Action<string>? Message;  // short feedback text for the deck
        public event Action? NextPage, PreviousPage, ShowAmbient;
        public event Action<int>? GoToPage, OpenFolder;
        public event Action? Back, MicChanged;

        public void Report(string message) => Message?.Invoke(message);

        public ActionRunner(ObsClient obs, MediaService media)
        {
            _obs = obs;
            _media = media;
        }

        public async Task RunAsync(ButtonConfig b)
        {
            try
            {
                switch (b.Action)
                {
                    case ActionType.None:
                        if (b.Tile == TileKind.NowPlaying) await _media.TogglePlayPauseAsync();
                        break;

                    case ActionType.Hotkey:
                        if (Hotkey.TryParse(b.Value, out var hk)) await InputSender.SendHotkeyAsync(hk);
                        else Message?.Invoke($"Can't read hotkey \"{b.Value}\"");
                        break;

                    case ActionType.TypeText:
                        if (!string.IsNullOrEmpty(b.Value)) await InputSender.TypeTextAsync(b.Value);
                        break;

                    case ActionType.Launch:
                        Launch(b.Value, b.Args);
                        break;

                    case ActionType.OpenUrl:
                        var url = b.Value.Trim();
                        if (url.Length == 0) break;
                        if (!url.Contains("://")) url = "https://" + url;
                        Core.Launcher.Open(url, "", null);
                        break;

                    case ActionType.Media:
                        if (b.Media == MediaCommand.PlayPause) await _media.TogglePlayPauseAsync();
                        else InputSender.SendMedia(b.Media);
                        break;

                    case ActionType.ObsScene:
                        if (!RequireObs()) break;
                        await _obs.SetScene(b.Value);
                        break;
                    case ActionType.ObsToggleStream:
                        if (!RequireObs()) break;
                        await _obs.ToggleStream();
                        break;
                    case ActionType.ObsToggleRecord:
                        if (!RequireObs()) break;
                        await _obs.ToggleRecord();
                        break;
                    case ActionType.ObsToggleMute:
                        if (!RequireObs()) break;
                        await _obs.ToggleMute(b.Value);
                        break;

                    case ActionType.PageNext: NextPage?.Invoke(); break;
                    case ActionType.PagePrevious: PreviousPage?.Invoke(); break;
                    case ActionType.PageGoTo: GoToPage?.Invoke(b.TargetPage); break;
                    case ActionType.ShowAmbient: ShowAmbient?.Invoke(); break;
                    case ActionType.Macro: await MacroRunner.RunAsync(b.Value, this); break;
                    case ActionType.OpenFolder: OpenFolder?.Invoke(b.TargetPage); break;
                    case ActionType.Back: Back?.Invoke(); break;
                    case ActionType.SceneRole:
                        await AppHost.Scenes.ShowRole(b.Value);
                        break;
                    case ActionType.SceneSet:
                        AppHost.Scenes.ActivateSet(b.Value);
                        Message?.Invoke($"Scene set: {b.Value}");
                        break;
                    case ActionType.ObsSaveReplay:
                        if (!RequireObs()) break;
                        if (!_obs.ReplayActive) { Message?.Invoke("Replay buffer isn't running — start it first"); break; }
                        await _obs.SaveReplay();
                        break;
                    case ActionType.ObsToggleReplay: if (RequireObs()) await _obs.ToggleReplay(); break;
                    case ActionType.ObsToggleVirtualCam: if (RequireObs()) await _obs.ToggleVirtualCam(); break;
                    case ActionType.ObsToggleStudioMode: if (RequireObs()) await _obs.SetStudioMode(!_obs.StudioMode); break;
                    case ActionType.ObsToggleSource: if (RequireObs()) await _obs.ToggleSource(b.Value, b.Args); break;
                    case ActionType.ObsToggleFilter: if (RequireObs()) await _obs.ToggleFilter(b.Value, b.Args); break;

                    case ActionType.ClipBookmark:
                    case ActionType.ClipBookmarkScreenshot:
                        Message?.Invoke(await ClipBookmarkService.SaveAsync(_obs, b.Action == ActionType.ClipBookmarkScreenshot));
                        break;

                    case ActionType.TwitchClip:
                        await AppHost.Twitch.CreateClipAsync();
                        Message?.Invoke("🎬 Clip created");
                        break;
                    case ActionType.TwitchMarker:
                        await AppHost.Twitch.MarkerAsync(string.IsNullOrWhiteSpace(b.Value) ? "TouchDeck marker" : b.Value);
                        Message?.Invoke("📍 Marker added");
                        break;
                    case ActionType.TwitchAd:
                        await AppHost.Twitch.RunAdAsync(int.TryParse(b.Value, out var secs) ? secs : 60);
                        Message?.Invoke("Ad started");
                        break;
                    case ActionType.TwitchShoutout:
                        await AppHost.Twitch.ShoutoutAsync(b.Value);
                        Message?.Invoke($"Shoutout sent to {b.Value}");
                        break;
                    case ActionType.TwitchChannel:
                        await AppHost.Twitch.UpdateChannelAsync(b.Value, b.Args);
                        Message?.Invoke("Stream info updated");
                        break;

                    case ActionType.MicMute:
                        if (!AppHost.Audio.HasMic) { Message?.Invoke("No microphone found"); break; }
                        AppHost.Audio.MicMuted = !AppHost.Audio.MicMuted;
                        MicChanged?.Invoke();
                        break;
                }
            }
            catch (Exception ex)
            {
                Message?.Invoke(ex.Message);
            }
        }

        bool RequireObs()
        {
            if (_obs.Connected) return true;
            Message?.Invoke(_obs.Status);
            return false;
        }

        void Launch(string path, string args)
        {
            path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (path.Length == 0) return;
            string? workDir = null;
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) workDir = dir;
            }
            catch { }
            Core.Launcher.Open(path, args ?? "", workDir);
        }
    }
}
