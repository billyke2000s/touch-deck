using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using TouchDeck.Core;
using TouchDeck.Services;

namespace TouchDeck.UI.Widgets
{
    /// <summary>Shared bits for widgets that poll something while visible.</summary>
    public abstract class PollingWidget : TileView
    {
        DispatcherTimer? _timer;
        bool _busy;
        protected bool IsActive { get; private set; }

        protected PollingWidget(int row, int col) : base(row, col) { }

        protected abstract TimeSpan Interval { get; }
        protected abstract Task PollAsync();

        public override void SetActive(bool active)
        {
            IsActive = active;
            if (active)
            {
                if (_timer != null) return;
                _timer = new DispatcherTimer { Interval = Interval };
                _timer.Tick += async (_, _) => await RunPoll();
                _timer.Start();
                _ = RunPoll();
            }
            else { _timer?.Stop(); _timer = null; }
        }

        async Task RunPoll()
        {
            if (_busy || !IsActive) return;
            _busy = true;
            try { await PollAsync(); }
            catch (Exception ex) { ShowError(ex.Message); }
            finally { _busy = false; }
        }

        protected virtual void ShowError(string message) { }

        protected static BitmapSource? DecodeImage(byte[] bytes, int width)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                if (width > 0) bmp.DecodePixelWidth = width;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        protected Grid Centered(string glyph, string text, out TextBlock textBlock)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = 46, Foreground = Theme.Brush(Color.FromArgb(120, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center });
            textBlock = Text(18, FontWeights.Normal, 170);
            textBlock.Text = text;
            textBlock.TextWrapping = TextWrapping.Wrap;
            textBlock.TextAlignment = TextAlignment.Center;
            textBlock.MaxWidth = 340;
            textBlock.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(textBlock);
            var g = new Grid();
            g.Children.Add(sp);
            return g;
        }
    }

    // =====================================================================================
    public sealed class ObsPreviewWidget : PollingWidget
    {
        Image _img = null!;
        TextBlock _msg = null!, _scene = null!, _badge = null!;
        Grid _placeholder = null!;
        Border _badgeBox = null!;

        public ObsPreviewWidget(int row, int col) : base(row, col) { }

        // Polls back-to-back up to this rate; a frame is skipped if the previous one is still in flight.
        protected override TimeSpan Interval => TimeSpan.FromMilliseconds(1000 / Math.Clamp(Config == null ? 15 : WidgetSchemas.GetNumber(Config, "fps", 15), 1, 30));

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Theme.Accent(cfg)));
            Face.Background = Brushes.Black;
            if (b == null) return;
            _img = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);
            FaceContent.Children.Add(_img);
            _placeholder = Centered("", "Connect OBS in Settings to see the preview", out _msg);
            FaceContent.Children.Add(new Viewbox { Child = new Grid { Width = 400, Height = 400 * b.RowSpan / (double)b.ColSpan, Children = { _placeholder } } });

            if (WidgetSchemas.GetBool(b, "status"))
            {
                var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10) };
                _badge = Text(12, FontWeights.Bold);
                _badgeBox = new Border { Child = _badge, Padding = new Thickness(7, 2, 7, 2), CornerRadius = new CornerRadius(4), Background = Theme.Brush(Color.FromRgb(0xFF, 0x3B, 0x4E)), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 6, 0) };
                _scene = Text(12, FontWeights.SemiBold);
                var sceneBox = new Border { Child = _scene, Padding = new Thickness(7, 2, 7, 2), CornerRadius = new CornerRadius(4), Background = Theme.Brush(Color.FromArgb(150, 0, 0, 0)) };
                bar.Children.Add(_badgeBox); bar.Children.Add(sceneBox);
                FaceContent.Children.Add(new Viewbox { Child = new Grid { Width = 300 * b.ColSpan / (double)b.RowSpan, Height = 300, Children = { bar } }, Stretch = Stretch.Uniform, IsHitTestVisible = false });
            }
            else { _badge = new TextBlock(); _scene = new TextBlock(); _badgeBox = new Border(); }
            FaceContent.Children.Add(Ripples);
        }

        protected override async Task PollAsync()
        {
            var obs = AppHost.Obs;
            _scene.Text = obs.Connected ? obs.CurrentScene : "OBS offline";
            _badgeBox.Visibility = obs.Connected && (obs.Streaming || obs.Recording) ? Visibility.Visible : Visibility.Collapsed;
            _badge.Text = obs.Streaming && obs.Recording ? "● LIVE · REC" : obs.Streaming ? "● LIVE" : "● REC";
            if (!obs.Connected || Config == null)
            {
                _img.Source = null;
                _placeholder.Visibility = Visibility.Visible;
                _msg.Text = Cfg.ObsEnabled ? obs.Status : "Turn on OBS in Settings to see the preview";
                return;
            }
            var source = WidgetSchemas.Get(Config, "source");
            if (string.IsNullOrWhiteSpace(source)) source = obs.CurrentScene;
            if (string.IsNullOrWhiteSpace(source)) return;
            // Ask for exactly the tile's pixel size (no bigger: OBS encodes and base64s every frame).
            int width = (int)Math.Clamp(ActualWidth * (PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1), 160, 960);
            var r = await obs.Request("GetSourceScreenshot", new System.Text.Json.Nodes.JsonObject
            {
                ["sourceName"] = source, ["imageFormat"] = "jpg", ["imageWidth"] = width, ["imageCompressionQuality"] = 60,
            });
            var data = r?["imageData"]?.GetValue<string>();
            if (data == null) { _placeholder.Visibility = Visibility.Visible; _msg.Text = $"Can't capture \"{source}\""; return; }
            // Base64 + JPEG decode off the UI thread so the rest of the deck stays smooth.
            var img = await Task.Run(() => DecodeImage(Convert.FromBase64String(data[(data.IndexOf(',') + 1)..]), 0));
            if (img != null) { _img.Source = img; _placeholder.Visibility = Visibility.Collapsed; }
        }
    }

    // =====================================================================================
    public sealed class WebPanelWidget : TileView
    {
        static Task<Microsoft.Web.WebView2.Core.CoreWebView2Environment>? _env;
        Microsoft.Web.WebView2.Wpf.WebView2? _web;
        DispatcherTimer? _refresh;
        Grid _placeholder = null!;
        TextBlock _msg = null!;
        bool _active;

        public WebPanelWidget(int row, int col) : base(row, col) { }

        public override bool HasNativeChild => true;

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Theme.Accent(cfg)));
            if (b == null) return;
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 40, Foreground = Theme.Brush(Color.FromArgb(120, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center });
            _msg = Text(16, FontWeights.Normal, 170); _msg.Text = "Loading…"; _msg.TextWrapping = TextWrapping.Wrap; _msg.TextAlignment = TextAlignment.Center; _msg.MaxWidth = 320;
            sp.Children.Add(_msg);
            _placeholder = new Grid { Children = { sp } };
            FaceContent.Children.Add(new Viewbox { Child = new Grid { Width = 360, Height = 360 * b.RowSpan / (double)b.ColSpan, Children = { _placeholder } } });
        }

        public override async void SetActive(bool active)
        {
            if (active == _active) return;
            _active = active;
            if (!active)
            {
                _refresh?.Stop(); _refresh = null;
                var w = _web; _web = null;
                if (w != null) { FaceContent.Children.Remove(w); try { w.Dispose(); } catch { } }
                return;
            }
            if (Config == null) return;
            var url = WidgetSchemas.Get(Config, "url").Trim();
            if (url.Length == 0 || url.Contains("YOURCHANNEL")) { _msg.Text = "Set a web address for this panel (long-press to edit)"; return; }
            if (!url.Contains("://")) url = "https://" + url;
            try
            {
                _env ??= Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, System.IO.Path.Combine(ConfigStore.Folder, "WebView2"));
                var env = await _env;
                if (!_active) return;
                var web = new Microsoft.Web.WebView2.Wpf.WebView2
                {
                    DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 12, 18),
                    Margin = new Thickness(Math.Max(3, CornerRadiusPx * 0.3)),
                };
                _web = web;
                FaceContent.Children.Add(web);
                await web.EnsureCoreWebView2Async(env);
                if (_web != web) return;
                web.ZoomFactor = Math.Clamp(WidgetSchemas.GetNumber(Config, "zoom", 100), 25, 400) / 100.0;
                // view-only by default: a disabled child window passes touches to the deck instead of grabbing the mouse
                web.IsEnabled = WidgetSchemas.GetBool(Config, "interactive");
                web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                web.CoreWebView2.Settings.IsStatusBarEnabled = false;
                web.Source = new Uri(url);
                _placeholder.Visibility = Visibility.Collapsed;
                int refresh = (int)WidgetSchemas.GetNumber(Config, "refresh", 0);
                if (refresh > 0)
                {
                    _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(5, refresh)) };
                    _refresh.Tick += (_, _) => { try { _web?.Reload(); } catch { } };
                    _refresh.Start();
                }
            }
            catch (Exception ex)
            {
                _msg.Text = ex is Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException
                    ? "Needs the Microsoft Edge WebView2 Runtime (free from Microsoft)."
                    : "Couldn't open the page: " + ex.Message;
                _placeholder.Visibility = Visibility.Visible;
            }
        }

        public override void SetNativeVisible(bool visible)
        {
            if (_web != null) _web.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
        }

        public override bool Tap(Point local) => true; // taps on the view-only page do nothing
    }

    // =====================================================================================
    public sealed class WebcamWidget : TileView
    {
        Windows.Media.Capture.MediaCapture? _mc;
        Windows.Media.Capture.Frames.MediaFrameReader? _reader;
        WriteableBitmap? _wb;
        Image _img = null!;
        Grid _placeholder = null!;
        TextBlock _msg = null!;
        int _busy;
        long _lastFrameTicks;
        bool _active;

        public WebcamWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Theme.Accent(cfg)));
            Face.Background = Brushes.Black;
            if (b == null) return;
            _img = new Image { Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(0.5, 0.5) };
            if (WidgetSchemas.GetBool(b, "mirror")) _img.RenderTransform = new ScaleTransform(-1, 1);
            FaceContent.Children.Add(_img);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 40, Foreground = Theme.Brush(Color.FromArgb(120, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center });
            _msg = Text(16, FontWeights.Normal, 170); _msg.Text = "Starting camera…"; _msg.TextWrapping = TextWrapping.Wrap; _msg.TextAlignment = TextAlignment.Center; _msg.MaxWidth = 320;
            sp.Children.Add(_msg);
            _placeholder = new Grid { Children = { sp } };
            FaceContent.Children.Add(new Viewbox { Child = new Grid { Width = 360, Height = 360 * b.RowSpan / (double)b.ColSpan, Children = { _placeholder } } });
            FaceContent.Children.Add(Ripples);
        }

        public static async Task<List<string>> CameraNamesAsync()
        {
            try
            {
                var groups = await Windows.Media.Capture.Frames.MediaFrameSourceGroup.FindAllAsync();
                return groups.Where(g => g.SourceInfos.Any(s => s.SourceKind == Windows.Media.Capture.Frames.MediaFrameSourceKind.Color)).Select(g => g.DisplayName).ToList();
            }
            catch { return new(); }
        }

        public override async void SetActive(bool active)
        {
            if (active == _active) return;
            _active = active;
            if (active) await StartAsync(); else await StopAsync();
        }

        async Task StartAsync()
        {
            try
            {
                var want = Config == null ? "" : WidgetSchemas.Get(Config, "camera").Trim();
                var groups = await Windows.Media.Capture.Frames.MediaFrameSourceGroup.FindAllAsync();
                var candidates = groups.Where(g => g.SourceInfos.Any(s => s.SourceKind == Windows.Media.Capture.Frames.MediaFrameSourceKind.Color)).ToList();
                var group = candidates.FirstOrDefault(g => want.Length > 0 && g.DisplayName.Contains(want, StringComparison.OrdinalIgnoreCase)) ?? candidates.FirstOrDefault();
                if (group == null) { _msg.Text = "No camera found"; return; }
                var info = group.SourceInfos.First(s => s.SourceKind == Windows.Media.Capture.Frames.MediaFrameSourceKind.Color);

                var mc = new Windows.Media.Capture.MediaCapture();
                await mc.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings
                {
                    SourceGroup = group,
                    // shared read-only so OBS can keep using the camera at the same time
                    SharingMode = Windows.Media.Capture.MediaCaptureSharingMode.SharedReadOnly,
                    MemoryPreference = Windows.Media.Capture.MediaCaptureMemoryPreference.Cpu,
                    StreamingCaptureMode = Windows.Media.Capture.StreamingCaptureMode.Video,
                });
                if (!_active) { mc.Dispose(); return; }
                _mc = mc;
                var reader = await mc.CreateFrameReaderAsync(mc.FrameSources[info.Id]);
                reader.FrameArrived += OnFrame;
                _reader = reader;
                await reader.StartAsync();
                _msg.Text = group.DisplayName;
            }
            catch (UnauthorizedAccessException)
            {
                _msg.Text = "Camera access is off. Windows Settings → Privacy → Camera → allow desktop apps.";
            }
            catch (Exception ex) { _msg.Text = "Camera error: " + ex.Message; }
        }

        async Task StopAsync()
        {
            var r = _reader; _reader = null;
            var m = _mc; _mc = null;
            try { if (r != null) { r.FrameArrived -= OnFrame; await r.StopAsync(); r.Dispose(); } } catch { }
            try { m?.Dispose(); } catch { }
        }

        void OnFrame(Windows.Media.Capture.Frames.MediaFrameReader sender, Windows.Media.Capture.Frames.MediaFrameArrivedEventArgs args)
        {
            long now = DateTime.UtcNow.Ticks;
            if (now - Interlocked.Read(ref _lastFrameTicks) < TimeSpan.TicksPerSecond / 15) return; // cap at ~15 fps
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                using var frame = sender.TryAcquireLatestFrame();
                var sb = frame?.VideoMediaFrame?.SoftwareBitmap;
                if (sb == null) { _busy = 0; return; }
                using var bgra = Windows.Graphics.Imaging.SoftwareBitmap.Convert(sb, Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore);
                int w = bgra.PixelWidth, h = bgra.PixelHeight;
                var buf = new byte[w * h * 4];
                bgra.CopyToBuffer(buf.AsBuffer());
                Interlocked.Exchange(ref _lastFrameTicks, now);
                Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        if (_wb == null || _wb.PixelWidth != w || _wb.PixelHeight != h)
                        {
                            _wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                            _img.Source = _wb;
                            _placeholder.Visibility = Visibility.Collapsed;
                        }
                        _wb.WritePixels(new Int32Rect(0, 0, w, h), buf, w * 4, 0);
                    }
                    finally { Interlocked.Exchange(ref _busy, 0); }
                });
            }
            catch { Interlocked.Exchange(ref _busy, 0); }
        }
    }

    // =====================================================================================
    public sealed class WeatherWidget : PollingWidget
    {
        TextBlock _sym = null!, _temp = null!, _desc = null!, _place = null!;
        StackPanel _days = null!;
        int _dayCount;

        public WeatherWidget(int row, int col) : base(row, col) { }
        protected override TimeSpan Interval => TimeSpan.FromMinutes(5);

        string City => Config == null ? "" : (WidgetSchemas.Get(Config, "city") is { Length: > 0 } c ? c : Cfg.WeatherCity);

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Color.FromRgb(0x00, 0x9C, 0xE0)));
            if (b == null) return;
            double W = 200 * b.ColSpan, H = 200 * b.RowSpan;
            _dayCount = (int)Math.Clamp(WidgetSchemas.GetNumber(b, "days", 3), 0, 5);
            if (W < 320) _dayCount = Math.Min(_dayCount, b.RowSpan >= 2 ? 3 : 0);
            var root = new Grid { Margin = new Thickness(18) };
            var now = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = _dayCount > 0 && H >= 300 ? VerticalAlignment.Top : VerticalAlignment.Center };
            double big = Math.Min(H * (_dayCount > 0 && H >= 300 ? 0.28 : 0.42), 110);
            _sym = new TextBlock { FontFamily = Theme.EmojiFont, FontSize = big, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _temp = Text(big * 0.8, FontWeights.Bold);
            _desc = Text(big * 0.24, FontWeights.Normal, 200);
            _place = Text(big * 0.2, FontWeights.SemiBold, 150, Color.FromRgb(0x4D, 0xD0, 0xE1));
            sp.Children.Add(_place); sp.Children.Add(_temp); sp.Children.Add(_desc);
            now.Children.Add(_sym); now.Children.Add(sp);
            root.Children.Add(now);
            _days = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = H >= 300 ? VerticalAlignment.Bottom : VerticalAlignment.Center };
            root.Children.Add(_days);
            _place.Text = City.Length > 0 ? City : "Set a city in Settings";
            FaceContent.Children.Add(Design(root, out _));
            FaceContent.Children.Add(Ripples);
            var cached = WeatherService.Cached(City, Cfg.Fahrenheit);
            if (cached != null) Show(cached);
        }

        protected override async Task PollAsync()
        {
            if (City.Length == 0) return;
            var w = await WeatherService.GetAsync(City, Cfg.Fahrenheit);
            if (w == null) { _desc.Text = "Couldn't get weather"; return; }
            Show(w);
        }

        void Show(WeatherInfo w)
        {
            var (sym, text) = WeatherService.Describe(w.Code, w.IsDay);
            _sym.Text = sym;
            _temp.Text = $"{w.Temp:0}{w.Unit}";
            _desc.Text = $"{text} · {w.Wind:0} {w.WindUnit}";
            _place.Text = w.Place.ToUpperInvariant();
            _days.Children.Clear();
            double size = Math.Max(14, _temp.FontSize * 0.28);
            foreach (var d in w.Days.Skip(1).Take(_dayCount))
            {
                var col = new StackPanel { Margin = new Thickness(size * 0.8, 0, 0, 0) };
                var day = Text(size, FontWeights.SemiBold, 170); day.Text = d.Day.ToString("ddd"); day.HorizontalAlignment = HorizontalAlignment.Center;
                var sym2 = new TextBlock { Text = WeatherService.Describe(d.Code).Symbol, FontFamily = Theme.EmojiFont, FontSize = size * 1.7, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
                var t = Text(size, FontWeights.Normal, 220); t.Text = $"{d.Max:0}° {d.Min:0}°"; t.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(day); col.Children.Add(sym2); col.Children.Add(t);
                _days.Children.Add(col);
            }
        }
    }

    // =====================================================================================
    /// <summary>State lives outside the widget so timers keep running when you change page or edit keys.</summary>
    public sealed class TimerState
    {
        public bool Running;
        public TimeSpan Accumulated;      // stopwatch elapsed, or countdown elapsed
        public DateTime StartedAt;
        public bool Finished;
        public string Mode = "countdown";
        public TimeSpan Duration;
        public string EndScene = "";
        public bool Beep;

        public TimeSpan Elapsed => Accumulated + (Running ? DateTime.Now - StartedAt : TimeSpan.Zero);
        public TimeSpan Remaining => Duration - Elapsed < TimeSpan.Zero ? TimeSpan.Zero : Duration - Elapsed;

        static readonly Dictionary<string, TimerState> All = new();
        static DispatcherTimer? _ticker;

        public static TimerState For(string key)
        {
            if (!All.TryGetValue(key, out var s)) All[key] = s = new TimerState();
            if (_ticker == null)
            {
                _ticker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                _ticker.Tick += (_, _) => CheckAll();
                _ticker.Start();
            }
            return s;
        }

        static void CheckAll()
        {
            foreach (var s in All.Values)
            {
                if (!s.Running || s.Mode == "stopwatch" || s.Remaining > TimeSpan.Zero) continue;
                s.Accumulated = s.Duration; s.Running = false; s.Finished = true;
                if (s.Beep) ClickSound.Beep();
                if (s.Mode == "brb" && !string.IsNullOrWhiteSpace(s.EndScene) && AppHost.Obs.Connected) _ = AppHost.Obs.SetScene(s.EndScene);
            }
        }
    }

    public sealed class TimerWidget : TileView
    {
        TextBlock _time = null!, _label = null!, _hint = null!;
        Border _bar = null!, _barTrack = null!;
        TimerState _state = null!;
        string _mode = "countdown";

        public TimerWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            var accent = Theme.Parse(b?.Color, Color.FromRgb(0xFF, 0xB0, 0x20));
            SetWidgetFace(accent);
            if (b == null) return;
            _mode = WidgetSchemas.Get(b, "mode");
            _state = TimerState.For($"{b.Row},{b.Col},{b.Label},{_mode}");
            _state.Mode = _mode;
            _state.Duration = TimeSpan.FromMinutes(Math.Clamp(WidgetSchemas.GetNumber(b, "minutes", 5), 0.1, 600));
            _state.EndScene = WidgetSchemas.Get(b, "endScene");
            _state.Beep = WidgetSchemas.GetBool(b, "beep");

            double W = 200 * b.ColSpan, H = 200 * b.RowSpan;
            var root = new Grid();
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            _label = Text(Math.Min(H * 0.12, 30), FontWeights.SemiBold, 200, accent);
            _label.HorizontalAlignment = HorizontalAlignment.Center;
            var lbl = WidgetSchemas.Get(b, "label");
            _label.Text = lbl.Length > 0 ? lbl : _mode == "brb" ? "BE RIGHT BACK" : _mode == "stopwatch" ? "STOPWATCH" : "TIMER";
            _time = Text(Math.Min(H * 0.38, W / 4.2), FontWeights.Bold);
            _time.HorizontalAlignment = HorizontalAlignment.Center;
            _hint = Text(Math.Min(H * 0.08, 18), FontWeights.Normal, 140);
            _hint.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(_label); sp.Children.Add(_time); sp.Children.Add(_hint);
            root.Children.Add(sp);
            _barTrack = new Border { Height = 6, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(18, 0, 18, 14), CornerRadius = new CornerRadius(3), Background = Theme.Brush(Color.FromArgb(40, 255, 255, 255)) };
            _bar = new Border { Height = 6, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3), Background = Theme.Brush(accent), Width = 0 };
            _barTrack.Child = _bar;
            if (_mode != "stopwatch") root.Children.Add(_barTrack);
            var reset = new Border
            {
                Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0),
                Background = Brushes.Transparent, Tag = "region:reset",
                Child = new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 22, Foreground = Theme.Brush(Color.FromArgb(170, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            root.Children.Add(reset);
            FaceContent.Children.Add(Design(root, out _, hitTest: true));
            FaceContent.Children.Add(Ripples);
            UpdateLive(new LiveContext());
        }

        public override void UpdateLive(LiveContext c)
        {
            if (_state == null) return;
            var t = _mode == "stopwatch" ? _state.Elapsed : _state.Remaining;
            _time.Text = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
            _hint.Text = _state.Finished ? "Done — tap to reset" : _state.Running ? "Tap to pause" : _state.Elapsed > TimeSpan.Zero ? "Paused — tap to resume" : "Tap to start";
            if (_mode != "stopwatch" && _state.Duration > TimeSpan.Zero)
                _bar.Width = Math.Clamp(_state.Elapsed.TotalSeconds / _state.Duration.TotalSeconds, 0, 1) * Math.Max(0, _barTrack.ActualWidth);
        }

        public override void SetActive(bool active)
        {
            if (!active) { _uiTimer?.Stop(); _uiTimer = null; return; }
            if (_uiTimer != null) return;
            _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _uiTimer.Tick += (_, _) => UpdateLive(new LiveContext());
            _uiTimer.Start();
        }
        DispatcherTimer? _uiTimer;

        public override bool Tap(Point local)
        {
            if (Config == null) return true;
            if (RegionAt(local) == "reset" || _state.Finished)
            {
                _state.Running = false; _state.Accumulated = TimeSpan.Zero; _state.Finished = false;
            }
            else if (_state.Running)
            {
                _state.Accumulated += DateTime.Now - _state.StartedAt;
                _state.Running = false;
            }
            else
            {
                _state.StartedAt = DateTime.Now;
                _state.Running = true;
                if (_mode == "brb" && _state.Elapsed == TimeSpan.Zero)
                {
                    var scene = WidgetSchemas.Get(Config, "startScene");
                    if (!string.IsNullOrWhiteSpace(scene) && AppHost.Obs.Connected) _ = AppHost.Obs.SetScene(scene);
                }
            }
            UpdateLive(new LiveContext());
            return true;
        }
    }

    // =====================================================================================
    public sealed class PhotosWidget : TileView
    {
        static readonly string[] Exts = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff" };
        static readonly Dictionary<string, (List<string> files, DateTime at)> Listings = new(StringComparer.OrdinalIgnoreCase);
        readonly Image _a = new() { Stretch = Stretch.UniformToFill }, _b = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
        DispatcherTimer? _timer;
        int _index = -1;
        bool _showA = true;
        Grid _placeholder = null!;
        TextBlock _msg = null!;
        readonly Random _rng = new();

        public PhotosWidget(int row, int col) : base(row, col) { }

        public static List<string> ListFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return new();
            if (Listings.TryGetValue(folder, out var l) && (DateTime.Now - l.at).TotalMinutes < 5) return l.files;
            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
                    .Where(f => Exts.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant())).Take(5000).ToList();
            }
            catch { files = new(); }
            Listings[folder] = (files, DateTime.Now);
            return files;
        }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Theme.Accent(cfg)));
            Face.Background = Brushes.Black;
            if (b == null) return;
            var stretch = WidgetSchemas.GetBool(b, "fill") ? Stretch.UniformToFill : Stretch.Uniform;
            _a.Stretch = _b.Stretch = stretch;
            RenderOptions.SetBitmapScalingMode(_a, BitmapScalingMode.HighQuality);
            RenderOptions.SetBitmapScalingMode(_b, BitmapScalingMode.HighQuality);
            FaceContent.Children.Add(_a);
            FaceContent.Children.Add(_b);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 40, Foreground = Theme.Brush(Color.FromArgb(120, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center });
            _msg = Text(16, FontWeights.Normal, 170); _msg.Text = "Pick a photo folder (long-press to edit)"; _msg.TextWrapping = TextWrapping.Wrap; _msg.TextAlignment = TextAlignment.Center; _msg.MaxWidth = 300;
            sp.Children.Add(_msg);
            _placeholder = new Grid { Children = { sp } };
            FaceContent.Children.Add(new Viewbox { Child = new Grid { Width = 360, Height = 360 * b.RowSpan / (double)b.ColSpan, Children = { _placeholder } } });
            FaceContent.Children.Add(Ripples);
        }

        public override void SetActive(bool active)
        {
            if (!active) { _timer?.Stop(); _timer = null; return; }
            if (_timer != null || Config == null) return;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Clamp(WidgetSchemas.GetNumber(Config, "seconds", 10), 2, 3600)) };
            _timer.Tick += (_, _) => Next();
            _timer.Start();
            Next();
        }

        void Next()
        {
            if (Config == null) return;
            var files = ListFolder(WidgetSchemas.Get(Config, "folder"));
            if (files.Count == 0) { _placeholder.Visibility = Visibility.Visible; return; }
            _index = WidgetSchemas.GetBool(Config, "shuffle") ? _rng.Next(files.Count) : (_index + 1) % files.Count;
            var img = Theme.LoadImage(files[_index], (int)Math.Clamp(ActualWidth * 1.5, 400, 2200));
            if (img == null) return;
            _placeholder.Visibility = Visibility.Collapsed;
            var show = _showA ? _a : _b;
            var hide = _showA ? _b : _a;
            _showA = !_showA;
            show.Source = img;
            Theme.Animate(show, OpacityProperty, 1, 1200, Cfg.Animations);
            Theme.Animate(hide, OpacityProperty, 0, 1200, Cfg.Animations);
        }

        public override bool Tap(Point local) { Next(); return true; }
    }

    // =====================================================================================
    public sealed class TwitchWidget : PollingWidget
    {
        TextBlock _channel = null!, _status = null!, _viewers = null!, _uptime = null!, _title = null!;
        Border _pill = null!;

        public TwitchWidget(int row, int col) : base(row, col) { }
        protected override TimeSpan Interval => TimeSpan.FromSeconds(60);

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            var purple = Color.FromRgb(0x91, 0x46, 0xFF);
            SetWidgetFace(Theme.Parse(b?.Color, purple));
            if (b == null) return;
            double H = 200 * b.RowSpan;
            var sp = new StackPanel { Margin = new Thickness(18), VerticalAlignment = VerticalAlignment.Center };
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            _status = Text(15, FontWeights.Bold);
            _pill = new Border { Child = _status, Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(4), Background = Theme.Brush(Color.FromRgb(0x55, 0x55, 0x66)), VerticalAlignment = VerticalAlignment.Center };
            _channel = Text(Math.Min(H * 0.14, 30), FontWeights.Bold); _channel.Margin = new Thickness(10, 0, 0, 0);
            _channel.Text = WidgetSchemas.Get(b, "channel") is { Length: > 0 } ch ? ch : "Set a channel";
            top.Children.Add(_pill); top.Children.Add(_channel);
            sp.Children.Add(top);
            var stats = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            _viewers = Text(Math.Min(H * 0.22, 46), FontWeights.Bold);
            _uptime = Text(Math.Min(H * 0.1, 22), FontWeights.Normal, 180); _uptime.VerticalAlignment = VerticalAlignment.Bottom; _uptime.Margin = new Thickness(14, 0, 0, 6);
            stats.Children.Add(_viewers); stats.Children.Add(_uptime);
            sp.Children.Add(stats);
            _title = Text(Math.Min(H * 0.08, 18), FontWeights.Normal, 170);
            _title.TextWrapping = TextWrapping.Wrap; _title.MaxHeight = H * 0.3;
            if (WidgetSchemas.GetBool(b, "title")) sp.Children.Add(_title);
            _status.Text = "…";
            FaceContent.Children.Add(Design(sp, out _));
            FaceContent.Children.Add(Ripples);
        }

        protected override async Task PollAsync()
        {
            if (Config == null) return;
            var ch = WidgetSchemas.Get(Config, "channel");
            if (string.IsNullOrWhiteSpace(ch)) return;
            var s = await TwitchService.GetAsync(ch);
            _status.Text = s.Live ? "● LIVE" : "OFFLINE";
            _pill.Background = Theme.Brush(s.Live ? Color.FromRgb(0xEB, 0x04, 0x00) : Color.FromRgb(0x55, 0x55, 0x66));
            _viewers.Text = s.Live ? $"{s.Viewers} watching" : "";
            _uptime.Text = s.Live ? s.Uptime : s.Game;
            _title.Text = s.Live && s.Game.Length > 0 ? $"{s.Title} · {s.Game}" : s.Title;
        }

        protected override void ShowError(string message) => _status.Text = "?";
    }

    // =====================================================================================
    public sealed class MinecraftWidget : PollingWidget
    {
        Image _icon = null!;
        TextBlock _motd = null!, _players = null!, _ping = null!, _names = null!;
        Ellipse _dot = null!;

        public MinecraftWidget(int row, int col) : base(row, col) { }
        protected override TimeSpan Interval => TimeSpan.FromSeconds(15);

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Color.FromRgb(0x5B, 0xA3, 0x3B)));
            if (b == null) return;
            double H = 200 * b.RowSpan;
            var root = new Grid { Margin = new Thickness(16) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition());
            double iconSize = Math.Min(H * 0.42, 96);
            _icon = new Image { Width = iconSize, Height = iconSize, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 14, 0) };
            RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.NearestNeighbor); // pixel-art favicon
            root.Children.Add(_icon);
            var sp = new StackPanel();
            Grid.SetColumn(sp, 1);
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            _dot = new Ellipse { Width = 12, Height = 12, Fill = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            _players = Text(Math.Min(H * 0.2, 44), FontWeights.Bold);
            _ping = Text(Math.Min(H * 0.08, 18), FontWeights.Normal, 160); _ping.VerticalAlignment = VerticalAlignment.Bottom; _ping.Margin = new Thickness(10, 0, 0, 6);
            top.Children.Add(_dot); top.Children.Add(_players); top.Children.Add(_ping);
            _motd = Text(Math.Min(H * 0.085, 18), FontWeights.Normal, 200); _motd.TextWrapping = TextWrapping.Wrap; _motd.MaxHeight = H * 0.3;
            _names = Text(Math.Min(H * 0.075, 16), FontWeights.Normal, 150); _names.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(top); sp.Children.Add(_motd);
            if (WidgetSchemas.GetBool(b, "players")) sp.Children.Add(_names);
            root.Children.Add(sp);
            _players.Text = "…";
            _motd.Text = WidgetSchemas.Get(b, "host");
            FaceContent.Children.Add(Design(root, out _));
            FaceContent.Children.Add(Ripples);
        }

        protected override async Task PollAsync()
        {
            if (Config == null) return;
            var host = WidgetSchemas.Get(Config, "host").Trim();
            int port = (int)WidgetSchemas.GetNumber(Config, "port", 25565);
            if (host.Contains(':') && !host.Contains("]") && int.TryParse(host[(host.LastIndexOf(':') + 1)..], out var p2)) { port = p2; host = host[..host.LastIndexOf(':')]; }
            try
            {
                var s = await MinecraftPing.PingAsync(host, port);
                _dot.Fill = Theme.Brush(Color.FromRgb(0x2E, 0xD4, 0x7A));
                _players.Text = $"{s.Online}/{s.Max}";
                _ping.Text = $"{s.PingMs} ms · {s.Version}";
                _motd.Text = s.Motd;
                _names.Text = s.Players.Count > 0 ? string.Join(", ", s.Players) : s.Online > 0 ? "" : "Nobody online";
                if (s.Favicon != null) _icon.Source = DecodeImage(s.Favicon, 0);
            }
            catch
            {
                _dot.Fill = Theme.Brush(Color.FromRgb(0xFF, 0x3B, 0x4E));
                _players.Text = "Offline";
                _ping.Text = $"{host}:{port}";
                _names.Text = "";
            }
        }
    }

    // =====================================================================================
    public sealed class ProxmoxWidget : PollingWidget
    {
        RingGauge _cpu = null!, _ram = null!;
        TextBlock _cpuText = null!, _ramText = null!, _title = null!, _uptime = null!;
        StackPanel _guests = null!;
        ProxmoxClient? _client;
        string _clientKey = "";

        public ProxmoxWidget(int row, int col) : base(row, col) { }
        protected override TimeSpan Interval => TimeSpan.FromSeconds(5);

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Color.FromRgb(0xE5, 0x70, 0x00)));
            if (b == null) return;
            double W = 200 * b.ColSpan, H = 200 * b.RowSpan;
            bool showVms = WidgetSchemas.GetBool(b, "vms") && (W >= 380 || H >= 380);
            var root = new Grid { Margin = new Thickness(16) };
            var head = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            _title = Text(22, FontWeights.Bold); _title.Text = "Proxmox · " + WidgetSchemas.Get(b, "node");
            _uptime = Text(15, FontWeights.Normal, 160);
            head.Children.Add(_title); head.Children.Add(_uptime);
            root.Children.Add(head);

            var gauges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = showVms && H >= 380 ? VerticalAlignment.Center : VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 56, 0, 0) };
            double g = Math.Min(showVms && W >= 380 && H < 380 ? H - 90 : Math.Min(W / 2.3, H - 90), 150);
            (RingGauge, TextBlock) Gauge(string label, Color c)
            {
                var cell = new Grid { Width = g, Height = g, Margin = new Thickness(0, 0, 10, 0) };
                var rg = new RingGauge { Color = c };
                var t = Text(g * 0.2, FontWeights.Bold); t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                var l = Text(g * 0.11, FontWeights.SemiBold, 255, c); l.Text = label; l.HorizontalAlignment = HorizontalAlignment.Center; l.VerticalAlignment = VerticalAlignment.Bottom;
                cell.Children.Add(rg); cell.Children.Add(t); cell.Children.Add(l);
                gauges.Children.Add(cell);
                return (rg, t);
            }
            (_cpu, _cpuText) = Gauge("CPU", Color.FromRgb(0x00, 0xC2, 0xFF));
            (_ram, _ramText) = Gauge("RAM", Color.FromRgb(0xFF, 0x5C, 0x93));
            root.Children.Add(gauges);

            _guests = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, W >= 380 ? 0 : 56, 0, 0) };
            if (showVms)
            {
                if (W >= 380) { _guests.Width = W - 32 - g * 2 - 30; _guests.Margin = new Thickness(0, 56, 0, 0); }
                else { _guests.VerticalAlignment = VerticalAlignment.Bottom; _guests.HorizontalAlignment = HorizontalAlignment.Stretch; }
                root.Children.Add(_guests);
            }
            FaceContent.Children.Add(Design(root, out _));
            FaceContent.Children.Add(Ripples);
        }

        protected override async Task PollAsync()
        {
            if (Config == null) return;
            var url = WidgetSchemas.Get(Config, "url");
            var tokenId = WidgetSchemas.Get(Config, "tokenId");
            var secret = Secrets.Unprotect(WidgetSchemas.Get(Config, "tokenSecret"));
            if (tokenId.Length == 0 || secret.Length == 0) { _uptime.Text = "Add an API token (long-press to edit)"; return; }
            var key = url + tokenId + secret + WidgetSchemas.Get(Config, "node") + WidgetSchemas.GetBool(Config, "ignoreCert");
            if (_client == null || key != _clientKey)
            {
                _client = new ProxmoxClient(url, WidgetSchemas.Get(Config, "node"), tokenId, secret, WidgetSchemas.GetBool(Config, "ignoreCert"));
                _clientKey = key;
            }
            var s = await _client.GetAsync(WidgetSchemas.GetBool(Config, "vms"));
            _cpu.SetAnimated(s.Cpu * 100, Cfg.Animations);
            _cpuText.Text = $"{s.Cpu * 100:0}%";
            double ramPct = s.MemTotal > 0 ? s.MemUsed / s.MemTotal * 100 : 0;
            _ram.SetAnimated(ramPct, Cfg.Animations);
            _ramText.Text = $"{ramPct:0}%";
            _uptime.Text = $"Up {(int)s.Uptime.TotalDays}d {s.Uptime.Hours}h · RAM {s.MemUsed / 1073741824:0.0}/{s.MemTotal / 1073741824:0} GB";
            _guests.Children.Clear();
            foreach (var (name, running, kind) in s.Guests.Take(8))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                row.Children.Add(new Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                    Fill = Theme.Brush(running ? Color.FromRgb(0x2E, 0xD4, 0x7A) : Color.FromRgb(0x66, 0x66, 0x77)) });
                var t = Text(16, FontWeights.Normal, running ? (byte)230 : (byte)130); t.Text = $"{name}  ";
                var k = Text(12, FontWeights.SemiBold, 120); k.Text = kind; k.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(t); row.Children.Add(k);
                _guests.Children.Add(row);
            }
        }

        protected override void ShowError(string message) => _uptime.Text = "Can't reach Proxmox: " + message;
    }
}
