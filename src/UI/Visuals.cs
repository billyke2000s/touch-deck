using System;
using System.IO;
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
}
