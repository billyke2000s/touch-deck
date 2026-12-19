using System;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TouchDeck.Core;

namespace TouchDeck.UI
{
    /// <summary>
    /// Thin strip across the top of the deck: "● LIVE 1:23:45 · 42 viewers" while OBS is streaming (red, or amber
    /// when frames are dropping), "● REC 12:34" while only recording (grey), hidden otherwise.
    /// Live/offline comes from OBS (instant and reliable); the viewer count from Twitch when signed in.
    /// </summary>
    public sealed class LiveStrip : Border
    {
        static readonly Color Red = Color.FromRgb(0xE0, 0x1E, 0x37), Amber = Color.FromRgb(0xE8, 0x9B, 0x0C), Grey = Color.FromRgb(0x4A, 0x50, 0x62);

        readonly TextBlock _dot = new() { Text = "●", Margin = new Thickness(0, 0, 8, 0) };
        readonly TextBlock _text = new();
        readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
        readonly AppConfig _cfg;
        long _lastSkipped = -1, _lastTotal = -1;
        DateTime _lastViewers = DateTime.MinValue, _warnUntil = DateTime.MinValue;
        int? _viewers;
        bool _busy;

        /// <summary>Raised when the strip appears or disappears, so the deck can make room for it.</summary>
        public event Action? VisibilityChangedByState;

        public LiveStrip(AppConfig cfg)
        {
            _cfg = cfg;
            VerticalAlignment = VerticalAlignment.Top;
            IsHitTestVisible = false;
            Visibility = Visibility.Collapsed;
            Background = new SolidColorBrush(Red);
            foreach (var t in new[] { _dot, _text })
            {
                t.FontFamily = Theme.UiFont; t.FontWeight = FontWeights.Bold; t.Foreground = Brushes.White; t.VerticalAlignment = VerticalAlignment.Center;
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(_dot); row.Children.Add(_text);
            Child = row;
            _timer.Tick += async (_, _) => await Update();
        }

        public void Start() { _timer.Start(); _ = Update(); }
        public void Stop() => _timer.Stop();

        /// <summary>Height and font follow the deck's size (about 4.5% of its height).</summary>
        public void Resize(double deckHeight)
        {
            Height = Math.Max(18, deckHeight * 0.045);
            _dot.FontSize = _text.FontSize = Height * 0.62;
        }

        async System.Threading.Tasks.Task Update()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                var obs = AppHost.Obs;
                bool show = _cfg.LiveStrip && obs.Connected && (obs.Streaming || obs.Recording);
                if (!show) { SetShown(false); _lastSkipped = _lastTotal = -1; _viewers = null; return; }

                if (obs.Streaming)
                {
                    var stream = await obs.Request("GetStreamStatus");
                    var dur = TimeSpan.FromMilliseconds(Num(stream?["outputDuration"]));
                    long skipped = Num(stream?["outputSkippedFrames"]), total = Num(stream?["outputTotalFrames"]);
                    double congestion = stream?["outputCongestion"]?.GetValue<double>() ?? 0;
                    // Amber if frames dropped in the last second (more than 1% of them) or the connection is congested;
                    // stays amber for 5 s so a short blip is still noticeable.
                    if (_lastTotal >= 0 && total > _lastTotal)
                    {
                        double recent = (double)(skipped - _lastSkipped) / (total - _lastTotal);
                        if (recent > 0.01) _warnUntil = DateTime.Now.AddSeconds(5);
                    }
                    if (congestion > 0.2) _warnUntil = DateTime.Now.AddSeconds(5);
                    _lastSkipped = skipped; _lastTotal = total;
                    bool warn = DateTime.Now < _warnUntil;

                    if (AppHost.Twitch.SignedIn && DateTime.Now - _lastViewers > TimeSpan.FromSeconds(60))
                    {
                        _lastViewers = DateTime.Now;
                        try { _viewers = await AppHost.Twitch.GetViewerCountAsync(); } catch { _viewers = null; }
                    }
                    string time = dur.TotalHours >= 1 ? dur.ToString(@"h\:mm\:ss") : dur.ToString(@"m\:ss");
                    string viewers = _viewers is int v ? $"  ·  {v} viewer{(v == 1 ? "" : "s")}" : "";
                    string rec = obs.Recording ? "  ·  REC" : "";
                    _text.Text = "LIVE  " + time + viewers + rec + (warn ? "  ·  DROPPING FRAMES" : "");
                    SetColor(warn ? Amber : Red);
                }
                else
                {
                    var rec = await obs.Request("GetRecordStatus");
                    var dur = TimeSpan.FromMilliseconds(Num(rec?["outputDuration"]));
                    _text.Text = "REC  " + (dur.TotalHours >= 1 ? dur.ToString(@"h\:mm\:ss") : dur.ToString(@"m\:ss"));
                    SetColor(Grey);
                    _viewers = null;
                }
                SetShown(true);
                Pulse();
            }
            catch (Exception ex) { AppHost.Log(ex); }
            finally { _busy = false; }
        }

        void SetColor(Color c)
        {
            if (Background is SolidColorBrush b && b.Color == c) return;
            Background = new SolidColorBrush(c);
        }

        void SetShown(bool on)
        {
            var v = on ? Visibility.Visible : Visibility.Collapsed;
            if (Visibility == v) return;
            Visibility = v;
            VisibilityChangedByState?.Invoke();
        }

        void Pulse()
        {
            if (_cfg.Animations == AnimationLevel.Off) return;
            _dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(500)) { AutoReverse = true });
        }

        static long Num(JsonNode? n)
        {
            try { return n == null ? 0 : (long)n.GetValue<double>(); }
            catch { try { return n!.GetValue<long>(); } catch { return 0; } }
        }
    }
}
