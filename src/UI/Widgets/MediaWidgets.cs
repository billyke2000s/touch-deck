using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using TouchDeck.Core;
using TouchDeck.Services;

namespace TouchDeck.UI.Widgets
{
    // =====================================================================================
    /// <summary>Big now-playing player: art, song, prev/play/next and a draggable seek bar.</summary>
    public sealed class NowPlayingWidget : TileView
    {
        Image _art = null!, _backdrop = null!;
        TextBlock _title = null!, _artist = null!, _source = null!, _pos = null!, _dur = null!, _playGlyph = null!, _placeholder = null!;
        Border _seekTrack = null!, _seekFill = null!;
        double? _dragRatio;

        public NowPlayingWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Theme.Accent(cfg)));
            if (b == null) return;
            int cs = Math.Max(1, b.ColSpan), rs = Math.Max(1, b.RowSpan);
            double W = 200 * cs, H = 200 * rs;
            bool wide = W >= H * 1.4;
            bool controls = WidgetSchemas.GetBool(b, "controls"), showSource = WidgetSchemas.GetBool(b, "source");

            _backdrop = new Image { Stretch = Stretch.UniformToFill, Opacity = wide ? 0.35 : 0.85, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(_backdrop, BitmapScalingMode.HighQuality);
            FaceContent.Children.Add(_backdrop);
            FaceContent.Children.Add(new Border
            {
                IsHitTestVisible = false,
                Background = wide
                    ? new LinearGradientBrush(Color.FromArgb(150, 0, 0, 0), Color.FromArgb(220, 0, 0, 0), 0)
                    : new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(30, 0, 0, 0), 0.2), new(Color.FromArgb(235, 0, 0, 0), 0.95) }, 90),
            });

            var root = new Grid();
            double pad = 18;
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            if (wide)
            {
                double art = H - pad * 2;
                var artGrid = new Grid { Width = art, Height = art, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(pad, 0, 0, 0) };
                artGrid.Children.Add(new Border { CornerRadius = new CornerRadius(art * 0.07), Background = Theme.Brush(Color.FromRgb(0x22, 0x24, 0x36)) });
                _placeholder = new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = art * 0.35, Foreground = Theme.Brush(Color.FromArgb(110, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                artGrid.Children.Add(_placeholder);
                _art = new Image { Stretch = Stretch.UniformToFill, Clip = new RectangleGeometry(new Rect(0, 0, art, art), art * 0.07, art * 0.07) };
                RenderOptions.SetBitmapScalingMode(_art, BitmapScalingMode.HighQuality);
                artGrid.Children.Add(_art);
                root.Children.Add(artGrid);
                info.Margin = new Thickness(art + pad * 2, pad, pad, pad);
                info.VerticalAlignment = VerticalAlignment.Center;
            }
            else
            {
                _art = new Image(); // unused in this layout; backdrop shows the art
                _placeholder = new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = Math.Min(W, H) * 0.3, Foreground = Theme.Brush(Color.FromArgb(90, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, H * 0.12, 0, 0) };
                root.Children.Add(_placeholder);
                info.Margin = new Thickness(pad, pad, pad, pad);
            }

            double big = Math.Clamp(Math.Min(W, H) * 0.12, 20, 44);
            _source = Text(big * 0.45, FontWeights.SemiBold, 200, Color.FromRgb(0x00, 0xC2, 0xFF));
            _title = Text(big, FontWeights.Bold);
            _artist = Text(big * 0.7, FontWeights.Normal, 200);
            if (showSource) info.Children.Add(_source);
            info.Children.Add(_title);
            info.Children.Add(_artist);

            // seek bar (tall invisible hit area around a thin track)
            var seekHit = new Grid { Height = 30, Margin = new Thickness(0, 8, 0, 0), Background = Brushes.Transparent, Tag = "region:seek" };
            _seekTrack = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Theme.Brush(Color.FromArgb(55, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center };
            _seekFill = new Border { Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, VerticalAlignment = VerticalAlignment.Center,
                Background = new LinearGradientBrush(Color.FromRgb(0x00, 0xC2, 0xFF), Theme.Accent(cfg), 0) };
            seekHit.Children.Add(_seekTrack);
            seekHit.Children.Add(_seekFill);
            info.Children.Add(seekHit);
            var times = new Grid();
            _pos = Text(big * 0.42, FontWeights.Normal, 160);
            _dur = Text(big * 0.42, FontWeights.Normal, 160); _dur.HorizontalAlignment = HorizontalAlignment.Right;
            times.Children.Add(_pos); times.Children.Add(_dur);
            info.Children.Add(times);

            if (controls)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
                double btn = Math.Clamp(Math.Min(W, H) * 0.2, 44, 80);
                row.Children.Add(Ctl("", "prev", btn));
                var play = Ctl("", "play", btn * 1.25, true);
                _playGlyph = (TextBlock)((Grid)play.Child).Children[0];
                row.Children.Add(play);
                row.Children.Add(Ctl("", "next", btn));
                info.Children.Add(row);
            }
            else _playGlyph = new TextBlock();

            root.Children.Add(info);
            FaceContent.Children.Add(Design(root, out _, hitTest: true));
            FaceContent.Children.Add(Ripples);
        }

        Border Ctl(string glyph, string region, double size, bool primary = false)
        {
            var g = new Grid();
            g.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.IconFont, FontSize = size * 0.42, Foreground = primary ? Brushes.Black : Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Margin = new Thickness(size * 0.12, 0, size * 0.12, 0),
                Background = primary ? Brushes.White : Theme.Brush(Color.FromArgb(40, 255, 255, 255)), Child = g, Tag = "region:" + region,
            };
        }

        public override void UpdateLive(LiveContext c)
        {
            var np = c.Media;
            if (_backdrop.Source != (np.Art)) _backdrop.Source = np.Art;
            if (_art.Source != np.Art) _art.Source = np.Art;
            _placeholder.Visibility = np.Art == null ? Visibility.Visible : Visibility.Collapsed;
            _source.Text = np.HasMedia ? (np.IsPlaying ? "NOW PLAYING" : "PAUSED") + (np.Source != "" ? " · " + np.Source.ToUpperInvariant() : "") : "MUSIC";
            _title.Text = np.HasMedia ? np.Title : "Nothing playing";
            _artist.Text = np.HasMedia ? np.Artist : "Start Spotify, YouTube…";
            _playGlyph.Text = np.IsPlaying ? "" : "";
            double ratio = _dragRatio ?? (np.Duration.TotalSeconds > 0 ? np.LivePosition.TotalSeconds / np.Duration.TotalSeconds : 0);
            _seekFill.Width = Math.Clamp(ratio, 0, 1) * Math.Max(0, _seekTrack.ActualWidth);
            var shownPos = _dragRatio.HasValue ? TimeSpan.FromSeconds(np.Duration.TotalSeconds * _dragRatio.Value) : np.LivePosition;
            _pos.Text = np.Duration > TimeSpan.Zero ? Theme.Time(shownPos) : "";
            _dur.Text = np.Duration > TimeSpan.Zero ? Theme.Time(np.Duration) : "";
        }

        double SeekRatio(Point local)
        {
            var p = TranslatePoint(local, _seekTrack);
            return Math.Clamp(p.X / Math.Max(1, _seekTrack.ActualWidth), 0, 1);
        }

        public override bool CapturesDrag(Point local) => RegionAt(local) == "seek";

        public override void DragMove(Point start, Point local)
        {
            _dragRatio = SeekRatio(local);
            UpdateLive(new LiveContext { Media = AppHost.Media.Current, Now = DateTime.Now });
        }

        public override void DragEnd(Point local)
        {
            var r = SeekRatio(local);
            _dragRatio = null;
            var np = AppHost.Media.Current;
            if (np.Duration > TimeSpan.Zero) _ = AppHost.Media.SeekAsync(TimeSpan.FromSeconds(np.Duration.TotalSeconds * r));
        }

        public override bool Tap(Point local)
        {
            switch (RegionAt(local))
            {
                case "prev": _ = AppHost.Media.PreviousAsync(); return true;
                case "next": _ = AppHost.Media.NextAsync(); return true;
                case "seek": DragEnd(local); return true;
                default: _ = AppHost.Media.TogglePlayPauseAsync(); return true; // tap anywhere else = play/pause
            }
        }
    }

    // =====================================================================================
    /// <summary>Spectrum / waveform of whatever the PC is playing.</summary>
    public sealed class VisualizerWidget : TileView
    {
        VisualizerCanvas _canvas = null!;
        TextBlock? _track;
        bool _active;

        public VisualizerWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            var accent = Theme.Parse(b?.Color, Theme.Accent(cfg));
            SetWidgetFace(accent);
            if (b == null) return;
            _canvas = new VisualizerCanvas
            {
                Bands = (int)Math.Clamp(WidgetSchemas.GetNumber(b, "bands", 48), 8, 128),
                Gain = (float)Math.Clamp(WidgetSchemas.GetNumber(b, "gain", 1.2), 0.3, 4),
                Mode = WidgetSchemas.Get(b, "style"),
                ColorA = accent, ColorB = Color.FromRgb(0x00, 0xC2, 0xFF),
                Margin = new Thickness(10),
            };
            FaceContent.Children.Add(_canvas);
            if (WidgetSchemas.GetBool(b, "track"))
            {
                _track = new TextBlock
                {
                    FontFamily = Theme.UiFont, FontSize = 13, Foreground = Theme.Brush(Color.FromArgb(200, 255, 255, 255)),
                    Margin = new Thickness(14, 10, 14, 0), VerticalAlignment = VerticalAlignment.Top, TextTrimming = TextTrimming.CharacterEllipsis,
                };
                FaceContent.Children.Add(new Viewbox { Child = new Grid { Width = 300 * b.ColSpan / (double)Math.Max(1, b.RowSpan), Height = 300 / 1.0 * 0.15, Children = { _track } }, VerticalAlignment = VerticalAlignment.Top, Stretch = Stretch.Uniform, IsHitTestVisible = false });
            }
            FaceContent.Children.Add(Ripples);
        }

        public override void SetActive(bool active)
        {
            if (active == _active) return;
            _active = active;
            if (active) { AppHost.Audio.AcquireCapture(); _canvas?.Start(); }
            else { _canvas?.Stop(); AppHost.Audio.ReleaseCapture(); }
        }

        public override void UpdateLive(LiveContext c)
        {
            if (_track != null) _track.Text = c.Media.HasMedia ? $"{c.Media.Title} — {c.Media.Artist}" : "";
        }
    }

    /// <summary>Draws bars/mirror/wave from AudioService at ~40 fps while running.</summary>
    public sealed class VisualizerCanvas : FrameworkElement
    {
        public int Bands = 48;
        public float Gain = 1.2f;
        public string Mode = "bars";
        public Color ColorA = Colors.MediumPurple, ColorB = Colors.DeepSkyBlue;
        float[] _levels = Array.Empty<float>(), _peaks = Array.Empty<float>();
        float[] _wave = Array.Empty<float>();
        TimeSpan _last;
        bool _running;

        public void Start()
        {
            if (_running) return;
            _running = true;
            CompositionTarget.Rendering += OnFrame;
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;
            CompositionTarget.Rendering -= OnFrame;
        }

        void OnFrame(object? sender, EventArgs e)
        {
            if (e is RenderingEventArgs r)
            {
                if ((r.RenderingTime - _last).TotalMilliseconds < 24) return; // ~40 fps is plenty
                _last = r.RenderingTime;
            }
            if (!IsVisible) return;
            var audio = AppHost.Audio;
            if (Mode == "wave") _wave = audio.GetWave(512);
            else
            {
                var spec = audio.GetSpectrum(Bands, Gain);
                if (_levels.Length != spec.Length) { _levels = new float[spec.Length]; _peaks = new float[spec.Length]; }
                for (int i = 0; i < spec.Length; i++)
                {
                    _levels[i] = spec[i] > _levels[i] ? spec[i] : Math.Max(spec[i], _levels[i] - 0.035f); // fast rise, slow fall
                    _peaks[i] = _levels[i] > _peaks[i] ? _levels[i] : Math.Max(0, _peaks[i] - 0.008f);
                }
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 4 || h < 4) return;
            var brush = new LinearGradientBrush(ColorB, ColorA, 90);
            if (Mode == "wave")
            {
                if (_wave.Length < 2) return;
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(0, h / 2 - _wave[0] * h * 0.45 * Gain), false, false);
                    for (int i = 1; i < _wave.Length; i++)
                        ctx.LineTo(new Point(w * i / (_wave.Length - 1), h / 2 - Math.Clamp(_wave[i] * Gain, -1, 1) * h * 0.45), true, true);
                }
                g.Freeze();
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Theme.WithAlpha(ColorA, 60)), 10) { LineJoin = PenLineJoin.Round }, g);
                dc.DrawGeometry(null, new Pen(brush, 2.5) { LineJoin = PenLineJoin.Round }, g);
                return;
            }
            int n = _levels.Length;
            if (n == 0) return;
            double slot = w / n, bw = Math.Max(1, slot * 0.68);
            bool mirror = Mode == "mirror";
            var peakBrush = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255));
            for (int i = 0; i < n; i++)
            {
                double v = _levels[i];
                double x = i * slot + (slot - bw) / 2;
                double bh = Math.Max(2, v * (mirror ? h / 2 : h));
                double radius = Math.Min(bw / 2, 6);
                if (mirror)
                    dc.DrawRoundedRectangle(brush, null, new Rect(x, h / 2 - bh, bw, bh * 2), radius, radius);
                else
                {
                    dc.DrawRoundedRectangle(brush, null, new Rect(x, h - bh, bw, bh), radius, radius);
                    double py = h - _peaks[i] * h;
                    dc.DrawRectangle(peakBrush, null, new Rect(x, Math.Max(0, py - 3), bw, 3));
                }
            }
        }
    }

    // =====================================================================================
    /// <summary>Per-app volume sliders. Drag a slider; tap the icon to mute.</summary>
    public sealed class MixerWidget : TileView
    {
        sealed class Column
        {
            public string Key = "";
            public Border Track = null!, Fill = null!, Peak = null!;
            public TextBlock Pct = null!, MuteGlyph = null!;
            public FrameworkElement Icon = null!;
        }

        readonly Dictionary<string, Column> _cols = new();
        UniformGrid _grid = null!;
        string _signature = "";
        DispatcherTimer? _timer;
        string? _dragKey;
        List<AudioApp> _apps = new();

        public MixerWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Theme.Accent(cfg)));
            if (b == null) return;
            _grid = new UniformGrid { Rows = 1 };
            _signature = "";
            _cols.Clear();
            FaceContent.Children.Add(Design(_grid, out var canvas, hitTest: true));
            _grid.Margin = new Thickness(10);
            FaceContent.Children.Add(Ripples);
            Refresh();
        }

        public override void SetActive(bool active)
        {
            if (active)
            {
                if (_timer != null) return;
                _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                int tick = 0;
                _timer.Tick += (_, _) => { if (++tick % 8 == 0) Refresh(); else RefreshPeaks(); };
                _timer.Start();
            }
            else { _timer?.Stop(); _timer = null; }
        }

        List<AudioApp> Load()
        {
            if (Config == null) return new();
            var all = AppHost.Audio.GetApps(WidgetSchemas.GetBool(Config, "master"));
            var filter = WidgetSchemas.Get(Config, "apps").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            IEnumerable<AudioApp> list = all;
            if (filter.Length > 0)
                list = all.Where(a => a.IsMaster || filter.Any(f => a.Key.Contains(f, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
                          .OrderBy(a => a.IsMaster ? -1 : Array.FindIndex(filter, f => a.Key.Contains(f, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(f, StringComparison.OrdinalIgnoreCase)));
            int max = (int)Math.Clamp(WidgetSchemas.GetNumber(Config, "max", 5), 1, 12);
            return list.Take(max + (list.Any(a => a.IsMaster) ? 1 : 0)).ToList();
        }

        void Refresh()
        {
            _apps = Load();
            var sig = string.Join("|", _apps.Select(a => a.Key));
            if (sig != _signature) Rebuild(sig);
            foreach (var a in _apps) UpdateCol(a);
        }

        void RefreshPeaks()
        {
            // cheap: only meter levels
            var fresh = AppHost.Audio.GetApps(_apps.Any(a => a.IsMaster), refresh: false);
            foreach (var a in fresh)
                if (_cols.TryGetValue(a.Key, out var c) && _dragKey != a.Key) { c.Peak.Height = c.Track.ActualHeight * Math.Clamp(a.Peak, 0, 1) * Math.Max(0.05, a.Volume); }
        }

        void Rebuild(string sig)
        {
            _signature = sig;
            _cols.Clear();
            _grid.Children.Clear();
            _grid.Columns = Math.Max(1, _apps.Count);
            if (_apps.Count == 0)
            {
                _grid.Columns = 1;
                _grid.Children.Add(new TextBlock { Text = "No apps playing sound", Foreground = Theme.Brush(Color.FromArgb(150, 255, 255, 255)), FontFamily = Theme.UiFont, FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                return;
            }
            var accent = Theme.Parse(Config?.Color, Theme.Accent(Cfg));
            foreach (var a in _apps)
            {
                var col = new Column { Key = a.Key };
                var g = new Grid { Margin = new Thickness(8, 4, 8, 4) };
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                g.RowDefinitions.Add(new RowDefinition());
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                // icon (tap to mute)
                var iconHost = new Grid { Width = 54, Height = 54, Margin = new Thickness(0, 0, 0, 8), Background = Brushes.Transparent, Tag = "region:mute:" + a.Key };
                FrameworkElement icon;
                var img = a.IsMaster ? null : IconCache.Get(a.ExePath, 64);
                if (img != null) icon = new Image { Source = img, Width = 44, Height = 44 };
                else icon = new TextBlock { Text = a.IsMaster ? "" : "", FontFamily = Theme.IconFont, FontSize = 32, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                iconHost.Children.Add(icon);
                col.MuteGlyph = new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 22, Foreground = Theme.Brush(Color.FromRgb(0xFF, 0x4F, 0x5E)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
                iconHost.Children.Add(col.MuteGlyph);
                col.Icon = icon;
                g.Children.Add(iconHost);

                // slider
                var trackHost = new Grid { Background = Brushes.Transparent, Tag = "region:vol:" + a.Key };
                Grid.SetRow(trackHost, 1);
                col.Track = new Border { Width = 34, CornerRadius = new CornerRadius(17), Background = Theme.Brush(Color.FromArgb(40, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
                col.Fill = new Border { Width = 34, CornerRadius = new CornerRadius(17), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center,
                    Background = new LinearGradientBrush(Theme.Mix(accent, Colors.White, 0.25), accent, 90) };
                col.Peak = new Border { Width = 34, CornerRadius = new CornerRadius(17), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center,
                    Background = Theme.Brush(Color.FromArgb(70, 255, 255, 255)), IsHitTestVisible = false };
                trackHost.Children.Add(col.Track);
                trackHost.Children.Add(col.Fill);
                trackHost.Children.Add(col.Peak);
                g.Children.Add(trackHost);

                col.Pct = new TextBlock { FontFamily = Theme.UiFont, FontWeight = FontWeights.Bold, FontSize = 22, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
                Grid.SetRow(col.Pct, 2);
                g.Children.Add(col.Pct);
                var name = new TextBlock { Text = a.Name, FontFamily = Theme.UiFont, FontSize = 16, Foreground = Theme.Brush(Color.FromArgb(170, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetRow(name, 3);
                g.Children.Add(name);
                _grid.Children.Add(g);
                _cols[a.Key] = col;
            }
            Dispatcher.InvokeAsync(() => { foreach (var a in _apps) UpdateCol(a); }, DispatcherPriority.Loaded);
        }

        void UpdateCol(AudioApp a)
        {
            if (!_cols.TryGetValue(a.Key, out var c) || _dragKey == a.Key) return;
            c.Fill.Height = Math.Max(c.Fill.Width, c.Track.ActualHeight * a.Volume);
            c.Fill.Opacity = a.Muted ? 0.3 : 1;
            c.Pct.Text = a.Muted ? "Muted" : $"{a.Volume * 100:0}";
            c.MuteGlyph.Visibility = a.Muted ? Visibility.Visible : Visibility.Collapsed;
            c.Icon.Opacity = a.Muted ? 0.4 : 1;
        }

        public override bool CapturesDrag(Point local) => RegionAt(local)?.StartsWith("vol:") == true;

        public override void DragMove(Point start, Point local)
        {
            if (_dragKey == null)
            {
                var r = RegionAt(start);
                if (r == null || !r.StartsWith("vol:")) return;
                _dragKey = r[4..];
            }
            SetFromPoint(_dragKey, local);
        }

        public override void DragEnd(Point local)
        {
            if (_dragKey != null) SetFromPoint(_dragKey, local);
            _dragKey = null;
            Refresh();
        }

        void SetFromPoint(string key, Point local)
        {
            if (!_cols.TryGetValue(key, out var c)) return;
            var p = TranslatePoint(local, c.Track);
            float v = (float)Math.Clamp(1 - p.Y / Math.Max(1, c.Track.ActualHeight), 0, 1);
            if (key == "master") AppHost.Audio.MasterVolume = v; else AppHost.Audio.SetAppVolume(key, v);
            c.Fill.Height = Math.Max(c.Fill.Width, c.Track.ActualHeight * v);
            c.Pct.Text = $"{v * 100:0}";
        }

        public override bool Tap(Point local)
        {
            var r = RegionAt(local);
            if (r == null) return true;
            if (r.StartsWith("mute:"))
            {
                var key = r[5..];
                var app = _apps.FirstOrDefault(x => x.Key == key);
                if (app != null)
                {
                    if (app.IsMaster) AppHost.Audio.MasterMuted = !app.Muted; else AppHost.Audio.SetAppMute(key, !app.Muted);
                }
                Refresh();
            }
            else if (r.StartsWith("vol:")) { SetFromPoint(r[4..], local); Refresh(); }
            return true;
        }
    }
}
