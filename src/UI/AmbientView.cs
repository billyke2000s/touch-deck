using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using TouchDeck.Core;
using TouchDeck.Services;

namespace TouchDeck.UI
{
    /// <summary>The "screensaver": clock, now playing and live system stats with animated background.
    /// Everything is designed on a 1200×600 canvas and scaled with a Viewbox (the screen is 2:1).</summary>
    public sealed class AmbientView : Grid
    {
        static readonly Color CpuColor = Color.FromRgb(0x00, 0xC2, 0xFF);
        static readonly Color GpuColor = Color.FromRgb(0x9B, 0x6B, 0xFF);
        static readonly Color RamColor = Color.FromRgb(0xFF, 0x5C, 0x93);
        static readonly Color VramColor = Color.FromRgb(0x2E, 0xD4, 0x7A);

        AppConfig _cfg;
        readonly Canvas _blobs = new() { Width = 1200, Height = 600 };
        readonly List<(TranslateTransform t, double dx, double dy, double secs)> _blobMotion = new();
        readonly Image _artBackdrop = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
        readonly Rectangle _dim = new() { Fill = Brushes.Black, IsHitTestVisible = false };
        readonly Grid _dashboard = new() { Width = 1200, Height = 600 };
        readonly Grid _nowPlaying = new() { Width = 1200, Height = 600 };
        readonly Grid _clockOnly = new() { Width = 1200, Height = 600 };
        bool _running;

        // dashboard parts
        TextBlock _dClock = null!, _dSeconds = null!, _dDate = null!, _dTitle = null!, _dArtist = null!, _dSource = null!, _dPos = null!, _dDur = null!, _dNet = null!;
        Image _dArt = null!;
        TextBlock _dArtPlaceholder = null!;
        Border _dBar = null!;
        readonly Dictionary<string, (RingGauge g, TextBlock value, TextBlock sub)> _gauges = new();
        Sparkline _cpuLine = null!, _gpuLine = null!;

        // now playing parts
        TextBlock _nTitle = null!, _nArtist = null!, _nAlbum = null!, _nSource = null!, _nPos = null!, _nDur = null!, _nClock = null!, _nStats = null!;
        Image _nArt = null!;
        TextBlock _nArtPlaceholder = null!;
        Border _nBar = null!;

        // clock parts
        TextBlock _cClock = null!, _cDate = null!, _cMedia = null!;

        public AmbientView(AppConfig cfg)
        {
            _cfg = cfg;
            Background = Theme.Brush(Color.FromRgb(0x07, 0x08, 0x0D));
            ClipToBounds = true;
            RenderOptions.SetBitmapScalingMode(_artBackdrop, BitmapScalingMode.HighQuality); // a tiny image stretched = free blur

            BuildBlobs();
            Children.Add(new Viewbox { Child = _blobs, Stretch = Stretch.UniformToFill });
            Children.Add(_artBackdrop);
            Children.Add(new Rectangle
            {
                Fill = new LinearGradientBrush(Color.FromArgb(120, 0, 0, 0), Color.FromArgb(210, 0, 0, 0), 0),
            });

            BuildDashboard();
            BuildNowPlaying();
            BuildClock();
            var layers = new Grid();
            layers.Children.Add(_dashboard);
            layers.Children.Add(_nowPlaying);
            layers.Children.Add(_clockOnly);
            Children.Add(new Viewbox { Child = layers, Stretch = Stretch.Uniform });
            Children.Add(_dim);
            ApplyConfig(cfg);
        }

        public void ApplyConfig(AppConfig cfg)
        {
            _cfg = cfg;
            _dim.Opacity = cfg.AmbientDim;
        }

        static TextBlock T(double size, FontWeight weight, byte alpha = 255, Color? color = null) => new()
        {
            FontFamily = Theme.UiFont, FontSize = size, FontWeight = weight,
            Foreground = Theme.Brush(Theme.WithAlpha(color ?? Colors.White, alpha)),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        void BuildBlobs()
        {
            var accent = Theme.Accent(_cfg);
            (Color c, double x, double y, double r, double dx, double dy, double s)[] blobs =
            {
                (accent, 120, -80, 420, 220, 120, 26),
                (CpuColor, 760, 260, 380, -260, -140, 31),
                (RamColor, 420, 340, 300, 180, -160, 23),
            };
            foreach (var b in blobs)
            {
                var brush = new RadialGradientBrush(Theme.WithAlpha(b.c, 110), Theme.WithAlpha(b.c, 0));
                var e = new Ellipse { Width = b.r * 2, Height = b.r * 2, Fill = brush };
                var t = new TranslateTransform();
                e.RenderTransform = t;
                Canvas.SetLeft(e, b.x - b.r / 2); Canvas.SetTop(e, b.y - b.r / 2);
                _blobs.Children.Add(e);
                _blobMotion.Add((t, b.dx, b.dy, b.s));
            }
        }

        static Border Card(UIElement child, double radius = 28) => new()
        {
            Background = Theme.Brush(Color.FromArgb(22, 255, 255, 255)),
            BorderBrush = Theme.Brush(Color.FromArgb(30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Child = child,
        };

        static (Grid host, Border bar) ProgressBar(double width, double height)
        {
            var host = new Grid { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Left };
            host.Children.Add(new Border { Background = Theme.Brush(Color.FromArgb(45, 255, 255, 255)), CornerRadius = new CornerRadius(height / 2) });
            var bar = new Border
            {
                Width = 0, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(height / 2),
                Background = new LinearGradientBrush(CpuColor, GpuColor, 0),
            };
            host.Children.Add(bar);
            return (host, bar);
        }

        static Grid ArtFrame(double size, out Image img, out TextBlock placeholder)
        {
            var g = new Grid { Width = size, Height = size };
            g.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(size * 0.08),
                Background = new LinearGradientBrush(Color.FromRgb(0x2A, 0x2D, 0x45), Color.FromRgb(0x15, 0x16, 0x22), 45),
                Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.6, Color = Colors.Black },
            });
            placeholder = new TextBlock
            {
                Text = "", FontFamily = Theme.IconFont, FontSize = size * 0.38, Foreground = Theme.Brush(Color.FromArgb(120, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            g.Children.Add(placeholder);
            img = new Image { Stretch = Stretch.UniformToFill, Clip = new RectangleGeometry(new Rect(0, 0, size, size), size * 0.08, size * 0.08) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            g.Children.Add(img);
            return g;
        }

        void BuildDashboard()
        {
            // left: clock + now playing
            var left = new Grid { Width = 520, Margin = new Thickness(44, 36, 0, 36), HorizontalAlignment = HorizontalAlignment.Left };
            var clockRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            _dClock = T(150, FontWeights.Bold);
            _dSeconds = T(44, FontWeights.SemiBold, 150);
            _dSeconds.Margin = new Thickness(10, 0, 0, 34);
            _dSeconds.VerticalAlignment = VerticalAlignment.Bottom;
            clockRow.Children.Add(_dClock); clockRow.Children.Add(_dSeconds);
            left.Children.Add(clockRow);
            _dDate = T(30, FontWeights.Normal, 170);
            _dDate.Margin = new Thickness(6, 186, 0, 0);
            _dDate.VerticalAlignment = VerticalAlignment.Top;
            left.Children.Add(_dDate);

            var np = new Grid { Margin = new Thickness(20) };
            np.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176) });
            np.ColumnDefinitions.Add(new ColumnDefinition());
            var art = ArtFrame(156, out _dArt, out _dArtPlaceholder);
            art.HorizontalAlignment = HorizontalAlignment.Left;
            np.Children.Add(art);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(info, 1);
            _dSource = T(16, FontWeights.SemiBold, 150, CpuColor);
            _dTitle = T(30, FontWeights.Bold);
            _dArtist = T(22, FontWeights.Normal, 190);
            info.Children.Add(_dSource); info.Children.Add(_dTitle); info.Children.Add(_dArtist);
            var (barHost, bar) = ProgressBar(300, 6);
            _dBar = bar;
            barHost.Margin = new Thickness(0, 16, 0, 6);
            info.Children.Add(barHost);
            var times = new Grid { Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
            _dPos = T(15, FontWeights.Normal, 150);
            _dDur = T(15, FontWeights.Normal, 150);
            _dDur.HorizontalAlignment = HorizontalAlignment.Right;
            times.Children.Add(_dPos); times.Children.Add(_dDur);
            info.Children.Add(times);
            np.Children.Add(info);
            var npCard = Card(np);
            npCard.VerticalAlignment = VerticalAlignment.Bottom;
            npCard.Height = 196;
            left.Children.Add(npCard);
            _dashboard.Children.Add(left);

            // right: gauges + history graph
            var right = new Grid { Width = 560, Margin = new Thickness(0, 36, 44, 36), HorizontalAlignment = HorizontalAlignment.Right };
            var gaugeRow = new UniformGrid { Columns = 4, VerticalAlignment = VerticalAlignment.Top, Height = 250 };
            foreach (var (name, color) in new[] { ("CPU", CpuColor), ("GPU", GpuColor), ("RAM", RamColor), ("VRAM", VramColor) })
            {
                var cell = new Grid();
                var g = new RingGauge { Width = 122, Height = 122, Color = color, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0) };
                cell.Children.Add(g);
                var val = T(30, FontWeights.Bold); val.HorizontalAlignment = HorizontalAlignment.Center; val.VerticalAlignment = VerticalAlignment.Top; val.Margin = new Thickness(0, 50, 0, 0);
                cell.Children.Add(val);
                var lbl = T(20, FontWeights.SemiBold, 255, color); lbl.Text = name; lbl.HorizontalAlignment = HorizontalAlignment.Center; lbl.VerticalAlignment = VerticalAlignment.Top; lbl.Margin = new Thickness(0, 140, 0, 0);
                cell.Children.Add(lbl);
                var sub = T(16, FontWeights.Normal, 160); sub.HorizontalAlignment = HorizontalAlignment.Center; sub.VerticalAlignment = VerticalAlignment.Top; sub.Margin = new Thickness(0, 168, 0, 0);
                cell.Children.Add(sub);
                gaugeRow.Children.Add(cell);
                _gauges[name] = (g, val, sub);
            }
            right.Children.Add(gaugeRow);

            var graph = new Grid { Margin = new Thickness(22, 18, 22, 18) };
            _cpuLine = new Sparkline { Color = CpuColor, Capacity = StatsService.HistoryLength, Margin = new Thickness(0, 34, 0, 0) };
            _gpuLine = new Sparkline { Color = GpuColor, Capacity = StatsService.HistoryLength, Margin = new Thickness(0, 34, 0, 0) };
            graph.Children.Add(_gpuLine);
            graph.Children.Add(_cpuLine);
            var legend = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var l1 = T(17, FontWeights.SemiBold, 255, CpuColor); l1.Text = "● CPU   ";
            var l2 = T(17, FontWeights.SemiBold, 255, GpuColor); l2.Text = "● GPU";
            legend.Children.Add(l1); legend.Children.Add(l2);
            graph.Children.Add(legend);
            _dNet = T(17, FontWeights.Normal, 170);
            _dNet.HorizontalAlignment = HorizontalAlignment.Right; _dNet.VerticalAlignment = VerticalAlignment.Top;
            graph.Children.Add(_dNet);
            var graphCard = Card(graph);
            graphCard.Height = 260; graphCard.VerticalAlignment = VerticalAlignment.Bottom;
            right.Children.Add(graphCard);
            _dashboard.Children.Add(right);
        }

        void BuildNowPlaying()
        {
            var art = ArtFrame(430, out _nArt, out _nArtPlaceholder);
            art.HorizontalAlignment = HorizontalAlignment.Left; art.VerticalAlignment = VerticalAlignment.Center;
            art.Margin = new Thickness(70, 0, 0, 0);
            _nowPlaying.Children.Add(art);

            var info = new StackPanel { Width = 580, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(560, 0, 0, 0) };
            _nSource = T(20, FontWeights.SemiBold, 200, CpuColor);
            _nTitle = T(56, FontWeights.Bold); _nTitle.TextWrapping = TextWrapping.Wrap; _nTitle.MaxHeight = 150;
            _nArtist = T(32, FontWeights.Normal, 210);
            _nAlbum = T(22, FontWeights.Normal, 140);
            _nArtist.Margin = new Thickness(0, 6, 0, 0);
            info.Children.Add(_nSource); info.Children.Add(_nTitle); info.Children.Add(_nArtist); info.Children.Add(_nAlbum);
            var (host, bar) = ProgressBar(560, 8);
            _nBar = bar; host.Margin = new Thickness(0, 30, 0, 8);
            info.Children.Add(host);
            var times = new Grid { Width = 560, HorizontalAlignment = HorizontalAlignment.Left };
            _nPos = T(18, FontWeights.Normal, 160); _nDur = T(18, FontWeights.Normal, 160); _nDur.HorizontalAlignment = HorizontalAlignment.Right;
            times.Children.Add(_nPos); times.Children.Add(_nDur);
            info.Children.Add(times);
            _nowPlaying.Children.Add(info);

            _nClock = T(40, FontWeights.SemiBold, 220);
            _nClock.HorizontalAlignment = HorizontalAlignment.Right; _nClock.VerticalAlignment = VerticalAlignment.Top; _nClock.Margin = new Thickness(0, 26, 40, 0);
            _nowPlaying.Children.Add(_nClock);
            _nStats = T(18, FontWeights.Normal, 160);
            _nStats.HorizontalAlignment = HorizontalAlignment.Right; _nStats.VerticalAlignment = VerticalAlignment.Bottom; _nStats.Margin = new Thickness(0, 0, 40, 26);
            _nowPlaying.Children.Add(_nStats);
        }

        void BuildClock()
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            _cClock = T(250, FontWeights.Bold); _cClock.HorizontalAlignment = HorizontalAlignment.Center;
            _cClock.Effect = new DropShadowEffect { BlurRadius = 60, ShadowDepth = 0, Opacity = 0.5, Color = Theme.Accent(_cfg) };
            _cDate = T(44, FontWeights.Normal, 190); _cDate.HorizontalAlignment = HorizontalAlignment.Center; _cDate.Margin = new Thickness(0, -20, 0, 0);
            _cMedia = T(26, FontWeights.Normal, 160); _cMedia.HorizontalAlignment = HorizontalAlignment.Center; _cMedia.Margin = new Thickness(0, 40, 0, 0);
            sp.Children.Add(_cClock); sp.Children.Add(_cDate); sp.Children.Add(_cMedia);
            _clockOnly.Children.Add(sp);
        }

        // ---- lifecycle ----
        public void Start()
        {
            if (_running) return;
            _running = true;
            if (_cfg.Animations != AnimationLevel.Full) return;
            foreach (var (t, dx, dy, secs) in _blobMotion)
            {
                var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
                var ax = new DoubleAnimation(0, dx, TimeSpan.FromSeconds(secs)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
                var ay = new DoubleAnimation(0, dy, TimeSpan.FromSeconds(secs * 0.77)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
                Timeline.SetDesiredFrameRate(ax, 24);
                Timeline.SetDesiredFrameRate(ay, 24);
                t.BeginAnimation(TranslateTransform.XProperty, ax);
                t.BeginAnimation(TranslateTransform.YProperty, ay);
            }
        }

        /// <summary>Stop background animations so the hidden screensaver costs nothing while you game.</summary>
        public void Stop()
        {
            _running = false;
            foreach (var (t, _, _, _) in _blobMotion)
            {
                t.BeginAnimation(TranslateTransform.XProperty, null);
                t.BeginAnimation(TranslateTransform.YProperty, null);
            }
        }

        public void Update(StatsSnapshot s, NowPlaying np, DateTime now)
        {
            var style = _cfg.AmbientStyle;
            if (style == AmbientStyle.Auto) style = np.HasMedia && np.IsPlaying ? AmbientStyle.NowPlaying : AmbientStyle.Dashboard;
            _dashboard.Visibility = style == AmbientStyle.Dashboard ? Visibility.Visible : Visibility.Collapsed;
            _nowPlaying.Visibility = style == AmbientStyle.NowPlaying ? Visibility.Visible : Visibility.Collapsed;
            _clockOnly.Visibility = style == AmbientStyle.Clock ? Visibility.Visible : Visibility.Collapsed;

            SetBackdrop(style == AmbientStyle.NowPlaying ? np.ArtTiny : null);
            string clock = Theme.Clock(now, _cfg.Clock24h);
            string date = now.ToString("dddd d MMMM");
            double ratio = np.Duration.TotalSeconds > 0 ? Math.Clamp(np.LivePosition.TotalSeconds / np.Duration.TotalSeconds, 0, 1) : 0;
            var lvl = _cfg.Animations;

            switch (style)
            {
                case AmbientStyle.Dashboard:
                    _dClock.Text = clock;
                    _dSeconds.Text = now.ToString("ss");
                    _dDate.Text = date;
                    SetArt(_dArt, _dArtPlaceholder, np.Art);
                    _dSource.Text = np.HasMedia ? (np.IsPlaying ? "NOW PLAYING" : "PAUSED") + (np.Source != "" ? " · " + np.Source.ToUpperInvariant() : "") : "MUSIC";
                    _dTitle.Text = np.HasMedia ? np.Title : "Nothing playing";
                    _dArtist.Text = np.HasMedia ? np.Artist : "Start something in Spotify or your browser";
                    _dPos.Text = np.Duration > TimeSpan.Zero ? Theme.Time(np.LivePosition) : "";
                    _dDur.Text = np.Duration > TimeSpan.Zero ? Theme.Time(np.Duration) : "";
                    Theme.Animate(_dBar, WidthProperty, 300 * ratio, 900, lvl, new LinearEase());

                    SetGauge("CPU", s.Cpu, $"{s.Cpu:0}%", "");
                    SetGauge("GPU", s.Gpu, s.Gpu < 0 ? "n/a" : $"{s.Gpu:0}%", s.GpuTemp >= 0 ? $"{s.GpuTemp:0}°C" : "");
                    SetGauge("RAM", s.Ram, $"{s.Ram:0}%", $"{s.RamUsedGb:0.0} / {s.RamTotalGb:0} GB");
                    SetGauge("VRAM", s.Vram, s.Vram < 0 ? "n/a" : $"{s.Vram:0}%", s.VramTotalGb > 0 ? $"{s.VramUsedGb:0.0} / {s.VramTotalGb:0} GB" : "");
                    _cpuLine.Values = s.CpuHistory; _cpuLine.InvalidateVisual();
                    _gpuLine.Values = s.GpuHistory; _gpuLine.InvalidateVisual();
                    _dNet.Text = $"↓ {StatsService.FormatRate(s.NetDownBps)}   ↑ {StatsService.FormatRate(s.NetUpBps)}";
                    break;

                case AmbientStyle.NowPlaying:
                    SetArt(_nArt, _nArtPlaceholder, np.Art);
                    _nSource.Text = np.HasMedia ? (np.IsPlaying ? "NOW PLAYING" : "PAUSED") + (np.Source != "" ? " · " + np.Source.ToUpperInvariant() : "") : "";
                    _nTitle.Text = np.HasMedia ? np.Title : "Nothing playing";
                    _nArtist.Text = np.Artist;
                    _nAlbum.Text = np.Album;
                    _nPos.Text = np.Duration > TimeSpan.Zero ? Theme.Time(np.LivePosition) : "";
                    _nDur.Text = np.Duration > TimeSpan.Zero ? "-" + Theme.Time(np.Duration - np.LivePosition) : "";
                    Theme.Animate(_nBar, WidthProperty, 560 * ratio, 900, lvl, new LinearEase());
                    _nClock.Text = clock;
                    _nStats.Text = $"CPU {s.Cpu:0}%   ·   GPU {(s.Gpu < 0 ? "n/a" : $"{s.Gpu:0}%")}{(s.GpuTemp >= 0 ? $" {s.GpuTemp:0}°C" : "")}   ·   RAM {s.Ram:0}%";
                    break;

                case AmbientStyle.Clock:
                    _cClock.Text = clock;
                    _cDate.Text = date;
                    _cMedia.Text = np.HasMedia ? $"{(np.IsPlaying ? "▶" : "❚❚")}  {np.Title} — {np.Artist}" : "";
                    break;
            }
        }

        void SetGauge(string key, double v, string text, string sub)
        {
            var (g, val, s) = _gauges[key];
            g.Unknown = v < 0;
            g.SetAnimated(Math.Max(0, v), _cfg.Animations);
            val.Text = text;
            s.Text = sub;
        }

        void SetArt(Image img, TextBlock placeholder, System.Windows.Media.Imaging.BitmapSource? art)
        {
            placeholder.Visibility = art == null ? Visibility.Visible : Visibility.Collapsed;
            if (img.Source == art) return;
            img.Source = art;
            if (art != null && _cfg.Animations != AnimationLevel.Off)
            {
                img.Opacity = 0;
                Theme.Animate(img, OpacityProperty, 1, 600, _cfg.Animations);
            }
        }

        void SetBackdrop(System.Windows.Media.Imaging.BitmapSource? art)
        {
            if (_artBackdrop.Source == art) return;
            _artBackdrop.Source = art;
            Theme.Animate(_artBackdrop, OpacityProperty, art == null ? 0 : 0.6, 900, _cfg.Animations);
        }
    }
}
