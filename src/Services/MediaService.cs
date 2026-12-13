using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using GSMTC = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace TouchDeck.Services
{
    public sealed class NowPlaying
    {
        public static readonly NowPlaying Empty = new();
        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public string Album { get; init; } = "";
        public string Source { get; init; } = "";
        public bool IsPlaying { get; init; }
        public TimeSpan Position { get; init; }
        public TimeSpan Duration { get; init; }
        /// <summary>When Position was sampled, so the UI can move the progress bar between updates.</summary>
        public DateTimeOffset PositionTakenAt { get; init; }
        public BitmapSource? Art { get; init; }
        /// <summary>Small copy of the album art, used as a cheap "blurred" background.</summary>
        public BitmapSource? ArtTiny { get; init; }
        public bool HasMedia => Title.Length > 0;

        public TimeSpan LivePosition
        {
            get
            {
                var p = Position;
                if (IsPlaying) p += DateTimeOffset.Now - PositionTakenAt;
                if (Duration > TimeSpan.Zero && p > Duration) p = Duration;
                return p < TimeSpan.Zero ? TimeSpan.Zero : p;
            }
        }
    }

    /// <summary>Reads "what's playing" from Windows' media controls (Spotify, browsers, etc.).</summary>
    public sealed class MediaService
    {
        GSMTC? _manager;
        string _artKey = "";
        BitmapSource? _art, _artTiny;
        bool _busy;

        public NowPlaying Current { get; private set; } = NowPlaying.Empty;
        public event Action? Changed; // raised on the caller's (UI) thread

        public async Task InitAsync()
        {
            try { _manager = await GSMTC.RequestAsync(); }
            catch { _manager = null; }
        }

        /// <summary>Poll once. Call from the UI thread about once a second.</summary>
        public async Task RefreshAsync()
        {
            if (_manager == null || _busy) return;
            _busy = true;
            try
            {
                var session = _manager.GetCurrentSession();
                if (session == null)
                {
                    if (Current.HasMedia) { Current = NowPlaying.Empty; Changed?.Invoke(); }
                    return;
                }

                var props = await session.TryGetMediaPropertiesAsync();
                var playback = session.GetPlaybackInfo();
                var timeline = session.GetTimelineProperties();

                string title = props?.Title ?? "";
                string artist = props?.Artist ?? "";
                string key = title + "\u0001" + artist + "\u0001" + props?.AlbumTitle;
                if (key != _artKey)
                {
                    _artKey = key;
                    (_art, _artTiny) = await LoadArt(props);
                }

                bool playing = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var duration = timeline != null ? timeline.EndTime - timeline.StartTime : TimeSpan.Zero;
                var position = timeline?.Position ?? TimeSpan.Zero;
                var taken = timeline?.LastUpdatedTime ?? DateTimeOffset.Now;
                // Some apps never update LastUpdatedTime; don't extrapolate from ancient samples.
                if (taken < DateTimeOffset.Now.AddHours(-1) || taken > DateTimeOffset.Now.AddMinutes(1)) taken = DateTimeOffset.Now;

                var next = new NowPlaying
                {
                    Title = title,
                    Artist = artist,
                    Album = props?.AlbumTitle ?? "",
                    Source = FriendlySource(session.SourceAppUserModelId),
                    IsPlaying = playing,
                    Position = position,
                    Duration = duration < TimeSpan.Zero ? TimeSpan.Zero : duration,
                    PositionTakenAt = taken,
                    Art = _art,
                    ArtTiny = _artTiny,
                };
                bool changed = next.Title != Current.Title || next.Artist != Current.Artist || next.IsPlaying != Current.IsPlaying
                               || next.Art != Current.Art || Math.Abs((next.LivePosition - Current.LivePosition).TotalSeconds) > 2
                               || next.Duration != Current.Duration;
                Current = next;
                if (changed) Changed?.Invoke();
            }
            catch
            {
                // Media sessions come and go; just try again next tick.
            }
            finally { _busy = false; }
        }

        public async Task TogglePlayPauseAsync()
        {
            try
            {
                var s = _manager?.GetCurrentSession();
                if (s != null && await s.TryTogglePlayPauseAsync()) return;
            }
            catch { }
            Core.InputSender.SendMedia(Core.MediaCommand.PlayPause);
        }

        public async Task NextAsync()
        {
            try { var s = _manager?.GetCurrentSession(); if (s != null && await s.TrySkipNextAsync()) return; } catch { }
            Core.InputSender.SendMedia(Core.MediaCommand.Next);
        }

        public async Task PreviousAsync()
        {
            try { var s = _manager?.GetCurrentSession(); if (s != null && await s.TrySkipPreviousAsync()) return; } catch { }
            Core.InputSender.SendMedia(Core.MediaCommand.Previous);
        }

        /// <summary>Jump to a position in the current track (not every app supports this).</summary>
        public async Task SeekAsync(TimeSpan position)
        {
            try
            {
                var s = _manager?.GetCurrentSession();
                if (s == null) return;
                var tl = s.GetTimelineProperties();
                var target = tl.StartTime + position;
                if (await s.TryChangePlaybackPositionAsync(target.Ticks))
                {
                    // reflect immediately; the next poll corrects it
                    var c = Current;
                    Current = new NowPlaying
                    {
                        Title = c.Title, Artist = c.Artist, Album = c.Album, Source = c.Source, IsPlaying = c.IsPlaying,
                        Position = position, Duration = c.Duration, PositionTakenAt = DateTimeOffset.Now, Art = c.Art, ArtTiny = c.ArtTiny,
                    };
                    Changed?.Invoke();
                }
            }
            catch { }
        }

        static async Task<(BitmapSource?, BitmapSource?)> LoadArt(GlobalSystemMediaTransportControlsSessionMediaProperties? props)
        {
            if (props?.Thumbnail == null) return (null, null);
            try
            {
                using var ras = await props.Thumbnail.OpenReadAsync();
                using var stream = ras.AsStreamForRead();
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                var bytes = ms.ToArray();
                return (Decode(bytes, 512), Decode(bytes, 24));
            }
            catch { return (null, null); }
        }

        static BitmapSource Decode(byte[] bytes, int width)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = width;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        static string FriendlySource(string? aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return "";
            var s = aumid.ToLowerInvariant();
            if (s.Contains("spotify")) return "Spotify";
            if (s.Contains("chrome")) return "Chrome";
            if (s.Contains("msedge") || s.Contains("edge")) return "Edge";
            if (s.Contains("firefox")) return "Firefox";
            if (s.Contains("zunemusic") || s.Contains("media player")) return "Media Player";
            if (s.Contains("vlc")) return "VLC";
            if (s.Contains("apple")) return "Apple Music";
            var name = Path.GetFileNameWithoutExtension(aumid);
            int bang = name.IndexOf('!');
            return bang > 0 ? name[..bang] : name;
        }
    }
}
