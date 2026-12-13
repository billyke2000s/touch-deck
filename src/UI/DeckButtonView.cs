using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using TouchDeck.Core;
using TouchDeck.Services;

namespace TouchDeck.UI
{
    /// <summary>One key on the deck. Content is laid out on a 200×200 canvas inside a Viewbox,
    /// so it looks the same at any resolution or Windows scaling.</summary>
    public sealed class DeckButtonView : Grid
    {
        public int Row { get; }
        public int Col { get; }
        public ButtonConfig? Config { get; private set; }

        readonly Border _face = new();
        readonly Grid _faceContent = new() { ClipToBounds = true };
        readonly Canvas _ripples = new() { IsHitTestVisible = false };
        readonly ScaleTransform _scale = new(1, 1);
        AppConfig _cfg = new();
        Color _color;

        // live tile parts
        TextBlock? _clock, _clockSub, _gaugeValue, _gaugeSub;
        RingGauge? _gauge;
        Image? _art;
        TextBlock? _npTitle, _npArtist, _npIcon;
        Border? _npBar;
        Grid? _npBarHost;
        Ellipse? _stateDot;
        bool _active;

        public DeckButtonView(int row, int col)
        {
            Row = row; Col = col;
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = _scale;
            _face.Child = _faceContent;
            Children.Add(_face);
            _faceContent.Children.Add(_ripples);
            SizeChanged += (_, _) => Relayout();
        }

        void Relayout()
        {
            double m = Math.Max(2, Math.Min(ActualWidth, ActualHeight) * 0.035);
            _face.Margin = new Thickness(m);
            double r = Math.Min(ActualWidth, ActualHeight) * 0.12;
            _face.CornerRadius = new CornerRadius(r);
            double w = Math.Max(0, ActualWidth - 2 * m), h = Math.Max(0, ActualHeight - 2 * m);
            _faceContent.Clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
        }

        public void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b;
            _cfg = cfg;
            _clock = _clockSub = _gaugeValue = _gaugeSub = _npTitle = _npArtist = _npIcon = null;
            _gauge = null; _art = null; _npBar = null; _npBarHost = null; _stateDot = null; _active = false;
            _faceContent.Children.Clear();
            _face.Effect = null;

            if (b == null)
            {
                _face.Background = Theme.Brush(Color.FromArgb(10, 255, 255, 255));
                _face.BorderBrush = Theme.Brush(Color.FromArgb(18, 255, 255, 255));
                _face.BorderThickness = new Thickness(1);
                _faceContent.Children.Add(_ripples);
                return;
            }

            _color = Theme.Parse(b.Color, Theme.Accent(cfg));
            _face.Background = new LinearGradientBrush(Theme.Mix(_color, Theme.Bg, 0.45), Theme.Mix(_color, Theme.Bg, 0.78), 90);
            _face.BorderBrush = Theme.Brush(Theme.WithAlpha(Theme.Mix(_color, Colors.White, 0.3), 110));
            _face.BorderThickness = new Thickness(1.2);

            // glossy highlight on the top half
            _faceContent.Children.Add(new Border
            {
                IsHitTestVisible = false,
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(34, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.5),
                }, 90),
            });

            switch (b.Tile)
            {
                case TileKind.Clock: BuildClock(); break;
                case TileKind.Cpu: BuildGauge("CPU", Color.FromRgb(0x00, 0xC2, 0xFF)); break;
                case TileKind.Gpu: BuildGauge("GPU", Color.FromRgb(0x9B, 0x6B, 0xFF)); break;
                case TileKind.Ram: BuildGauge("RAM", Color.FromRgb(0xFF, 0x5C, 0x93)); break;
                case TileKind.NowPlaying: BuildNowPlaying(); break;
                default: BuildNormal(b); break;
            }

            if (b.Action is ActionType.ObsToggleStream or ActionType.ObsToggleRecord or ActionType.ObsToggleMute or ActionType.ObsScene)
            {
                _stateDot = new Ellipse
                {
                    Width = 14, Height = 14, Fill = Theme.Brush(Color.FromRgb(0xFF, 0x3B, 0x4E)), Opacity = 0,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 16, 16, 0),
                };
                _faceContent.Children.Add(Wrap200(_stateDot));
            }
            _faceContent.Children.Add(_ripples);
        }

        static Viewbox Wrap200(UIElement content)
        {
            var g = new Grid { Width = 200, Height = 200 };
            g.Children.Add(content);
            return new Viewbox { Child = g, Stretch = Stretch.Uniform, IsHitTestVisible = false };
        }

        void BuildNormal(ButtonConfig b)
        {
            var g = new Grid { Width = 200, Height = 200 };
            bool hasLabel = !string.IsNullOrWhiteSpace(b.Label);
            var icon = Theme.BuildIcon(b.Icon, Colors.White, hasLabel ? 74 : 96);
            if (icon != null)
            {
                icon.Margin = hasLabel ? new Thickness(10, 22, 10, 62) : new Thickness(10);
                icon.VerticalAlignment = VerticalAlignment.Center;
                icon.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.55, Color = _color };
                g.Children.Add(icon);
            }
            if (hasLabel)
            {
                g.Children.Add(new TextBlock
                {
                    Text = b.Label, FontFamily = Theme.UiFont, FontWeight = FontWeights.SemiBold,
                    FontSize = icon != null ? 24 : 34, Foreground = Theme.Brush(Color.FromArgb(235, 255, 255, 255)),
                    TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxHeight = icon != null ? 64 : 180, Margin = new Thickness(12, 0, 12, icon != null ? 16 : 0),
                    VerticalAlignment = icon != null ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                });
            }
            _faceContent.Children.Add(new Viewbox { Child = g, Stretch = Stretch.Uniform, IsHitTestVisible = false });
        }

        void BuildClock()
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _clock = new TextBlock { FontFamily = Theme.UiFont, FontWeight = FontWeights.Bold, FontSize = 66, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
            _clockSub = new TextBlock { FontFamily = Theme.UiFont, FontSize = 22, Foreground = Theme.Brush(Color.FromArgb(180, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(_clock); sp.Children.Add(_clockSub);
            _faceContent.Children.Add(Wrap200(sp));
            UpdateClock(DateTime.Now);
        }

        void BuildGauge(string name, Color c)
        {
            var g = new Grid();
            _gauge = new RingGauge { Width = 160, Height = 160, Color = c, Margin = new Thickness(0, 8, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            g.Children.Add(_gauge);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            _gaugeValue = new TextBlock { Text = "–", FontFamily = Theme.UiFont, FontWeight = FontWeights.Bold, FontSize = 42, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
            _gaugeSub = new TextBlock { Text = "", FontFamily = Theme.UiFont, FontSize = 17, Foreground = Theme.Brush(Color.FromArgb(170, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(_gaugeValue); sp.Children.Add(_gaugeSub);
            g.Children.Add(sp);
            g.Children.Add(new TextBlock
            {
                Text = name, FontFamily = Theme.UiFont, FontWeight = FontWeights.SemiBold, FontSize = 22, Foreground = Theme.Brush(c),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8),
            });
            _faceContent.Children.Add(Wrap200(g));
        }

        void BuildNowPlaying()
        {
            _art = new Image { Stretch = Stretch.UniformToFill, Opacity = 0.9, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(_art, BitmapScalingMode.HighQuality);
            _faceContent.Children.Add(_art);
            _faceContent.Children.Add(new Border
            {
                IsHitTestVisible = false,
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.25),
                    new GradientStop(Color.FromArgb(220, 0, 0, 0), 1.0),
                }, 90),
            });
            var g = new Grid();
            _npIcon = new TextBlock { Text = "", FontFamily = Theme.IconFont, FontSize = 64, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 40), Opacity = 0.9 };
            g.Children.Add(_npIcon);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 14, 22) };
            _npTitle = new TextBlock { FontFamily = Theme.UiFont, FontWeight = FontWeights.Bold, FontSize = 22, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
            _npArtist = new TextBlock { FontFamily = Theme.UiFont, FontSize = 17, Foreground = Theme.Brush(Color.FromArgb(190, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis };
            sp.Children.Add(_npTitle); sp.Children.Add(_npArtist);
            g.Children.Add(sp);
            _npBarHost = new Grid { Height = 5, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 14, 10), Background = Theme.Brush(Color.FromArgb(50, 255, 255, 255)) };
            _npBar = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Background = Theme.Brush(_color), CornerRadius = new CornerRadius(2) };
            _npBarHost.Children.Add(_npBar);
            g.Children.Add(_npBarHost);
            _faceContent.Children.Add(Wrap200(g));
        }

        void UpdateClock(DateTime now)
        {
            if (_clock == null || _clockSub == null) return;
            _clock.Text = Theme.Clock(now, _cfg.Clock24h);
            _clockSub.Text = now.ToString("ddd d MMM");
        }

        public void UpdateLive(StatsSnapshot s, NowPlaying np, ObsClient obs, DateTime now)
        {
            if (Config == null) return;
            switch (Config.Tile)
            {
                case TileKind.Clock: UpdateClock(now); break;
                case TileKind.Cpu: SetGauge(s.Cpu, $"{s.Cpu:0}%", ""); break;
                case TileKind.Gpu:
                    SetGauge(s.Gpu, s.Gpu < 0 ? "n/a" : $"{s.Gpu:0}%", s.GpuTemp >= 0 ? $"{s.GpuTemp:0}°C" : "");
                    break;
                case TileKind.Ram: SetGauge(s.Ram, $"{s.Ram:0}%", $"{s.RamUsedGb:0.0}/{s.RamTotalGb:0} GB"); break;
                case TileKind.NowPlaying: UpdateNowPlaying(np); break;
            }
            UpdateObsState(obs);
        }

        void SetGauge(double v, string text, string sub)
        {
            if (_gauge == null) return;
            _gauge.Unknown = v < 0;
            _gauge.SetAnimated(Math.Max(0, v), _cfg.Animations);
            if (_gaugeValue != null) _gaugeValue.Text = text;
            if (_gaugeSub != null) _gaugeSub.Text = sub;
        }

        public void UpdateNowPlaying(NowPlaying np)
        {
            if (_art == null) return;
            if (_art.Source != np.Art) _art.Source = np.Art;
            if (_npTitle != null) _npTitle.Text = np.HasMedia ? np.Title : "Nothing playing";
            if (_npArtist != null) _npArtist.Text = np.HasMedia ? np.Artist : "Tap to play";
            if (_npIcon != null)
            {
                _npIcon.Visibility = np.Art == null || !np.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
                _npIcon.Text = np.HasMedia && !np.IsPlaying ? "" : ""; // play icon when paused
            }
            if (_npBar != null)
            {
                double ratio = np.Duration.TotalSeconds > 0 ? np.LivePosition.TotalSeconds / np.Duration.TotalSeconds : 0;
                _npBar.Width = Math.Clamp(ratio, 0, 1) * 172;
            }
        }

        void UpdateObsState(ObsClient obs)
        {
            if (Config == null || _stateDot == null) return;
            bool active = obs.Connected && Config.Action switch
            {
                ActionType.ObsToggleStream => obs.Streaming,
                ActionType.ObsToggleRecord => obs.Recording,
                ActionType.ObsScene => string.Equals(obs.CurrentScene, Config.Value, StringComparison.Ordinal),
                ActionType.ObsToggleMute => obs.InputMuted.TryGetValue(Config.Value, out var m) && m,
                _ => false,
            };
            if (active == _active) return;
            _active = active;

            bool pulse = Config.Action is ActionType.ObsToggleStream or ActionType.ObsToggleRecord;
            _stateDot.Fill = Theme.Brush(Config.Action == ActionType.ObsScene ? Color.FromRgb(0x2E, 0xD4, 0x7A) : Color.FromRgb(0xFF, 0x3B, 0x4E));
            _stateDot.BeginAnimation(OpacityProperty, null);
            if (active && pulse && _cfg.Animations != AnimationLevel.Off)
            {
                var a = new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(a, 20); // keep it cheap while you're gaming
                _stateDot.BeginAnimation(OpacityProperty, a);
            }
            else _stateDot.Opacity = active ? 1 : 0;

            _face.BorderThickness = new Thickness(active ? 3 : 1.2);
            _face.BorderBrush = active
                ? Theme.Brush(Config.Action == ActionType.ObsScene ? Color.FromRgb(0x2E, 0xD4, 0x7A) : Color.FromRgb(0xFF, 0x3B, 0x4E))
                : Theme.Brush(Theme.WithAlpha(Theme.Mix(_color, Colors.White, 0.3), 110));
        }

        // ---- touch feedback ----
        public void PressDown(Point local)
        {
            var lvl = _cfg.Animations;
            Theme.Animate(_scale, ScaleTransform.ScaleXProperty, 0.93, 90, lvl);
            Theme.Animate(_scale, ScaleTransform.ScaleYProperty, 0.93, 90, lvl);
            if (lvl != AnimationLevel.Full || Config == null) return;

            // ripple from the touch point
            var p = TranslatePoint(local, _faceContent);
            double size = Math.Max(_faceContent.ActualWidth, _faceContent.ActualHeight) * 2.4;
            var st = new ScaleTransform(0.05, 0.05);
            var ripple = new Ellipse
            {
                Width = size, Height = size, Fill = Theme.Brush(Color.FromArgb(90, 255, 255, 255)),
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = st,
            };
            Canvas.SetLeft(ripple, p.X - size / 2);
            Canvas.SetTop(ripple, p.Y - size / 2);
            _ripples.Children.Add(ripple);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            var grow = new DoubleAnimation(1, TimeSpan.FromMilliseconds(520)) { EasingFunction = ease };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(560)) { EasingFunction = ease };
            fade.Completed += (_, _) => _ripples.Children.Remove(ripple);
            ripple.BeginAnimation(OpacityProperty, fade);
        }

        public void PressRelease()
        {
            var lvl = _cfg.Animations;
            var ease = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut };
            Theme.Animate(_scale, ScaleTransform.ScaleXProperty, 1, 260, lvl, ease);
            Theme.Animate(_scale, ScaleTransform.ScaleYProperty, 1, 260, lvl, ease);
            if (Config != null && lvl != AnimationLevel.Off)
            {
                // quick glow flash
                var glow = new Border { Background = Theme.Brush(Theme.WithAlpha(Theme.Mix(_color, Colors.White, 0.5), 120)), IsHitTestVisible = false };
                _faceContent.Children.Add(glow);
                var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(lvl == AnimationLevel.Full ? 380 : 180));
                a.Completed += (_, _) => _faceContent.Children.Remove(glow);
                glow.BeginAnimation(OpacityProperty, a);
            }
        }

        public void PressCancel() => PressReleaseScaleOnly();

        void PressReleaseScaleOnly()
        {
            Theme.Animate(_scale, ScaleTransform.ScaleXProperty, 1, 160, _cfg.Animations);
            Theme.Animate(_scale, ScaleTransform.ScaleYProperty, 1, 160, _cfg.Animations);
        }

        /// <summary>Feedback when a long-press opens the editor.</summary>
        public void LongPressFlash()
        {
            PressReleaseScaleOnly();
            var ring = new Border
            {
                BorderBrush = Theme.Brush(Theme.Accent(_cfg)), BorderThickness = new Thickness(4),
                CornerRadius = _face.CornerRadius, IsHitTestVisible = false,
            };
            _faceContent.Children.Add(ring);
            var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(700));
            a.Completed += (_, _) => _faceContent.Children.Remove(ring);
            if (_cfg.Animations == AnimationLevel.Off) { _faceContent.Children.Remove(ring); return; }
            ring.BeginAnimation(OpacityProperty, a);
        }
    }
}
