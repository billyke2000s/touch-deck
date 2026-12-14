using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TouchDeck.Core;

namespace TouchDeck.UI.Widgets
{
    // =====================================================================================
    /// <summary>Live mic level (Windows mic or an OBS source). Tap to mute/unmute the mic everywhere.</summary>
    public sealed class MicMeterWidget : TileView
    {
        Border _fill = null!, _track = null!, _peak = null!;
        TextBlock _label = null!, _db = null!, _muted = null!;
        DispatcherTimer? _timer;
        double _peakHold, _shown;
        DateTime _peakAt;
        bool _vertical;

        public MicMeterWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Color.FromRgb(0x2E, 0xD4, 0x7A)));
            if (b == null) return;
            _vertical = b.RowSpan >= b.ColSpan;
            var root = new Grid { Margin = new Thickness(16) };
            _label = Text(22, FontWeights.Bold); _label.Text = WidgetSchemas.Get(b, "label");
            _label.HorizontalAlignment = HorizontalAlignment.Center; _label.VerticalAlignment = VerticalAlignment.Top;
            _db = Text(18, FontWeights.Normal, 170); _db.HorizontalAlignment = HorizontalAlignment.Center; _db.VerticalAlignment = VerticalAlignment.Bottom;
            _track = new Border { CornerRadius = new CornerRadius(14), Background = Theme.Brush(Color.FromArgb(35, 255, 255, 255)) };
            var grad = new LinearGradientBrush { StartPoint = _vertical ? new Point(0, 1) : new Point(0, 0), EndPoint = _vertical ? new Point(0, 0) : new Point(1, 0) };
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x2E, 0xD4, 0x7A), 0));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x2E, 0xD4, 0x7A), 0.6));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xD2, 0x3F), 0.8));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0x3B, 0x4E), 1));
            _fill = new Border { CornerRadius = new CornerRadius(14), Background = grad };
            _peak = new Border { Background = Brushes.White, Opacity = 0.8 };
            if (_vertical)
            {
                _track.Margin = new Thickness(0, 36, 0, 30); _track.Width = 56; _track.HorizontalAlignment = HorizontalAlignment.Center;
                _fill.VerticalAlignment = VerticalAlignment.Bottom; _fill.Height = 0;
                _peak.Height = 3; _peak.VerticalAlignment = VerticalAlignment.Bottom;
            }
            else
            {
                _track.Margin = new Thickness(0, 34, 0, 28); _track.Height = 44; _track.VerticalAlignment = VerticalAlignment.Center;
                _fill.HorizontalAlignment = HorizontalAlignment.Left; _fill.Width = 0;
                _peak.Width = 3; _peak.HorizontalAlignment = HorizontalAlignment.Left;
            }
            var bar = new Grid { Children = { _fill, _peak } };
            _track.Child = bar;
            _muted = Text(26, FontWeights.Bold, 255, Color.FromRgb(0xFF, 0x3B, 0x4E)); _muted.Text = "MUTED";
            _muted.HorizontalAlignment = HorizontalAlignment.Center; _muted.VerticalAlignment = VerticalAlignment.Center; _muted.Visibility = Visibility.Collapsed;
            if (_vertical) _muted.LayoutTransform = new RotateTransform(-90);
            root.Children.Add(_track); root.Children.Add(_label); root.Children.Add(_db); root.Children.Add(_muted);
            FaceContent.Children.Add(Design(root, out _));
            FaceContent.Children.Add(Ripples);
        }

        public override void SetActive(bool active)
        {
            if (!active) { _timer?.Stop(); _timer = null; return; }
            if (_timer != null) return;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }

        void Tick()
        {
            if (Config == null) return;
            var src = WidgetSchemas.Get(Config, "source").Trim();
            float level;
            bool muted;
            if (src.Length > 0)
            {
                AppHost.Obs.InputLevels.TryGetValue(src, out level);
                muted = AppHost.Obs.InputMuted.TryGetValue(src, out var m) && m;
            }
            else
            {
                level = AppHost.Audio.MicPeak;
                muted = AppHost.Audio.MicMuted;
            }
            // show on a dB scale (-60..0 dB) so normal speech fills most of the bar
            double db = level > 0 ? 20 * Math.Log10(level) : -100;
            double target = Math.Clamp((db + 60) / 60, 0, 1);
            _shown = target > _shown ? target : Math.Max(target, _shown - 0.04);
            if (_shown >= _peakHold || (DateTime.Now - _peakAt).TotalSeconds > 1.5) { _peakHold = _shown; _peakAt = DateTime.Now; }
            double len = _vertical ? _track.ActualHeight : _track.ActualWidth;
            if (_vertical) { _fill.Height = len * _shown; _peak.Margin = new Thickness(0, 0, 0, len * _peakHold); }
            else { _fill.Width = len * _shown; _peak.Margin = new Thickness(len * _peakHold, 0, 0, 0); }
            _db.Text = db > -60 ? $"{db:0} dB" : "quiet";
            _muted.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
            _track.Opacity = muted ? 0.35 : 1;
        }

        public override bool Tap(Point local)
        {
            if (Config == null) return true;
            var src = WidgetSchemas.Get(Config, "source").Trim();
            if (src.Length > 0) { if (AppHost.Obs.Connected) _ = AppHost.Obs.ToggleMute(src); }
            else AppHost.Audio.MicMuted = !AppHost.Audio.MicMuted;
            return true;
        }
    }

    // =====================================================================================
    /// <summary>Is the stream healthy? Live time, bitrate, dropped frames, OBS fps and CPU.</summary>
    public sealed class StreamHealthWidget : PollingWidget
    {
        TextBlock _status = null!, _time = null!, _bitrate = null!, _drops = null!, _perf = null!;
        Border _dot = null!;
        long _lastBytes;
        DateTime _lastAt;

        public StreamHealthWidget(int row, int col) : base(row, col) { }
        protected override TimeSpan Interval => TimeSpan.FromSeconds(2);

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Color.FromRgb(0x3A, 0x42, 0x56)));
            if (b == null) return;
            var sp = new StackPanel { Margin = new Thickness(18), VerticalAlignment = VerticalAlignment.Center };
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            _status = Text(15, FontWeights.Bold);
            _dot = new Border { Child = _status, Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(4), Background = Theme.Brush(Color.FromRgb(0x55, 0x55, 0x66)), VerticalAlignment = VerticalAlignment.Center };
            _time = Text(30, FontWeights.Bold); _time.Margin = new Thickness(12, 0, 0, 0);
            top.Children.Add(_dot); top.Children.Add(_time);
            sp.Children.Add(top);
            _bitrate = Text(20, FontWeights.SemiBold, 230); _bitrate.Margin = new Thickness(0, 8, 0, 0);
            _drops = Text(17, FontWeights.Normal, 200);
            _perf = Text(15, FontWeights.Normal, 150);
            sp.Children.Add(_bitrate); sp.Children.Add(_drops); sp.Children.Add(_perf);
            _status.Text = "OBS";
            FaceContent.Children.Add(Design(sp, out _));
            FaceContent.Children.Add(Ripples);
        }

        protected override async Task PollAsync()
        {
            var obs = AppHost.Obs;
            if (!obs.Connected) { _status.Text = "OBS OFFLINE"; _time.Text = ""; _bitrate.Text = obs.Status; _drops.Text = _perf.Text = ""; return; }
            var (stats, stream) = await obs.GetHealth();
            bool live = stream?["outputActive"]?.GetValue<bool>() ?? false;
            double cpu = stats?["cpuUsage"]?.GetValue<double>() ?? 0, fps = stats?["activeFps"]?.GetValue<double>() ?? 0;
            long renderSkipped = Num(stats?["renderSkippedFrames"]), renderTotal = Num(stats?["renderTotalFrames"]);
            _perf.Text = $"OBS {fps:0} fps · CPU {cpu:0}% · render lag {(renderTotal > 0 ? 100.0 * renderSkipped / renderTotal : 0):0.0}%";
            if (!live)
            {
                _status.Text = "OFFLINE"; _dot.Background = Theme.Brush(Color.FromRgb(0x55, 0x55, 0x66));
                _time.Text = ""; _bitrate.Text = obs.Recording ? "Recording" : "Not streaming"; _drops.Text = "";
                Face.BorderBrush = Theme.Brush(Color.FromArgb(70, 255, 255, 255)); Face.BorderThickness = new Thickness(1);
                _lastBytes = 0;
                return;
            }
            long bytes = Num(stream?["outputBytes"]), skipped = Num(stream?["outputSkippedFrames"]), total = Num(stream?["outputTotalFrames"]);
            double congestion = stream?["outputCongestion"]?.GetValue<double>() ?? 0;
            var dur = TimeSpan.FromMilliseconds(Num(stream?["outputDuration"]));
            var now = DateTime.Now;
            double kbps = _lastBytes > 0 && bytes >= _lastBytes ? (bytes - _lastBytes) * 8 / 1000.0 / Math.Max(0.5, (now - _lastAt).TotalSeconds) : 0;
            _lastBytes = bytes; _lastAt = now;
            double dropPct = total > 0 ? 100.0 * skipped / total : 0;
            bool bad = dropPct > 1 || congestion > 0.2;
            _status.Text = "● LIVE"; _dot.Background = Theme.Brush(Color.FromRgb(0xEB, 0x04, 0x00));
            _time.Text = dur.TotalHours >= 1 ? dur.ToString(@"h\:mm\:ss") : dur.ToString(@"mm\:ss");
            _bitrate.Text = kbps > 0 ? $"{kbps:0} kbps" : "measuring…";
            _drops.Text = $"Dropped {skipped} frames ({dropPct:0.0}%)" + (congestion > 0.05 ? $" · congestion {congestion * 100:0}%" : "");
            _drops.Foreground = Theme.Brush(bad ? Color.FromRgb(0xFF, 0x6B, 0x6B) : Color.FromArgb(200, 255, 255, 255));
            Face.BorderBrush = Theme.Brush(bad ? Color.FromRgb(0xFF, 0x3B, 0x4E) : Color.FromArgb(70, 255, 255, 255));
            Face.BorderThickness = new Thickness(bad ? 3 : 1);
        }

        static long Num(JsonNode? n)
        {
            try { return n == null ? 0 : (long)n.GetValue<double>(); }
            catch { try { return n!.GetValue<long>(); } catch { return 0; } }
        }
    }
}
