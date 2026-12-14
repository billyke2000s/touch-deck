using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using TouchDeck.Core;
using TouchDeck.Services;

namespace TouchDeck.UI
{
    /// <summary>A key (button). Can also show a compact live face: clock, CPU/GPU/RAM gauge or now playing.</summary>
    public sealed class KeyView : TileView
    {
        TextBlock? _clock, _clockSub, _gaugeValue, _gaugeSub;
        RingGauge? _gauge;
        Image? _art;
        TextBlock? _npTitle, _npArtist, _npIcon;
        Border? _npBar;
        Ellipse? _stateDot;
        Line? _muteSlash;
        bool _active;

        // swipe-to-change-volume overlay
        Border? _volOverlay, _volFill;
        TextBlock? _volText;
        float _volStart;

        public KeyView(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b;
            Cfg = cfg;
            _clock = _clockSub = _gaugeValue = _gaugeSub = _npTitle = _npArtist = _npIcon = _volText = null;
            _gauge = null; _art = null; _npBar = null; _stateDot = null; _muteSlash = null; _active = false; _volOverlay = _volFill = null;
            FaceContent.Children.Clear();
            Face.Effect = null;
            if (b == null) { SetFaceStyle(Colors.Gray, empty: true); return; }

            bool on = b.IsToggle && b.ToggleOn;
            KeyState? st = b.Action == ActionType.Cycle && b.States.Count > 0 ? b.States[Math.Clamp(b.StateIndex, 0, b.States.Count - 1)] : null;
            var colorText = st != null && !string.IsNullOrWhiteSpace(st.Color) ? st.Color : on && !string.IsNullOrWhiteSpace(b.OnColor) ? b.OnColor : b.Color;
            SetFaceStyle(Theme.Parse(colorText, Theme.Accent(cfg)));
            AddGloss();

            switch (b.Tile)
            {
                case TileKind.Clock: BuildClock(); break;
                case TileKind.Cpu: BuildGauge("CPU", Color.FromRgb(0x00, 0xC2, 0xFF)); break;
                case TileKind.Gpu: BuildGauge("GPU", Color.FromRgb(0x9B, 0x6B, 0xFF)); break;
                case TileKind.Ram: BuildGauge("RAM", Color.FromRgb(0xFF, 0x5C, 0x93)); break;
                case TileKind.NowPlaying: BuildNowPlaying(); break;
                default:
                    var label = st != null && st.Label.Length > 0 ? st.Label : on && !string.IsNullOrWhiteSpace(b.OnLabel) ? b.OnLabel : b.Label;
                    var icon = st != null && st.Icon.Length > 0 ? st.Icon : on && !string.IsNullOrWhiteSpace(b.OnIcon) ? b.OnIcon : b.Icon;
                    BuildNormal(label, icon, b);
                    break;
            }

            if (b.Action == ActionType.MicMute && b.Tile == TileKind.Normal)
            {
                // red slash across the icon while the mic is muted
                _muteSlash = new Line
                {
                    X1 = 52, Y1 = 34, X2 = 148, Y2 = 130, Stroke = Theme.Brush(Color.FromRgb(0xFF, 0x3B, 0x4E)), StrokeThickness = 11,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Visibility = Visibility.Collapsed,
                };
                FaceContent.Children.Add(Wrap200(_muteSlash));
            }

            if (b.Action is ActionType.ObsToggleStream or ActionType.ObsToggleRecord or ActionType.ObsToggleMute or ActionType.ObsScene or ActionType.MicMute or ActionType.SceneRole or ActionType.SceneSet
                or ActionType.ObsToggleReplay or ActionType.ObsToggleVirtualCam or ActionType.ObsToggleStudioMode or ActionType.ObsToggleSource or ActionType.ObsToggleFilter || b.IsToggle)
            {
                _stateDot = new Ellipse
                {
                    Width = 14, Height = 14, Fill = Theme.Brush(Color.FromRgb(0xFF, 0x3B, 0x4E)), Opacity = 0,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 16, 16, 0),
                };
                FaceContent.Children.Add(Wrap200(_stateDot));
                if (b.IsToggle) SetState(on, pulse: false, green: true);
            }

            if (st != null && b.States.Count > 1)
            {
                // little dots showing which state the cycle key is in
                var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0) };
                for (int i = 0; i < b.States.Count; i++)
                    dots.Children.Add(new Ellipse { Width = 9, Height = 9, Margin = new Thickness(3, 0, 3, 0), Fill = Theme.Brush(i == b.StateIndex ? Colors.White : Color.FromArgb(80, 255, 255, 255)) });
                FaceContent.Children.Add(Wrap200(dots));
            }

            // small corner badge for folders / swipe-volume keys
            string? badge = b.Action == ActionType.OpenFolder ? "" : b.SwipeVolume ? "" : b.Action == ActionType.Macro ? "" : null;
            if (badge != null)
            {
                FaceContent.Children.Add(Wrap200(new TextBlock
                {
                    Text = badge, FontFamily = Theme.IconFont, FontSize = 18, Opacity = 0.6, Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 14, 0, 0),
                }));
            }
            FaceContent.Children.Add(Ripples);
        }

        static Viewbox Wrap200(UIElement content)
        {
            var g = new Grid { Width = 200, Height = 200 };
            g.Children.Add(content);
            return new Viewbox { Child = g, Stretch = Stretch.Uniform, IsHitTestVisible = false };
        }

        void BuildNormal(string label, string icon, ButtonConfig b)
        {
            var g = new Grid { Width = 200, Height = 200 };
            bool hasLabel = !string.IsNullOrWhiteSpace(label);
            FrameworkElement? iconEl = Theme.BuildIcon(icon, Colors.White, hasLabel ? 74 : 96);
            if (iconEl == null && string.IsNullOrWhiteSpace(icon) && b.Action == ActionType.Launch)
            {
                // automatic program icon
                var img = IconCache.Get(b.Value);
                if (img != null) iconEl = new Image { Source = img, Width = hasLabel ? 92 : 120, Height = hasLabel ? 92 : 120 };
            }
            if (iconEl != null)
            {
                iconEl.Margin = hasLabel ? new Thickness(10, 22, 10, 62) : new Thickness(10);
                iconEl.VerticalAlignment = VerticalAlignment.Center;
                iconEl.HorizontalAlignment = HorizontalAlignment.Center;
                if (iconEl is TextBlock)
                    iconEl.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.55, Color = TileColor };
                g.Children.Add(iconEl);
            }
            if (hasLabel)
            {
                g.Children.Add(new TextBlock
                {
                    Text = label, FontFamily = Theme.UiFont, FontWeight = FontWeights.SemiBold,
                    FontSize = iconEl != null ? 24 : 34, Foreground = Theme.Brush(Color.FromArgb(235, 255, 255, 255)),
                    TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxHeight = iconEl != null ? 64 : 180, Margin = new Thickness(12, 0, 12, iconEl != null ? 16 : 0),
                    VerticalAlignment = iconEl != null ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                });
            }
            FaceContent.Children.Add(new Viewbox { Child = g, Stretch = Stretch.Uniform, IsHitTestVisible = false });
        }

        void BuildClock()
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _clock = new TextBlock { FontFamily = Theme.UiFont, FontWeight = FontWeights.Bold, FontSize = 66, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
            _clockSub = new TextBlock { FontFamily = Theme.UiFont, FontSize = 22, Foreground = Theme.Brush(Color.FromArgb(180, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(_clock); sp.Children.Add(_clockSub);
            FaceContent.Children.Add(Wrap200(sp));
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
            FaceContent.Children.Add(Wrap200(g));
        }

        void BuildNowPlaying()
        {
            _art = new Image { Stretch = Stretch.UniformToFill, Opacity = 0.9, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(_art, BitmapScalingMode.HighQuality);
            FaceContent.Children.Add(_art);
            FaceContent.Children.Add(new Border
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
            var barHost = new Grid { Height = 5, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 14, 10), Background = Theme.Brush(Color.FromArgb(50, 255, 255, 255)) };
            _npBar = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Background = Theme.Brush(TileColor), CornerRadius = new CornerRadius(2) };
            barHost.Children.Add(_npBar);
            g.Children.Add(barHost);
            FaceContent.Children.Add(Wrap200(g));
        }

        void UpdateClock(DateTime now)
        {
            if (_clock == null || _clockSub == null) return;
            _clock.Text = Theme.Clock(now, Cfg.Clock24h);
            _clockSub.Text = now.ToString("ddd d MMM");
        }

        public override void UpdateLive(LiveContext c)
        {
            if (Config == null) return;
            var s = c.Stats;
            switch (Config.Tile)
            {
                case TileKind.Clock: UpdateClock(c.Now); break;
                case TileKind.Cpu: SetGauge(s.Cpu, $"{s.Cpu:0}%", ""); break;
                case TileKind.Gpu: SetGauge(s.Gpu, s.Gpu < 0 ? "n/a" : $"{s.Gpu:0}%", s.GpuTemp >= 0 ? $"{s.GpuTemp:0}°C" : ""); break;
                case TileKind.Ram: SetGauge(s.Ram, $"{s.Ram:0}%", $"{s.RamUsedGb:0.0}/{s.RamTotalGb:0} GB"); break;
                case TileKind.NowPlaying: UpdateNowPlaying(c.Media); break;
            }
            UpdateObsState(c.Obs);
        }

        void SetGauge(double v, string text, string sub)
        {
            if (_gauge == null) return;
            _gauge.Unknown = v < 0;
            _gauge.SetAnimated(Math.Max(0, v), Cfg.Animations);
            if (_gaugeValue != null) _gaugeValue.Text = text;
            if (_gaugeSub != null) _gaugeSub.Text = sub;
        }

        void UpdateNowPlaying(NowPlaying np)
        {
            if (_art == null) return;
            if (_art.Source != np.Art) _art.Source = np.Art;
            if (_npTitle != null) _npTitle.Text = np.HasMedia ? np.Title : "Nothing playing";
            if (_npArtist != null) _npArtist.Text = np.HasMedia ? np.Artist : "Tap to play";
            if (_npIcon != null)
            {
                _npIcon.Visibility = np.Art == null || !np.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
                _npIcon.Text = np.HasMedia && !np.IsPlaying ? "" : "";
            }
            if (_npBar != null)
            {
                double ratio = np.Duration.TotalSeconds > 0 ? np.LivePosition.TotalSeconds / np.Duration.TotalSeconds : 0;
                _npBar.Width = Math.Clamp(ratio, 0, 1) * 172;
            }
        }

        void UpdateObsState(ObsClient obs)
        {
            if (Config == null || _stateDot == null || Config.IsToggle) return;
            if (Config.Action == ActionType.SceneSet)
            {
                bool on = string.Equals(Cfg.ActiveSceneSet, Config.Value, StringComparison.OrdinalIgnoreCase);
                if (on != _active) SetState(on, pulse: false, green: true);
                return;
            }
            if (Config.Action == ActionType.MicMute)
            {
                bool muted = AppHost.Audio.MicMuted;
                if (_muteSlash != null) _muteSlash.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
                if (muted != _active) SetState(muted, pulse: false, green: false);
                return;
            }
            bool active = obs.Connected && Config.Action switch
            {
                ActionType.ObsToggleStream => obs.Streaming,
                ActionType.ObsToggleRecord => obs.Recording,
                ActionType.ObsScene => string.Equals(obs.CurrentScene, Config.Value, StringComparison.Ordinal),
                ActionType.SceneRole => AppHost.Scenes.SceneForRole(Config.Value) is { } sc && sc == obs.CurrentScene,
                ActionType.ObsToggleReplay => obs.ReplayActive,
                ActionType.ObsToggleVirtualCam => obs.VirtualCamActive,
                ActionType.ObsToggleStudioMode => obs.StudioMode,
                ActionType.ObsToggleSource => obs.ToggleStates.TryGetValue(Config.Value + "|" + (Config.Args.Length > 0 ? Config.Args : obs.CurrentScene), out var vis) && vis,
                ActionType.ObsToggleFilter => obs.ToggleStates.TryGetValue(Config.Value + "|" + Config.Args, out var fon) && fon,
                ActionType.ObsToggleMute => obs.InputMuted.TryGetValue(Config.Value, out var m) && m,
                _ => false,
            };
            if (active == _active) return;
            SetState(active, pulse: Config.Action is ActionType.ObsToggleStream or ActionType.ObsToggleRecord or ActionType.ObsToggleReplay,
                green: Config.Action is ActionType.ObsScene or ActionType.SceneRole or ActionType.ObsToggleSource or ActionType.ObsToggleFilter or ActionType.ObsToggleVirtualCam or ActionType.ObsToggleStudioMode);
        }

        void SetState(bool active, bool pulse, bool green)
        {
            if (_stateDot == null) return;
            _active = active;
            var col = green ? Color.FromRgb(0x2E, 0xD4, 0x7A) : Color.FromRgb(0xFF, 0x3B, 0x4E);
            _stateDot.Fill = Theme.Brush(col);
            _stateDot.BeginAnimation(OpacityProperty, null);
            if (active && pulse && Cfg.Animations != AnimationLevel.Off)
            {
                var a = new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(a, 20);
                _stateDot.BeginAnimation(OpacityProperty, a);
            }
            else _stateDot.Opacity = active ? 1 : 0;
            Face.BorderThickness = new Thickness(active ? 3 : 1.2);
            Face.BorderBrush = active ? Theme.Brush(col) : Theme.Brush(Theme.WithAlpha(Theme.Mix(TileColor, Colors.White, 0.3), 110));
        }

        // ---------------------------------------------------------------- swipe for volume
        public override bool CapturesDrag(Point local) => Config?.SwipeVolume == true;

        public override void DragMove(Point start, Point local)
        {
            if (Config?.SwipeVolume != true) return;
            var audio = AppHost.Audio;
            if (_volOverlay == null)
            {
                _volStart = audio.MasterVolume;
                _volFill = new Border { VerticalAlignment = VerticalAlignment.Bottom, Background = Theme.Brush(Theme.WithAlpha(Colors.White, 70)) };
                _volText = new TextBlock { FontFamily = Theme.UiFont, FontWeight = FontWeights.Bold, FontSize = 40, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var host = new Grid { IsHitTestVisible = false };
                host.Children.Add(_volFill);
                host.Children.Add(Wrap200(_volText));
                _volOverlay = new Border { Child = host, Background = Theme.Brush(Color.FromArgb(150, 0, 0, 0)), IsHitTestVisible = false };
                FaceContent.Children.Add(_volOverlay);
            }
            double h = Math.Max(1, ActualHeight);
            float v = (float)Math.Clamp(_volStart + (start.Y - local.Y) / (h * 1.5), 0, 1); // 1.5 key-heights = full range
            audio.MasterVolume = v;
            if (_volFill != null) _volFill.Height = FaceContent.ActualHeight * v;
            if (_volText != null) _volText.Text = $"{v * 100:0}%";
        }

        public override void DragEnd(Point local)
        {
            var o = _volOverlay;
            _volOverlay = null;
            if (o == null) return;
            if (Cfg.Animations == AnimationLevel.Off) { FaceContent.Children.Remove(o); return; }
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(400)) { BeginTime = TimeSpan.FromMilliseconds(500) };
            a.Completed += (_, _) => FaceContent.Children.Remove(o);
            o.BeginAnimation(OpacityProperty, a);
        }
    }
}
