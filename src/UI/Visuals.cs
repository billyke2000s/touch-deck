using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using TouchDeck.Core;

namespace TouchDeck.UI
{
    public static class Theme
    {
        public static readonly FontFamily UiFont = new("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly FontFamily EmojiFont = new("Segoe UI Emoji, Segoe UI Symbol, Segoe UI");
        public static readonly Color Bg = Color.FromRgb(0x0B, 0x0C, 0x12);

        public static Color Parse(string? hex, Color fallback)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(hex))
                {
                    var s = hex.Trim();
                    if (!s.StartsWith('#')) s = "#" + s;
                    return (Color)ColorConverter.ConvertFromString(s);
                }
            }
            catch { }
            return fallback;
        }

        public static Color Accent(AppConfig cfg) => Parse(cfg.Accent, Color.FromRgb(0x7C, 0x5C, 0xFF));

        public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        public static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

        public static SolidColorBrush Brush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        /// <summary>Builds the icon element for a button: Segoe glyph, image file, or text/emoji.</summary>
        public static FrameworkElement? BuildIcon(string? icon, Color color, double size)
        {
            if (string.IsNullOrWhiteSpace(icon)) return null;
            icon = icon.Trim();
            if (icon.StartsWith("glyph:", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    int code = Convert.ToInt32(icon[6..], 16);
                    return new TextBlock
                    {
                        Text = char.ConvertFromUtf32(code), FontFamily = IconFont, FontSize = size,
                        Foreground = Brush(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    };
                }
                catch { return null; }
            }
            if (LooksLikePath(icon) && File.Exists(icon) && icon.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
            {
                var gif = AnimatedGif.Load(icon, 256);
                if (gif != null) { gif.Width = size * 1.25; gif.Height = size * 1.25; return gif; }
            }
            if (LooksLikePath(icon) && File.Exists(icon))
            {
                var img = LoadImage(icon, 256);
                if (img != null)
                    return new Image { Source = img, Width = size * 1.25, Height = size * 1.25, Stretch = Stretch.Uniform };
            }
            return new TextBlock
            {
                Text = icon, FontFamily = EmojiFont, FontSize = size * 0.9, Foreground = Brush(color),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
        }

        static bool LooksLikePath(string s) => s.Contains('\\') || s.Contains('/') || s.Contains(':');

        public static BitmapSource? LoadImage(string path, int decodeWidth)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        public static string Clock(DateTime t, bool h24) => h24 ? t.ToString("HH:mm") : t.ToString("h:mm");

        public static string Time(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

        /// <summary>Animate a dependency property respecting the animation setting.</summary>
        public static void Animate(IAnimatable target, DependencyProperty dp, double to, double ms, AnimationLevel level, IEasingFunction? ease = null, EventHandler? done = null)
        {
            if (level == AnimationLevel.Off || ms <= 0)
            {
                target.BeginAnimation(dp, null);
                if (target is DependencyObject d) d.SetValue(dp, to);
                done?.Invoke(target, EventArgs.Empty);
                return;
            }
            if (level == AnimationLevel.Reduced) ms *= 0.5;
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = ease ?? new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.HoldEnd,
            };
            if (done != null) a.Completed += done;
            target.BeginAnimation(dp, a);
        }
    }

    public sealed class LinearEase : IEasingFunction
    {
        public double Ease(double normalizedTime) => normalizedTime;
    }

    /// <summary>A 270° ring gauge (like a car dial) with an animated value.</summary>
    public sealed class RingGauge : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
            nameof(Color), typeof(Color), typeof(RingGauge), new FrameworkPropertyMetadata(Colors.DeepSkyBlue, FrameworkPropertyMetadataOptions.AffectsRender));

        public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
        public Color Color { get => (Color)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
        public double ThicknessRatio { get; set; } = 0.11;
        public bool Unknown { get; set; }

        public void SetAnimated(double v, AnimationLevel level) =>
            Theme.Animate(this, ValueProperty, Math.Clamp(v, 0, 100), 700, level);

        protected override void OnRender(DrawingContext dc)
        {
            double size = Math.Min(ActualWidth, ActualHeight);
            if (size <= 2) return;
            double thick = size * ThicknessRatio;
            double r = (size - thick) / 2;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            const double start = 135, sweep = 270;

            var bgPen = new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, bgPen, Arc(c, r, start, sweep));

            if (Unknown) return;
            double v = Math.Clamp(Value, 0, 100) / 100.0;
            if (v <= 0.002) return;
            var grad = new LinearGradientBrush(Theme.Mix(Color, Colors.White, 0.35), Color, new Point(0, 0), new Point(1, 1));
            var pen = new Pen(grad, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            // soft glow underneath
            var glow = new Pen(new SolidColorBrush(Theme.WithAlpha(Color, 50)), thick * 2.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var arc = Arc(c, r, start, sweep * v);
            dc.DrawGeometry(null, glow, arc);
            dc.DrawGeometry(null, pen, arc);
        }

        static Geometry Arc(Point c, double r, double startDeg, double sweepDeg)
        {
            sweepDeg = Math.Min(sweepDeg, 359.9);
            Point P(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(P(startDeg), false, false);
                ctx.ArcTo(P(startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }
    }

    /// <summary>Line graph of recent history with a gradient fill.</summary>
    public sealed class Sparkline : FrameworkElement
    {
        public double[] Values { get; set; } = Array.Empty<double>();
        public int Capacity { get; set; } = 90;
        public Color Color { get; set; } = Colors.DeepSkyBlue;
        public double Max { get; set; } = 100;

        protected override void OnRender(DrawingContext dc)
        {
            var vals = Values;
            if (vals.Length < 2 || ActualWidth < 4 || ActualHeight < 4) return;
            double w = ActualWidth, h = ActualHeight, step = w / (Capacity - 1);
            double x0 = w - (vals.Length - 1) * step;
            var line = new StreamGeometry();
            var fill = new StreamGeometry();
            using (var l = line.Open())
            using (var f = fill.Open())
            {
                Point Pt(int i) => new(x0 + i * step, h - Math.Clamp(vals[i] / Max, 0, 1) * (h - 2) - 1);
                l.BeginFigure(Pt(0), false, false);
                f.BeginFigure(new Point(x0, h), true, true);
                f.LineTo(Pt(0), false, false);
                for (int i = 1; i < vals.Length; i++) { l.LineTo(Pt(i), true, true); f.LineTo(Pt(i), false, false); }
                f.LineTo(new Point(w, h), false, false);
            }
            line.Freeze(); fill.Freeze();
            var fillBrush = new LinearGradientBrush(Theme.WithAlpha(Color, 90), Theme.WithAlpha(Color, 0), 90);
            dc.DrawGeometry(fillBrush, null, fill);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color), Math.Max(1.5, h * 0.025)) { LineJoin = PenLineJoin.Round }, line);
        }
    }

    /// <summary>Slowly drifting colour blobs (used for the deck background and the screensaver).</summary>
    public sealed class AuroraBackground : Grid
    {
        readonly Canvas _blobs = new() { Width = 1200, Height = 600 };
        readonly System.Collections.Generic.List<(TranslateTransform t, double dx, double dy, double secs)> _motion = new();
        bool _running;

        public AuroraBackground(Color a, Color b, Color c, byte alpha = 110)
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
            (Color col, double x, double y, double r, double dx, double dy, double s)[] blobs =
            {
                (a, 120, -80, 420, 220, 120, 26),
                (b, 760, 260, 380, -260, -140, 31),
                (c, 420, 340, 300, 180, -160, 23),
            };
            foreach (var bl in blobs)
            {
                var e = new System.Windows.Shapes.Ellipse
                {
                    Width = bl.r * 2, Height = bl.r * 2,
                    Fill = new RadialGradientBrush(Theme.WithAlpha(bl.col, alpha), Theme.WithAlpha(bl.col, 0)),
                };
                var t = new TranslateTransform();
                e.RenderTransform = t;
                Canvas.SetLeft(e, bl.x - bl.r / 2); Canvas.SetTop(e, bl.y - bl.r / 2);
                _blobs.Children.Add(e);
                _motion.Add((t, bl.dx, bl.dy, bl.s));
            }
            Children.Add(new Viewbox { Child = _blobs, Stretch = Stretch.UniformToFill });
        }

        public void Start(AnimationLevel level)
        {
            if (_running || level != AnimationLevel.Full) return;
            _running = true;
            foreach (var (t, dx, dy, secs) in _motion)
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

        public void Stop()
        {
            _running = false;
            foreach (var (t, _, _, _) in _motion)
            {
                t.BeginAnimation(TranslateTransform.XProperty, null);
                t.BeginAnimation(TranslateTransform.YProperty, null);
            }
        }
    }

    /// <summary>Plays an animated GIF (WPF's Image only shows the first frame). Frames are pre-composited once.</summary>
    public sealed class AnimatedGif : Image
    {
        readonly BitmapSource[] _frames;
        readonly TimeSpan[] _delays;
        readonly System.Windows.Threading.DispatcherTimer _timer = new();
        int _i;

        AnimatedGif(BitmapSource[] frames, TimeSpan[] delays)
        {
            _frames = frames; _delays = delays;
            Source = frames[0];
            Stretch = Stretch.Uniform;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            _timer.Tick += (_, _) =>
            {
                _i = (_i + 1) % _frames.Length;
                Source = _frames[_i];
                _timer.Interval = _delays[_i];
            };
            Loaded += (_, _) => { if (_frames.Length > 1) { _timer.Interval = _delays[0]; _timer.Start(); } };
            Unloaded += (_, _) => _timer.Stop();
        }

        public static AnimatedGif? Load(string path, int maxSize)
        {
            try
            {
                var dec = new GifBitmapDecoder(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (dec.Frames.Count == 0) return null;
                int w = dec.Frames[0].PixelWidth, h = dec.Frames[0].PixelHeight;
                try
                {
                    // logical screen size from the GIF header, when present
                    if (dec.Metadata?.GetQuery("/logscrdesc/Width") is ushort lw && dec.Metadata.GetQuery("/logscrdesc/Height") is ushort lh) { w = lw; h = lh; }
                }
                catch { }
                var frames = new System.Collections.Generic.List<BitmapSource>();
                var delays = new System.Collections.Generic.List<TimeSpan>();
                RenderTargetBitmap? canvas = null;
                foreach (var f in dec.Frames.Take(300))
                {
                    var md = f.Metadata as BitmapMetadata;
                    int left = 0, top = 0, disposal = 0, delay = 10;
                    try
                    {
                        left = Convert.ToInt32(md?.GetQuery("/imgdesc/Left") ?? 0);
                        top = Convert.ToInt32(md?.GetQuery("/imgdesc/Top") ?? 0);
                        disposal = Convert.ToInt32(md?.GetQuery("/grctlext/Disposal") ?? 0);
                        delay = Convert.ToInt32(md?.GetQuery("/grctlext/Delay") ?? 10);
                    }
                    catch { }
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen())
                    {
                        if (canvas != null) dc.DrawImage(canvas, new Rect(0, 0, w, h));
                        dc.DrawImage(f, new Rect(left, top, f.PixelWidth, f.PixelHeight));
                    }
                    var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(dv);
                    rtb.Freeze();
                    frames.Add(rtb);
                    delays.Add(TimeSpan.FromMilliseconds(Math.Max(20, delay * 10)));
                    if (disposal == 2)
                    {
                        // restore to background: clear this frame's area for the next one
                        var dv2 = new DrawingVisual();
                        using (var dc = dv2.RenderOpen())
                        {
                            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, w, h)), new RectangleGeometry(new Rect(left, top, f.PixelWidth, f.PixelHeight))));
                            dc.DrawImage(rtb, new Rect(0, 0, w, h));
                            dc.Pop();
                        }
                        var cleared = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        cleared.Render(dv2);
                        cleared.Freeze();
                        canvas = cleared;
                    }
                    else if (disposal != 3) canvas = rtb; // 3 = restore previous: keep the old canvas
                }
                return new AnimatedGif(frames.ToArray(), delays.ToArray());
            }
            catch { return null; }
        }
    }
}
