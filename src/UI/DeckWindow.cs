using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TouchDeck.Core;
using TouchDeck.Services;
using Screen = System.Windows.Forms.Screen;

namespace TouchDeck.UI
{
    /// <summary>
    /// The deck itself: a borderless, always-on-top window filling the touchscreen.
    ///
    /// How it avoids bothering your game:
    ///  • WS_EX_NOACTIVATE + answering WM_MOUSEACTIVATE / WM_POINTERACTIVATE with "no activate"
    ///    means touching it never takes focus away from the game.
    ///  • Touches arrive as WM_POINTER messages. We handle them ourselves and never pass them to
    ///    DefWindowProc, which is the function that would turn them into mouse moves/clicks —
    ///    so the cursor doesn't jump to the touchscreen.
    /// </summary>
    public sealed class DeckWindow : Window
    {
        const uint MouseId = uint.MaxValue;
        static AppConfig Cfg => AppHost.Config;

        readonly Grid _root = new();
        readonly Grid _pageHost = new() { ClipToBounds = false };
        readonly TranslateTransform _drag = new();
        readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        readonly AmbientView _ambient;
        readonly Border _toast;
        readonly TextBlock _toastText;
        readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };
        readonly Dictionary<uint, TouchState> _touches = new();
        readonly Screen? _screen;
        readonly bool _preview;

        UniformGrid? _grid;
        List<DeckButtonView> _buttons = new();
        int _page;
        bool _ambientShown;
        bool _obsWasConnected;
        DateTime _lastInput = DateTime.Now;
        HwndSource? _source;

        sealed class TouchState
        {
            public Point Start, Last;
            public DateTime Down;
            public DeckButtonView? Button;
            public bool Moved, Consumed, Swiping;
        }

        public bool IsPreview => _preview;

        public DeckWindow()
        {
            _screen = FindScreen(Cfg);
            _preview = Cfg.PreviewWindow || _screen == null;

            Title = _preview ? (_screen == null ? "TouchDeck preview (touchscreen not found)" : "TouchDeck preview") : "TouchDeck";
            Background = Theme.Brush(Theme.Bg);
            ShowActivated = false; // never grab focus when we appear (e.g. at Windows startup)
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico"));
            if (_preview)
            {
                Width = 1000; Height = 540;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            else
            {
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                ShowInTaskbar = false;
                Topmost = true;
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = _screen!.Bounds.X; Top = _screen.Bounds.Y; Width = 400; Height = 200; // corrected in SourceInitialized
            }

            // subtle accent glow behind the keys
            var accent = Theme.Accent(Cfg);
            _root.Children.Add(new Border
            {
                IsHitTestVisible = false,
                Background = new RadialGradientBrush(Theme.WithAlpha(accent, 40), Theme.WithAlpha(accent, 0))
                { Center = new Point(0.5, -0.1), GradientOrigin = new Point(0.5, -0.1), RadiusX = 0.9, RadiusY = 1.1 },
            });

            _pageHost.RenderTransform = _drag;
            _root.Children.Add(_pageHost);
            _root.Children.Add(_dots);

            _ambient = new AmbientView(Cfg) { Visibility = Visibility.Collapsed, Opacity = 0, IsHitTestVisible = false };
            _root.Children.Add(_ambient);

            _toastText = new TextBlock { FontFamily = Theme.UiFont, FontSize = 16, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            _toast = new Border
            {
                Child = _toastText, Background = Theme.Brush(Color.FromArgb(230, 20, 22, 32)), CornerRadius = new CornerRadius(14),
                Padding = new Thickness(18, 10, 18, 10), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                BorderBrush = Theme.Brush(Color.FromArgb(60, 255, 255, 255)), BorderThickness = new Thickness(1),
                Opacity = 0, IsHitTestVisible = false, MaxWidth = 600,
            };
            _root.Children.Add(new Viewbox { Child = new Grid { Width = 720, Height = 360, Children = { _toast } }, IsHitTestVisible = false });
            Content = _root;

            _tick.Tick += (_, _) => OnTick();
            _holdTimer.Tick += (_, _) => CheckLongPress();
            _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Theme.Animate(_toast, OpacityProperty, 0, 300, Cfg.Animations); };

            SourceInitialized += OnSourceInitialized;
            Loaded += (_, _) => { PlaceOnScreen(); Rebuild(); _tick.Start(); };
            Closed += OnClosed;
            SizeChanged += (_, _) => UpdateDotsMargin();

            AppHost.Runner.Message += Toast;
            AppHost.Runner.NextPage += NextPage;
            AppHost.Runner.PreviousPage += PrevPage;
            AppHost.Runner.GoToPage += GoToPage;
            AppHost.Runner.ShowAmbient += ShowAmbientNow;
            AppHost.Obs.StateChanged += OnObsChanged;
            AppHost.Media.Changed += OnMediaChanged;
        }

        void OnClosed(object? sender, EventArgs e)
        {
            _tick.Stop(); _holdTimer.Stop(); _toastTimer.Stop();
            _ambient.Stop();
            AppHost.Runner.Message -= Toast;
            AppHost.Runner.NextPage -= NextPage;
            AppHost.Runner.PreviousPage -= PrevPage;
            AppHost.Runner.GoToPage -= GoToPage;
            AppHost.Runner.ShowAmbient -= ShowAmbientNow;
            AppHost.Obs.StateChanged -= OnObsChanged;
            AppHost.Media.Changed -= OnMediaChanged;
            _source?.RemoveHook(WndProc);
        }

        /// <summary>Configured monitor, else auto-detect: a non-primary screen with a ~2:1 shape, else the smallest non-primary screen.</summary>
        public static Screen? FindScreen(AppConfig cfg)
        {
            var screens = Screen.AllScreens;
            if (!string.IsNullOrEmpty(cfg.MonitorDevice))
            {
                var match = screens.FirstOrDefault(s => string.Equals(s.DeviceName, cfg.MonitorDevice, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }
            var others = screens.Where(s => !s.Primary).ToList();
            if (others.Count == 0) return null;
            static double Ratio(Screen s) => (double)Math.Max(s.Bounds.Width, s.Bounds.Height) / Math.Max(1, Math.Min(s.Bounds.Width, s.Bounds.Height));
            return others.FirstOrDefault(s => Math.Abs(Ratio(s) - 2.0) < 0.06)
                   ?? others.OrderBy(s => (long)s.Bounds.Width * s.Bounds.Height).First();
        }

        // ---------------------------------------------------------------- window setup
        void OnSourceInitialized(object? sender, EventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _source = HwndSource.FromHwnd(hwnd);
            _source.AddHook(WndProc);
            Native.DisableTouchFeedback(hwnd);
            if (!_preview)
            {
                long ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
                ex |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
                ex &= ~Native.WS_EX_APPWINDOW;
                Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
                PlaceOnScreen();
            }
        }

        void PlaceOnScreen()
        {
            if (_preview || _screen == null || _source == null) return;
            var b = _screen.Bounds; // physical pixels (the app is per-monitor DPI aware)
            Native.SetWindowPos(_source.Handle, Native.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW | Native.SWP_FRAMECHANGED);
        }

        // ---------------------------------------------------------------- input
        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case Native.WM_MOUSEACTIVATE when !_preview:
                    handled = true; return new IntPtr(Native.MA_NOACTIVATE);
                case Native.WM_POINTERACTIVATE when !_preview:
                    handled = true; return new IntPtr(Native.PA_NOACTIVATE);

                case Native.WM_POINTERDOWN:
                case Native.WM_POINTERUPDATE:
                case Native.WM_POINTERUP:
                {
                    uint id = Native.GetPointerId(wParam);
                    if (Native.GetPointerType(id, out var type) && type == Native.PT_MOUSE) break; // real mouse: normal handling
                    var p = PointFromScreen(new Point(Native.GetXLParam(lParam), Native.GetYLParam(lParam)));
                    try
                    {
                        if (msg == Native.WM_POINTERDOWN) OnDown(id, p);
                        else if (msg == Native.WM_POINTERUPDATE) OnMove(id, p);
                        else OnUp(id, p);
                    }
                    catch (Exception ex) { AppHost.Log(ex); }
                    handled = true; // NOT passing to DefWindowProc = no mouse emulation, cursor stays put
                    return IntPtr.Zero;
                }
                case Native.WM_POINTERWHEEL:
                case Native.WM_POINTERHWHEEL:
                case Native.WM_POINTERENTER:
                case Native.WM_POINTERLEAVE:
                {
                    uint id = Native.GetPointerId(wParam);
                    if (Native.GetPointerType(id, out var type) && type == Native.PT_MOUSE) break;
                    handled = true; return IntPtr.Zero;
                }
                case Native.WM_POINTERCAPTURECHANGED:
                {
                    uint id = Native.GetPointerId(wParam);
                    if (_touches.Remove(id, out var t)) t.Button?.PressCancel();
                    break;
                }

                // Mouse (or a touch panel that pretends to be a mouse)
                case Native.WM_LBUTTONDOWN: OnDown(MouseId, ClientToDip(lParam)); break;
                case Native.WM_MOUSEMOVE: if (_touches.ContainsKey(MouseId)) OnMove(MouseId, ClientToDip(lParam)); break;
                case Native.WM_LBUTTONUP: if (_touches.ContainsKey(MouseId)) OnUp(MouseId, ClientToDip(lParam)); break;
                case Native.WM_RBUTTONUP:
                {
                    var v = ButtonAt(ClientToDip(lParam));
                    if (v != null) AppHost.OpenEditor(_page, v.Row, v.Col);
                    break;
                }
            }
            return IntPtr.Zero;
        }

        Point ClientToDip(IntPtr lParam)
        {
            var px = new Point(Native.GetXLParam(lParam), Native.GetYLParam(lParam));
            return _source?.CompositionTarget?.TransformFromDevice.Transform(px) ?? px;
        }

        DeckButtonView? ButtonAt(Point p)
        {
            foreach (var v in _buttons)
            {
                if (v.ActualWidth <= 0) continue;
                var lp = TranslatePoint(p, v);
                if (lp.X >= 0 && lp.Y >= 0 && lp.X <= v.ActualWidth && lp.Y <= v.ActualHeight) return v;
            }
            return null;
        }

        void OnDown(uint id, Point p)
        {
            _lastInput = DateTime.Now;
            var t = new TouchState { Start = p, Last = p, Down = DateTime.Now };
            _touches[id] = t;
            if (_ambientShown)
            {
                // first touch just wakes the deck up
                t.Consumed = true;
                HideAmbient();
                return;
            }
            t.Button = ButtonAt(p);
            t.Button?.PressDown(TranslatePoint(p, t.Button));
            if (Cfg.LongPressToEdit) _holdTimer.Start();
        }

        void OnMove(uint id, Point p)
        {
            if (!_touches.TryGetValue(id, out var t) || t.Consumed) return;
            t.Last = p;
            double dx = p.X - t.Start.X, dy = p.Y - t.Start.Y;
            double slop = Math.Max(12, ActualWidth * 0.015);
            if (!t.Moved && Math.Sqrt(dx * dx + dy * dy) > slop)
            {
                t.Moved = true;
                t.Button?.PressCancel();
                t.Swiping = Math.Abs(dx) > Math.Abs(dy) && Cfg.Pages.Count > 1;
            }
            if (t.Swiping && Cfg.Animations != AnimationLevel.Off)
            {
                _drag.BeginAnimation(TranslateTransform.XProperty, null);
                bool edge = (dx > 0 && _page == 0) || (dx < 0 && _page == Cfg.Pages.Count - 1);
                _drag.X = dx * (edge ? 0.25 : 0.85); // rubber-band at the first/last page
            }
        }

        void OnUp(uint id, Point p)
        {
            if (!_touches.Remove(id, out var t)) return;
            if (_touches.Count == 0) _holdTimer.Stop();
            _lastInput = DateTime.Now;
            if (t.Consumed) return;

            if (t.Moved)
            {
                double dx = p.X - t.Start.X;
                if (t.Swiping && Math.Abs(dx) > ActualWidth * 0.12)
                {
                    if (dx < 0 && _page < Cfg.Pages.Count - 1) { ShowPage(_page + 1, +1); return; }
                    if (dx > 0 && _page > 0) { ShowPage(_page - 1, -1); return; }
                }
                Theme.Animate(_drag, TranslateTransform.XProperty, 0, 250, Cfg.Animations);
                return;
            }

            var b = t.Button;
            if (b == null) return;
            b.PressRelease();
            if (b.Config != null) _ = AppHost.Runner.RunAsync(b.Config);
        }

        void CheckLongPress()
        {
            if (_touches.Count == 0) { _holdTimer.Stop(); return; }
            foreach (var t in _touches.Values)
            {
                if (t.Consumed || t.Moved || t.Button == null) continue;
                if ((DateTime.Now - t.Down).TotalMilliseconds < 650) continue;
                t.Consumed = true;
                t.Button.LongPressFlash();
                AppHost.OpenEditor(_page, t.Button.Row, t.Button.Col);
            }
        }

        // ---------------------------------------------------------------- pages
        public void Rebuild()
        {
            if (Cfg.Pages.Count == 0) return;
            _page = Math.Clamp(_page, 0, Cfg.Pages.Count - 1);
            _ambient.ApplyConfig(Cfg);
            _pageHost.Children.Clear();
            _drag.BeginAnimation(TranslateTransform.XProperty, null);
            _drag.X = 0;
            (_grid, _buttons) = BuildPage(_page);
            _pageHost.Children.Add(_grid);
            UpdateDots();
            UpdateLive();
        }

        (UniformGrid, List<DeckButtonView>) BuildPage(int index)
        {
            var page = Cfg.Pages[index];
            var grid = new UniformGrid { Rows = Cfg.Rows, Columns = Cfg.Cols, RenderTransform = new TranslateTransform() };
            var views = new List<DeckButtonView>();
            for (int r = 0; r < Cfg.Rows; r++)
                for (int c = 0; c < Cfg.Cols; c++)
                {
                    var v = new DeckButtonView(r, c);
                    v.Apply(page.Get(r, c), Cfg);
                    grid.Children.Add(v);
                    views.Add(v);
                }
            return (grid, views);
        }

        void ShowPage(int index, int direction)
        {
            if (index < 0 || index >= Cfg.Pages.Count) return;
            if (index == _page && direction != 0) { Theme.Animate(_drag, TranslateTransform.XProperty, 0, 200, Cfg.Animations); return; }
            foreach (var t in _touches.Values) t.Button = null;

            var old = _grid;
            double fromX = _drag.X;
            _drag.BeginAnimation(TranslateTransform.XProperty, null);
            _drag.X = 0;
            _page = index;
            (_grid, _buttons) = BuildPage(index);
            _pageHost.Children.Add(_grid);
            UpdateDots();
            UpdateLive();

            if (old == null || direction == 0 || Cfg.Animations == AnimationLevel.Off)
            {
                if (old != null) _pageHost.Children.Remove(old);
                return;
            }
            double w = Math.Max(ActualWidth, 1);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            double ms = Cfg.Animations == AnimationLevel.Full ? 340 : 180;
            var oldT = (TranslateTransform)old.RenderTransform;
            var newT = (TranslateTransform)_grid.RenderTransform;
            oldT.X = fromX;
            newT.X = fromX + direction * w;
            var aOld = new DoubleAnimation(-direction * w, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
            aOld.Completed += (_, _) => _pageHost.Children.Remove(old);
            oldT.BeginAnimation(TranslateTransform.XProperty, aOld);
            newT.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        }

        void NextPage() => ShowPage(Math.Min(_page + 1, Cfg.Pages.Count - 1), +1);
        void PrevPage() => ShowPage(Math.Max(_page - 1, 0), -1);
        void GoToPage(int i) => ShowPage(Math.Clamp(i, 0, Cfg.Pages.Count - 1), i >= _page ? +1 : -1);

        void UpdateDots()
        {
            _dots.Children.Clear();
            int n = Cfg.Pages.Count;
            _dots.Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed;
            var accent = Theme.Accent(Cfg);
            for (int i = 0; i < n; i++)
            {
                _dots.Children.Add(new Border
                {
                    Width = i == _page ? 22 : 7, Height = 7, CornerRadius = new CornerRadius(3.5), Margin = new Thickness(3, 0, 3, 0),
                    Background = Theme.Brush(i == _page ? accent : Color.FromArgb(70, 255, 255, 255)),
                });
            }
            UpdateDotsMargin();
        }

        void UpdateDotsMargin()
        {
            bool dots = Cfg.Pages.Count > 1;
            double h = Math.Max(ActualHeight, 1);
            double bottom = dots ? Math.Max(14, h * 0.035) : 0;
            double pad = Math.Max(4, Math.Min(ActualWidth, ActualHeight) * 0.012);
            _pageHost.Margin = new Thickness(pad, pad, pad, pad + bottom);
            _dots.Margin = new Thickness(0, 0, 0, Math.Max(3, bottom * 0.25));
            double s = Math.Max(0.6, h / 360.0);
            _dots.LayoutTransform = new ScaleTransform(s, s);
        }

        // ---------------------------------------------------------------- live updates & idle
        void OnTick()
        {
            _ = RefreshMedia();
            UpdateLive();
            if (!_ambientShown && Cfg.IdleSeconds > 0 && _touches.Count == 0 && (DateTime.Now - _lastInput).TotalSeconds >= Cfg.IdleSeconds)
                ShowAmbient();
        }

        async System.Threading.Tasks.Task RefreshMedia()
        {
            try { await AppHost.Media.RefreshAsync(); } catch { }
        }

        void UpdateLive()
        {
            var stats = AppHost.Stats.Current;
            var np = AppHost.Media.Current;
            var now = DateTime.Now;
            foreach (var v in _buttons) v.UpdateLive(stats, np, AppHost.Obs, now);
            if (_ambientShown) _ambient.Update(stats, np, now);
        }

        void OnMediaChanged() => Dispatcher.InvokeAsync(UpdateLive);

        void OnObsChanged()
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (AppHost.Obs.Connected && !_obsWasConnected) _ = AppHost.Obs.RefreshMutes(AppHost.MuteInputsInUse());
                _obsWasConnected = AppHost.Obs.Connected;
                UpdateLive();
            });
        }

        void ShowAmbientNow() { _lastInput = DateTime.Now; ShowAmbient(); }

        void ShowAmbient()
        {
            if (_ambientShown) return;
            _ambientShown = true;
            _ambient.Visibility = Visibility.Visible;
            _ambient.Start();
            _ambient.Update(AppHost.Stats.Current, AppHost.Media.Current, DateTime.Now);
            Theme.Animate(_ambient, OpacityProperty, 1, 900, Cfg.Animations);
        }

        void HideAmbient()
        {
            if (!_ambientShown) return;
            _ambientShown = false;
            _lastInput = DateTime.Now;
            Theme.Animate(_ambient, OpacityProperty, 0, 350, Cfg.Animations, done: (_, _) =>
            {
                if (_ambientShown) return;
                _ambient.Visibility = Visibility.Collapsed;
                _ambient.Stop();
            });
        }

        public void Toast(string text)
        {
            Dispatcher.InvokeAsync(() =>
            {
                _toastText.Text = text;
                Theme.Animate(_toast, OpacityProperty, 1, 150, Cfg.Animations);
                _toastTimer.Stop();
                _toastTimer.Start();
            });
        }
    }
}
