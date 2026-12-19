using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using TouchDeck.Core;
using TouchDeck.Services;

namespace TouchDeck.UI.Widgets
{
    // =====================================================================================
    public sealed class ClockWidget : TileView
    {
        TextBlock? _time, _sec, _date;
        AnalogClock? _analog;

        public ClockWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            _time = _sec = _date = null; _analog = null;
            var accent = Theme.Parse(b?.Color, Theme.Accent(cfg));
            SetWidgetFace(accent);
            if (b == null) return;
            bool showSec = WidgetSchemas.GetBool(b, "seconds"), showDate = WidgetSchemas.GetBool(b, "date");
            double W = 200 * b.ColSpan, H = 200 * b.RowSpan;

            if (WidgetSchemas.GetBool(b, "analog"))
            {
                var g = new Grid();
                _analog = new AnalogClock { Accent = accent, ShowSeconds = showSec, Margin = new Thickness(Math.Min(W, H) * 0.06) };
                if (showDate && W > H * 1.3)
                {
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(H) });
                    g.ColumnDefinitions.Add(new ColumnDefinition());
                    g.Children.Add(_analog);
                    var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 16, 0) };
                    Grid.SetColumn(sp, 1);
                    _time = Text(H * 0.22, FontWeights.Bold);
                    _date = Text(H * 0.11, FontWeights.Normal, 180);
                    sp.Children.Add(_time); sp.Children.Add(_date);
                    g.Children.Add(sp);
                }
                else g.Children.Add(_analog);
                FaceContent.Children.Add(Design(g, out _));
            }
            else
            {
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                double size = Math.Min(H * 0.48, W / 3.4);
                _time = Text(size, FontWeights.Bold);
                _time.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 0, Opacity = 0.5, Color = accent };
                row.Children.Add(_time);
                if (showSec)
                {
                    _sec = Text(size * 0.35, FontWeights.SemiBold, 150);
                    _sec.VerticalAlignment = VerticalAlignment.Bottom;
                    _sec.Margin = new Thickness(size * 0.06, 0, 0, size * 0.16);
                    row.Children.Add(_sec);
                }
                sp.Children.Add(row);
                if (showDate)
                {
                    _date = Text(size * 0.26, FontWeights.Normal, 180);
                    _date.HorizontalAlignment = HorizontalAlignment.Center;
                    sp.Children.Add(_date);
                }
                FaceContent.Children.Add(Design(sp, out _));
            }
            FaceContent.Children.Add(Ripples);
            UpdateLive(new LiveContext { Now = DateTime.Now });
        }

        public override void UpdateLive(LiveContext c)
        {
            var now = c.Now == default ? DateTime.Now : c.Now;
            if (_time != null) _time.Text = Theme.Clock(now, Cfg.Clock24h);
            if (_sec != null) _sec.Text = now.ToString("ss");
            if (_date != null) _date.Text = now.ToString("dddd d MMM");
            if (_analog != null) { _analog.Time = now; _analog.InvalidateVisual(); }
        }
    }

    public sealed class AnalogClock : FrameworkElement
    {
        public DateTime Time = DateTime.Now;
        public Color Accent = Colors.MediumPurple;
        public bool ShowSeconds = true;

        protected override void OnRender(DrawingContext dc)
        {
            double size = Math.Min(ActualWidth, ActualHeight);
            if (size < 10) return;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            double r = size / 2 - 2;
            dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(40, 255, 255, 255), Color.FromArgb(10, 255, 255, 255)),
                new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), size * 0.012), c, r, r);
            for (int i = 0; i < 60; i++)
            {
                double a = i * Math.PI / 30;
                bool major = i % 5 == 0;
                double r0 = r * (major ? 0.82 : 0.9), r1 = r * 0.95;
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(major ? (byte)220 : (byte)80, 255, 255, 255)), size * (major ? 0.02 : 0.008)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(pen, new Point(c.X + r0 * Math.Sin(a), c.Y - r0 * Math.Cos(a)), new Point(c.X + r1 * Math.Sin(a), c.Y - r1 * Math.Cos(a)));
            }
            void Hand(double frac, double len, double width, Brush brush)
            {
                double a = frac * 2 * Math.PI;
                var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(pen, new Point(c.X - r * 0.08 * Math.Sin(a), c.Y + r * 0.08 * Math.Cos(a)), new Point(c.X + r * len * Math.Sin(a), c.Y - r * len * Math.Cos(a)));
            }
            var t = Time;
            Hand((t.Hour % 12 + t.Minute / 60.0) / 12, 0.5, size * 0.05, Brushes.White);
            Hand((t.Minute + t.Second / 60.0) / 60, 0.75, size * 0.03, Brushes.White);
            if (ShowSeconds) Hand(t.Second / 60.0, 0.85, size * 0.012, new SolidColorBrush(Accent));
            dc.DrawEllipse(new SolidColorBrush(Accent), null, c, size * 0.03, size * 0.03);
        }
    }

    // =====================================================================================
    /// <summary>Values the sensor/graph widgets can show.</summary>
    public static class Metrics
    {
        public static readonly Dictionary<string, (string Label, Color Color, double Max, string Unit)> Info = new()
        {
            ["cpu"] = ("CPU", Color.FromRgb(0x00, 0xC2, 0xFF), 100, "%"),
            ["gpu"] = ("GPU", Color.FromRgb(0x9B, 0x6B, 0xFF), 100, "%"),
            ["gputemp"] = ("GPU °C", Color.FromRgb(0xFF, 0x8A, 0x3D), 100, "°"),
            ["ram"] = ("RAM", Color.FromRgb(0xFF, 0x5C, 0x93), 100, "%"),
            ["vram"] = ("VRAM", Color.FromRgb(0x2E, 0xD4, 0x7A), 100, "%"),
            ["fps"] = ("FPS", Color.FromRgb(0xFF, 0xD2, 0x3F), 240, ""),
            ["netdown"] = ("DOWN", Color.FromRgb(0x4D, 0xD0, 0xE1), 0, ""),
            ["netup"] = ("UP", Color.FromRgb(0xA3, 0xE6, 0x35), 0, ""),
        };

        /// <summary>Returns (value for gauge 0..max or -1 if unknown, display text, sub text).</summary>
        public static (double Value, string Text, string Sub) Read(string key, LiveContext c)
        {
            var s = c.Stats;
            return key switch
            {
                "cpu" => (s.Cpu, $"{s.Cpu:0}%", ""),
                "gpu" => (s.Gpu, s.Gpu < 0 ? "n/a" : $"{s.Gpu:0}%", ""),
                "gputemp" => (s.GpuTemp, s.GpuTemp < 0 ? "n/a" : $"{s.GpuTemp:0}°", ""),
                "ram" => (s.Ram, $"{s.Ram:0}%", $"{s.RamUsedGb:0.0}/{s.RamTotalGb:0} GB"),
                "vram" => (s.Vram, s.Vram < 0 ? "n/a" : $"{s.Vram:0}%", s.VramTotalGb > 0 ? $"{s.VramUsedGb:0.0}/{s.VramTotalGb:0} GB" : ""),
                "fps" => (c.Fps?.Fps ?? -1, (c.Fps?.Fps ?? -1) < 0 ? "–" : $"{c.Fps!.Fps:0}", c.Fps != null && c.Fps.FrameTimeMs > 0 ? $"{c.Fps.FrameTimeMs:0.0} ms" : (c.Fps?.Available == true ? "" : "needs RTSS")),
                "netdown" => (-1, StatsService.FormatRate(s.NetDownBps), ""),
                "netup" => (-1, StatsService.FormatRate(s.NetUpBps), ""),
                _ => (-1, "?", ""),
            };
        }
    }

    // =====================================================================================
    public sealed class SensorsWidget : TileView
    {
        readonly List<(string key, RingGauge? gauge, Border? bar, Border? barTrack, TextBlock value, TextBlock sub)> _items = new();
        double _barWidth;

        public SensorsWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            _items.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Theme.Accent(cfg)));
            if (b == null) return;
            var keys = WidgetSchemas.Get(b, "items").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(Metrics.Info.ContainsKey).ToList();
            if (keys.Count == 0) keys.Add("cpu");
            string style = WidgetSchemas.Get(b, "style");
            double W = 200 * b.ColSpan, H = 200 * b.RowSpan;

            if (style == "bars")
            {
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18) };
                double rowH = Math.Min(54, (H - 36) / keys.Count);
                _barWidth = W - 36 - 100 - 110;
                foreach (var k in keys)
                {
                    var (label, color, max, _) = Metrics.Info[k];
                    var g = new Grid { Height = rowH };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
                    g.ColumnDefinitions.Add(new ColumnDefinition());
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                    var l = Text(rowH * 0.42, FontWeights.SemiBold, 255, color); l.VerticalAlignment = VerticalAlignment.Center; l.Text = label;
                    g.Children.Add(l);
                    var track = new Border { Height = rowH * 0.32, CornerRadius = new CornerRadius(rowH * 0.16), Background = Theme.Brush(Color.FromArgb(40, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center };
                    var bar = new Border { Height = rowH * 0.32, CornerRadius = new CornerRadius(rowH * 0.16), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, VerticalAlignment = VerticalAlignment.Center,
                        Background = new LinearGradientBrush(Theme.Mix(color, Colors.White, 0.3), color, 0) };
                    Grid.SetColumn(track, 1); Grid.SetColumn(bar, 1);
                    g.Children.Add(track); g.Children.Add(bar);
                    var v = Text(rowH * 0.46, FontWeights.Bold); v.HorizontalAlignment = HorizontalAlignment.Right; v.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(v, 2);
                    g.Children.Add(v);
                    sp.Children.Add(g);
                    _items.Add((k, null, max > 0 ? bar : null, track, v, new TextBlock()));
                }
                FaceContent.Children.Add(Design(sp, out _));
            }
            else
            {
                // gauges / numbers laid out in a grid
                int n = keys.Count;
                int cols = (int)Math.Ceiling(Math.Sqrt(n * W / H));
                cols = Math.Clamp(cols, 1, n);
                int rows = (int)Math.Ceiling(n / (double)cols);
                var grid = new UniformGrid { Columns = cols, Rows = rows, Margin = new Thickness(10) };
                double cellW = (W - 20) / cols, cellH = (H - 20) / rows, cell = Math.Min(cellW, cellH);
                foreach (var k in keys)
                {
                    var (label, color, max, _) = Metrics.Info[k];
                    var g = new Grid();
                    RingGauge? gauge = null;
                    if (style == "gauges" && max > 0)
                    {
                        gauge = new RingGauge { Width = cell * 0.82, Height = cell * 0.82, Color = color, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                        g.Children.Add(gauge);
                    }
                    var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                    var v = Text(cell * (gauge != null ? 0.19 : 0.26), FontWeights.Bold); v.HorizontalAlignment = HorizontalAlignment.Center;
                    var sub = Text(cell * 0.075, FontWeights.Normal, 160); sub.HorizontalAlignment = HorizontalAlignment.Center;
                    var lab = Text(cell * 0.09, FontWeights.SemiBold, 255, color); lab.HorizontalAlignment = HorizontalAlignment.Center; lab.Text = label;
                    if (gauge == null) sp.Children.Add(lab);
                    sp.Children.Add(v);
                    sp.Children.Add(sub);
                    g.Children.Add(sp);
                    if (gauge != null)
                    {
                        lab.VerticalAlignment = VerticalAlignment.Bottom;
                        lab.Margin = new Thickness(0, 0, 0, cell * 0.06);
                        g.Children.Add(lab);
                    }
                    grid.Children.Add(g);
                    _items.Add((k, gauge, null, null, v, sub));
                }
                FaceContent.Children.Add(Design(grid, out _));
            }
            FaceContent.Children.Add(Ripples);
        }

        public override void UpdateLive(LiveContext c)
        {
            foreach (var (key, gauge, bar, track, value, sub) in _items)
            {
                var (v, text, subText) = Metrics.Read(key, c);
                double max = Metrics.Info[key].Max;
                value.Text = text;
                sub.Text = subText;
                if (gauge != null)
                {
                    gauge.Unknown = v < 0;
                    gauge.SetAnimated(max > 0 ? Math.Max(0, v) / max * 100 : 0, Cfg.Animations);
                }
                if (bar != null && track != null && max > 0)
                    Theme.Animate(bar, WidthProperty, Math.Clamp(Math.Max(0, v) / max, 0, 1) * Math.Max(0, track.ActualWidth), 600, Cfg.Animations);
            }
        }
    }

    // =====================================================================================
    public sealed class GraphWidget : TileView
    {
        readonly List<(string key, Sparkline line, TextBlock value)> _lines = new();

        public GraphWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            _lines.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Theme.Accent(cfg)));
            if (b == null) return;
            var keys = WidgetSchemas.Get(b, "metrics").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(k => k is "cpu" or "gpu" or "fps").ToList();
            if (keys.Count == 0) keys.Add("cpu");
            double H = 200 * b.RowSpan;
            var root = new Grid { Margin = new Thickness(16) };
            var legend = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var plot = new Grid { Margin = new Thickness(0, H * 0.16, 0, 0) };
            foreach (var k in keys)
            {
                var (label, color, _, _) = Metrics.Info[k];
                var line = new Sparkline { Color = color, Capacity = StatsService.HistoryLength };
                plot.Children.Add(line);
                var l = Text(H * 0.08, FontWeights.SemiBold, 255, color); l.Text = "● " + label + " ";
                var v = Text(H * 0.08, FontWeights.Bold); v.Margin = new Thickness(0, 0, 18, 0);
                legend.Children.Add(l); legend.Children.Add(v);
                _lines.Add((k, line, v));
            }
            root.Children.Add(plot);
            root.Children.Add(legend);
            FaceContent.Children.Add(Design(root, out _));
            FaceContent.Children.Add(Ripples);
        }

        public override void UpdateLive(LiveContext c)
        {
            foreach (var (key, line, value) in _lines)
            {
                double[] data = key switch
                {
                    "cpu" => c.Stats.CpuHistory,
                    "gpu" => c.Stats.GpuHistory,
                    "fps" => c.Fps?.History ?? Array.Empty<double>(),
                    _ => Array.Empty<double>(),
                };
                line.Values = data;
                line.Max = key == "fps" ? Math.Max(60, (data.Length > 0 ? data.Max() : 60) * 1.15) : 100;
                line.InvalidateVisual();
                value.Text = Metrics.Read(key, c).Text;
            }
        }
    }

    /// <summary>Version number and a small credit. Purely informational: tapping it does nothing.</summary>
    public sealed class AboutWidget : TileView
    {
        public AboutWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            var accent = Theme.Parse(b?.Color, Theme.Accent(cfg));
            SetWidgetFace(accent);
            if (b == null) return;
            var credit = WidgetSchemas.Get(b, "credit");
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var name = Text(22, FontWeights.SemiBold, 200); name.Text = "TouchDeck"; name.HorizontalAlignment = HorizontalAlignment.Center;
            var ver = Text(46, FontWeights.Bold, 255, Theme.Accent(cfg)); ver.Text = "v" + Services.UpdateChecker.Current.ToString(3); ver.HorizontalAlignment = HorizontalAlignment.Center;
            var thanks = Text(17, FontWeights.Normal, 210); thanks.Text = "thanks for using it \u2665"; thanks.HorizontalAlignment = HorizontalAlignment.Center; thanks.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(name); sp.Children.Add(ver); sp.Children.Add(thanks);
            if (!string.IsNullOrWhiteSpace(credit))
            {
                var c = Text(13, FontWeights.Normal, 130); c.Text = credit; c.HorizontalAlignment = HorizontalAlignment.Center; c.Margin = new Thickness(0, 4, 0, 0);
                c.TextWrapping = TextWrapping.Wrap; c.TextAlignment = TextAlignment.Center; c.MaxWidth = 180;
                sp.Children.Add(c);
            }
            FaceContent.Children.Add(Design(sp, out _));
        }

        // Informational only: no press effect, no action.
        public override void PressDown(Point local) { }
        public override void PressRelease() { }
        public override bool Tap(Point local) => true;
    }
}
