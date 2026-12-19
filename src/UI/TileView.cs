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
    /// <summary>Everything a tile might need for a live refresh.</summary>
    public sealed class LiveContext
    {
        public StatsSnapshot Stats = new();
        public NowPlaying Media = NowPlaying.Empty;
        public ObsClient Obs = null!;
        public FpsService Fps = null!;
        public DateTime Now;
    }

    /// <summary>
    /// Base for everything on the deck grid (keys and widgets): the rounded face, press animations
    /// and the hooks the deck uses to route touches.
    /// </summary>
    public abstract class TileView : Grid
    {
        public int Row { get; }
        public int Col { get; }
        public ButtonConfig? Config { get; protected set; }

        protected readonly Border Face = new();
        protected readonly Grid FaceContent = new() { ClipToBounds = true };
        protected readonly Canvas Ripples = new() { IsHitTestVisible = false };
        readonly ScaleTransform _scale = new(1, 1);
        protected AppConfig Cfg = new();
        protected Color TileColor;

        protected TileView(int row, int col)
        {
            Row = row; Col = col;
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = _scale;
            Face.Child = FaceContent;
            Children.Add(Face);
            SizeChanged += (_, _) => Relayout();
        }

        protected double CornerRadiusPx => Face.CornerRadius.TopLeft;

        void Relayout()
        {
            double unit = Math.Min(ActualWidth / Math.Max(1, Config?.ColSpan ?? 1), ActualHeight / Math.Max(1, Config?.RowSpan ?? 1));
            unit = Math.Min(unit, Math.Min(ActualWidth, ActualHeight));
            double m = Math.Max(2, unit * 0.035);
            Face.Margin = new Thickness(m);
            double r = unit * 0.12;
            Face.CornerRadius = new CornerRadius(r);
            double w = Math.Max(0, ActualWidth - 2 * m), h = Math.Max(0, ActualHeight - 2 * m);
            FaceContent.Clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
            OnRelayout(w, h);
        }

        protected virtual void OnRelayout(double width, double height) { }

        /// <summary>Configure the tile. b == null means an empty cell.</summary>
        public abstract void Apply(ButtonConfig? b, AppConfig cfg);

        public virtual void UpdateLive(LiveContext c) { }

        /// <summary>Return true to receive drag moves instead of the deck treating it as a page swipe.</summary>
        public virtual bool CapturesDrag(Point local) => false;
        public virtual void DragMove(Point start, Point local) { }
        public virtual void DragEnd(Point local) { }

        /// <summary>Handle a tap. Return true if handled here; false lets the deck run the tile's action.</summary>
        public virtual bool Tap(Point local) => false;

        /// <summary>Widgets that do their own thing on press-and-hold (instead of opening the editor) return true here.</summary>
        public virtual bool HandlesLongPress => false;
        /// <summary>Called after ~0.65 s of holding still. Return true if handled (the editor won't open).</summary>
        public virtual bool LongPress(Point local) => false;

        /// <summary>Called when the tile's page is shown (true) or hidden/removed (false). Start/stop heavy work here.</summary>
        public virtual void SetActive(bool active) { }

        /// <summary>Tiles hosting a native window (web panel) can't be animated/overlaid; the deck hides them during transitions.</summary>
        public virtual bool HasNativeChild => false;
        public virtual void SetNativeVisible(bool visible) { }

        // ---------------------------------------------------------------- shared helpers
        protected void SetFaceStyle(Color c, bool empty = false)
        {
            TileColor = c;
            if (empty)
            {
                Face.Background = Theme.Brush(Color.FromArgb(10, 255, 255, 255));
                Face.BorderBrush = Theme.Brush(Color.FromArgb(18, 255, 255, 255));
                Face.BorderThickness = new Thickness(1);
                return;
            }
            Face.Background = new LinearGradientBrush(Theme.Mix(c, Theme.Bg, 0.45), Theme.Mix(c, Theme.Bg, 0.78), 90);
            Face.BorderBrush = Theme.Brush(Theme.WithAlpha(Theme.Mix(c, Colors.White, 0.3), 110));
            Face.BorderThickness = new Thickness(1.2);
        }

        protected void SetWidgetFace(Color c)
        {
            TileColor = c;
            Face.Background = new LinearGradientBrush(Theme.Mix(c, Theme.Bg, 0.82), Theme.Mix(c, Theme.Bg, 0.93), 90);
            Face.BorderBrush = Theme.Brush(Theme.WithAlpha(Theme.Mix(c, Colors.White, 0.2), 70));
            Face.BorderThickness = new Thickness(1);
        }

        protected void AddGloss()
        {
            FaceContent.Children.Add(new Border
            {
                IsHitTestVisible = false,
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(34, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.5),
                }, 90),
            });
        }

        /// <summary>Lay content out on a fixed design canvas (200 per cell) scaled by a Viewbox.</summary>
        protected Viewbox Design(UIElement content, out Grid canvas, bool hitTest = false)
        {
            int cs = Math.Max(1, Config?.ColSpan ?? 1), rs = Math.Max(1, Config?.RowSpan ?? 1);
            canvas = new Grid { Width = 200 * cs, Height = 200 * rs };
            canvas.Children.Add(content);
            return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, IsHitTestVisible = hitTest };
        }

        /// <summary>Finds the nearest element with a string Tag under a point (for tap regions inside widgets).</summary>
        protected string? RegionAt(Point local)
        {
            string? found = null;
            VisualTreeHelper.HitTest(this, null, r =>
            {
                for (DependencyObject? d = r.VisualHit; d != null && d != this; d = VisualTreeHelper.GetParent(d))
                    if (d is FrameworkElement fe && fe.Tag is string s && s.StartsWith("region:")) { found = s[7..]; return HitTestResultBehavior.Stop; }
                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(local));
            return found;
        }

        protected static TextBlock Text(double size, FontWeight weight, byte alpha = 255, Color? color = null) => new()
        {
            FontFamily = Theme.UiFont, FontSize = size, FontWeight = weight,
            Foreground = Theme.Brush(Theme.WithAlpha(color ?? Colors.White, alpha)),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        // ---------------------------------------------------------------- touch feedback
        public virtual void PressDown(Point local)
        {
            var lvl = Cfg.Animations;
            bool big = (Config?.RowSpan ?? 1) * (Config?.ColSpan ?? 1) > 1;
            double s = big ? 0.985 : 0.93;
            Theme.Animate(_scale, ScaleTransform.ScaleXProperty, s, 90, lvl);
            Theme.Animate(_scale, ScaleTransform.ScaleYProperty, s, 90, lvl);
            if (lvl != AnimationLevel.Full || Config == null) return;

            var p = TranslatePoint(local, FaceContent);
            double size = Math.Max(FaceContent.ActualWidth, FaceContent.ActualHeight) * (big ? 1.2 : 2.4);
            var st = new ScaleTransform(0.05, 0.05);
            var ripple = new Ellipse
            {
                Width = size, Height = size, Fill = Theme.Brush(Color.FromArgb(big ? (byte)50 : (byte)90, 255, 255, 255)),
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = st,
            };
            Canvas.SetLeft(ripple, p.X - size / 2);
            Canvas.SetTop(ripple, p.Y - size / 2);
            if (!FaceContent.Children.Contains(Ripples)) FaceContent.Children.Add(Ripples);
            Ripples.Children.Add(ripple);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            var grow = new DoubleAnimation(1, TimeSpan.FromMilliseconds(520)) { EasingFunction = ease };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(560)) { EasingFunction = ease };
            fade.Completed += (_, _) => Ripples.Children.Remove(ripple);
            ripple.BeginAnimation(OpacityProperty, fade);
        }

        public virtual void PressRelease()
        {
            var lvl = Cfg.Animations;
            var ease = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut };
            Theme.Animate(_scale, ScaleTransform.ScaleXProperty, 1, 260, lvl, ease);
            Theme.Animate(_scale, ScaleTransform.ScaleYProperty, 1, 260, lvl, ease);
            if (Config != null && !Config.IsWidget && lvl != AnimationLevel.Off)
            {
                var glow = new Border { Background = Theme.Brush(Theme.WithAlpha(Theme.Mix(TileColor, Colors.White, 0.5), 120)), IsHitTestVisible = false };
                FaceContent.Children.Add(glow);
                var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(lvl == AnimationLevel.Full ? 380 : 180));
                a.Completed += (_, _) => FaceContent.Children.Remove(glow);
                glow.BeginAnimation(OpacityProperty, a);
            }
        }

        public virtual void PressCancel()
        {
            Theme.Animate(_scale, ScaleTransform.ScaleXProperty, 1, 160, Cfg.Animations);
            Theme.Animate(_scale, ScaleTransform.ScaleYProperty, 1, 160, Cfg.Animations);
        }

        public void LongPressFlash()
        {
            PressCancel();
            if (Cfg.Animations == AnimationLevel.Off) return;
            var ring = new Border
            {
                BorderBrush = Theme.Brush(Theme.Accent(Cfg)), BorderThickness = new Thickness(4),
                CornerRadius = Face.CornerRadius, IsHitTestVisible = false,
            };
            FaceContent.Children.Add(ring);
            var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(700));
            a.Completed += (_, _) => FaceContent.Children.Remove(ring);
            ring.BeginAnimation(OpacityProperty, a);
        }
    }

    /// <summary>An empty cell.</summary>
    public sealed class EmptyTileView : TileView
    {
        public EmptyTileView(int row, int col) : base(row, col) { }
        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Cfg = cfg;
            Config = null;
            FaceContent.Children.Clear();
            SetFaceStyle(Colors.Gray, empty: true);
        }
    }
}
