using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TouchDeck.Core;
using TouchDeck.Services;
using TouchDeck.UI.Widgets;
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
    ///    DefWindowProc to avoid mouse promotion. We also protect the last position on another monitor
    ///    during native touch and repair late mouse promotion; mouse-emulating panels restore on release.
    /// </summary>
    public sealed class DeckWindow : Window
    {
        const uint MouseId = uint.MaxValue;
        static AppConfig Cfg => AppHost.Config;

        readonly Grid _root = new();
        readonly Grid _bgLayer = new() { IsHitTestVisible = false };
        AuroraBackground? _aurora;
        readonly Grid _pageHost = new() { ClipToBounds = false };
        readonly TranslateTransform _drag = new();
        readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        readonly AmbientView _ambient;
        readonly Border _alert;
        readonly TextBlock _alertIcon, _alertTitle, _alertUser, _alertDetail;
        readonly Queue<TwitchAlert> _alerts = new();
        bool _alertShowing;
        readonly Border _toast;
        readonly TextBlock _toastText;
        readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };
        readonly DispatcherTimer _cursorTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        readonly Dictionary<uint, TouchState> _touches = new();
        readonly Stack<int> _history = new();
        readonly ForegroundWatcher _fg = new();
        readonly Screen? _screen;
        readonly bool _preview;

        Grid? _grid;
        List<TileView> _tiles = new();
        int _page;
        bool _ambientShown;
        bool _obsWasConnected;
        DateTime _lastInput = DateTime.Now;
        HwndSource? _source;

        // per-game pages: where we came from, and what triggered the jump (so each trigger only undoes its own jump)
        int? _pageBeforeAuto;
        bool _autoFromGame;

        // Track the cursor independently of pointer/mouse message order.
        readonly CursorRestoreTracker _cursorTracker = new();
        readonly CursorWall _wall = new();
        readonly WindowKeeper _keeper = new();
        LiveStrip _live = null!;
        bool _nightAnimating;
        readonly System.Windows.Shapes.Rectangle _night = new() { Fill = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
        // update pop-up
        Grid _updateLayer = null!;
        Border _updateInstall = null!, _updateLater = null!;
        TextBlock _updateTitle = null!, _updateBody = null!;
        Services.UpdateChecker.Result? _pendingUpdate;
        string _dismissedUpdate = "";
        long _cursorRestoreUntil;
        long _lastNativeTouch = long.MinValue / 2;

        sealed class TouchState
        {
            public Point Start, Last;
            public DateTime Down;
            public TileView? Tile;
            public bool Moved, Consumed, Swiping, TileDrag, RestoreCursor, HoldFired, EditOpened;
            public Point StartLocal;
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

            _root.Children.Add(_bgLayer);
            BuildBackground();
            _pageHost.RenderTransform = _drag;
            _root.Children.Add(_pageHost);
            _root.Children.Add(_dots);

            _ambient = new AmbientView(Cfg) { Visibility = Visibility.Collapsed, Opacity = 0, IsHitTestVisible = false };
            _root.Children.Add(_ambient);
            // LIVE / REC strip on top of everything (pages and screensaver); the pages move down to make room.
            _live = new LiveStrip(Cfg);
            _live.VisibilityChangedByState += UpdateDotsMargin;
            _root.Children.Add(_live);
            _root.Children.Add(_night); // night dimming sits over everything except the update pop-up
            BuildUpdatePopup();

            // Twitch alert banner (above everything, even the screensaver)
            _alertIcon = new TextBlock { FontFamily = Theme.EmojiFont, FontSize = 54, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            _alertTitle = new TextBlock { FontFamily = Theme.UiFont, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Theme.Brush(Color.FromRgb(0xBF, 0x94, 0xFF)) };
            _alertUser = new TextBlock { FontFamily = Theme.UiFont, FontSize = 34, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 460 };
            _alertDetail = new TextBlock { FontFamily = Theme.UiFont, FontSize = 18, Foreground = Theme.Brush(Color.FromArgb(220, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 460 };
            var alertText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _alertTitle, _alertUser, _alertDetail } };
            _alert = new Border
            {
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _alertIcon, alertText } },
                Background = new LinearGradientBrush(Color.FromArgb(245, 0x3A, 0x1D, 0x7A), Color.FromArgb(245, 0x14, 0x10, 0x2A), 0),
                BorderBrush = Theme.Brush(Color.FromRgb(0x91, 0x46, 0xFF)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(20),
                Padding = new Thickness(26, 16, 30, 16), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0, IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.8, 0.8),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 0, Color = Color.FromRgb(0x91, 0x46, 0xFF), Opacity = 0.7 },
            };
            _root.Children.Add(new Viewbox { Child = new Grid { Width = 720, Height = 360, Children = { _alert } }, IsHitTestVisible = false });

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
            _cursorTimer.Tick += (_, _) => TrackCursor();
            _fg.Changed += OnForegroundChanged;

            SourceInitialized += OnSourceInitialized;
            Loaded += (_, _) =>
            {
                PlaceOnScreen();
                _page = FirstMainPage();
                Rebuild();
                _tick.Start();
                _fg.Start();
                _live.Resize(ActualHeight);
                _live.Start();
                // Hard wall: a real mouse can never wander onto the deck screen (only if there's another screen to stay on).
                if (!_preview && _screen != null && Screen.AllScreens.Length > 1)
                {
                    var b = _screen.Bounds;
                    // ClipCursor blocks a mouse-type panel's touches too, so only the hook is used when forced to that mode.
                    _wall.Start(new CursorWall.Rect(b.Left, b.Top, b.Right, b.Bottom), useClip: Cfg.PanelMouse != PanelMouseMode.On);
                    _keeper.Start(new CursorWall.Rect(b.Left, b.Top, b.Right, b.Bottom)); // and keep other apps' windows off it
                }
                if (!_preview && Cfg.PanelMouse != PanelMouseMode.Off) { TrackCursor(); _cursorTimer.Start(); }
            };
            Closed += OnClosed;
            SizeChanged += (_, _) =>
            {
                _live.Resize(ActualHeight);
                UpdateDotsMargin();
            };

            var r = AppHost.Runner;
            r.Message += Toast;
            r.NextPage += NextPage;
            r.PreviousPage += PrevPage;
            r.GoToPage += GoToPage;
            r.OpenFolder += OpenFolder;
            r.Back += GoBack;
            r.ShowAmbient += ShowAmbientNow;
            r.MicChanged += OnMicChanged;
            AppHost.Scenes.Changed += OnMicChanged;
            AppHost.Games.Started += OnGameStarted;
            AppHost.Games.Stopped += OnGameStopped;
            AppHost.Twitch.Alert += OnTwitchAlert;
            AppHost.Obs.StateChanged += OnObsChanged;
            AppHost.Media.Changed += OnMediaChanged;
        }

        void OnClosed(object? sender, EventArgs e)
        {
            _tick.Stop(); _holdTimer.Stop(); _toastTimer.Stop(); _cursorTimer.Stop(); _fg.Stop();
            _wall.Dispose();
            _live.Stop();
            _keeper.Dispose();
            foreach (var t in _tiles) { try { t.SetActive(false); } catch { } }
            _ambient.SetActive(false);
            _aurora?.Stop();
            var r = AppHost.Runner;
            r.Message -= Toast;
            r.NextPage -= NextPage;
            r.PreviousPage -= PrevPage;
            r.GoToPage -= GoToPage;
            r.OpenFolder -= OpenFolder;
            r.Back -= GoBack;
            r.ShowAmbient -= ShowAmbientNow;
            r.MicChanged -= OnMicChanged;
            AppHost.Scenes.Changed -= OnMicChanged;
            AppHost.Games.Started -= OnGameStarted;
            AppHost.Games.Stopped -= OnGameStopped;
            AppHost.Twitch.Alert -= OnTwitchAlert;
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
            // Lock on to the screen Windows has mapped the touchscreen (HID digitizer) to.
            var touched = TouchMonitor.Find()
                .Select(t => screens.FirstOrDefault(s => string.Equals(s.DeviceName, t.MonitorDevice, StringComparison.OrdinalIgnoreCase)))
                .Where(s => s != null).Select(s => s!).ToList();
            var touchDeck = touched.FirstOrDefault(s => !s.Primary);
            if (touchDeck != null) return touchDeck;
            // Touch mapped to the main screen: either the mapping is wrong, or Windows made the touchscreen the
            // main display. If that main screen is deck-shaped (2:1) and no other screen is, it's the deck.
            var pri = touched.FirstOrDefault(s => s.Primary);
            if (pri != null && IsDeckShaped(pri) && !screens.Any(s => !s.Primary && IsDeckShaped(s))) return pri;
            // No touchscreen yet, or Windows mapped it to the main screen (needs calibrating): guess from shape.
            var others = screens.Where(s => !s.Primary).ToList();
            if (others.Count == 0) return null;
            static double Ratio(Screen s) => (double)Math.Max(s.Bounds.Width, s.Bounds.Height) / Math.Max(1, Math.Min(s.Bounds.Width, s.Bounds.Height));
            return others.FirstOrDefault(s => Math.Abs(Ratio(s) - 2.0) < 0.06)
                   ?? others.OrderBy(s => (long)s.Bounds.Width * s.Bounds.Height).First();
        }

        static bool IsDeckShaped(Screen s) =>
            Math.Abs((double)Math.Max(s.Bounds.Width, s.Bounds.Height) / Math.Max(1, Math.Min(s.Bounds.Width, s.Bounds.Height)) - 2.0) < 0.06;

        /// <summary>Non-null when Windows has mapped the touchscreen to the main screen (touches would land there).</summary>
        public static string? TouchMappingWarning()
        {
            var screens = Screen.AllScreens;
            if (screens.Length < 2) return null;
            var touch = TouchMonitor.Find();
            if (touch.Count == 0) return null;
            var mapped = touch.Select(t => screens.FirstOrDefault(s => string.Equals(s.DeviceName, t.MonitorDevice, StringComparison.OrdinalIgnoreCase))).ToList();
            if (mapped.Any(s => s != null && !s.Primary) || !mapped.Any(s => s != null && s.Primary)) return null;
            var pri = screens.First(s => s.Primary);
            if (IsDeckShaped(pri) && !screens.Any(s => !s.Primary && IsDeckShaped(s)))
                return "Windows has made your touchscreen your MAIN display (so the taskbar and new windows go there). "
                     + "Fix: Settings → System → Display → click your normal monitor → tick \"Make this my main display\". TouchDeck still uses the touchscreen for the deck.";
            return "Windows has linked your touchscreen to your MAIN screen, so touches will land there instead of on the deck. "
                 + "Fix it once: Start menu → \"Calibrate the screen for pen or touch input\" → Setup… → Touch input, then tap the small screen. "
                 + "(Until then the deck screen is guessed from its shape.)";
        }

        /// <summary>How the deck screen was chosen, plus a warning if Windows mapped the touchscreen to the main screen.</summary>
        public static string ScreenReason(AppConfig cfg)
        {
            var screens = Screen.AllScreens;
            if (!string.IsNullOrEmpty(cfg.MonitorDevice) && screens.Any(s => string.Equals(s.DeviceName, cfg.MonitorDevice, StringComparison.OrdinalIgnoreCase)))
                return "chosen by you";
            var touch = TouchMonitor.Find();
            if (touch.Count == 0) return "no touchscreen detected yet, guessed from screen shape";
            var mapped = touch.Select(t => screens.FirstOrDefault(s => string.Equals(s.DeviceName, t.MonitorDevice, StringComparison.OrdinalIgnoreCase))).ToList();
            if (mapped.Any(s => s != null && !s.Primary)) return "locked on to your touchscreen";
            if (mapped.Any(s => s != null && s.Primary && IsDeckShaped(s))) return "locked on to your touchscreen (it's set as your main display)";
            if (mapped.Any(s => s != null && s.Primary) && screens.Length > 1)
                return "⚠ touchscreen is linked to your main screen";
            return "guessed from screen shape";
        }

        void BuildBackground()
        {
            _aurora?.Stop();
            _aurora = null;
            _bgLayer.Children.Clear();
            var accent = Theme.Accent(Cfg);
            switch (Cfg.Background)
            {
                case BackgroundStyle.Solid:
                    _bgLayer.Background = Theme.Brush(Theme.Parse(Cfg.BackgroundColor, Theme.Bg));
                    break;
                case BackgroundStyle.Image:
                    _bgLayer.Background = Theme.Brush(Theme.Bg);
                    var img = Theme.LoadImage(Cfg.BackgroundImage, 2200);
                    if (img != null) _bgLayer.Children.Add(new Image { Source = img, Stretch = Stretch.UniformToFill });
                    _bgLayer.Children.Add(new Border { Background = Brushes.Black, Opacity = Cfg.BackgroundDim });
                    break;
                case BackgroundStyle.Aurora:
                    _bgLayer.Background = Theme.Brush(Theme.Bg);
                    _aurora = new AuroraBackground(accent, Color.FromRgb(0x00, 0xC2, 0xFF), Color.FromRgb(0xFF, 0x5C, 0x93), 70);
                    _bgLayer.Children.Add(_aurora);
                    _aurora.Start(Cfg.Animations);
                    break;
                default:
                    _bgLayer.Background = Theme.Brush(Theme.Bg);
                    _bgLayer.Children.Add(new Border
                    {
                        Background = new RadialGradientBrush(Theme.WithAlpha(accent, 40), Theme.WithAlpha(accent, 0))
                        { Center = new Point(0.5, -0.1), GradientOrigin = new Point(0.5, -0.1), RadiusX = 0.9, RadiusY = 1.1 },
                    });
                    break;
            }
        }

        // ---------------------------------------------------------------- window setup
        void OnSourceInitialized(object? sender, EventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _source = HwndSource.FromHwnd(hwnd);
            _source.AddHook(WndProc);
            TouchMonitor.RegisterNotifications(hwnd);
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
                        _lastNativeTouch = Environment.TickCount64;
                        if (msg == Native.WM_POINTERDOWN)
                        {
                            TrackCursor();
                            bool protect = ShouldProtectCursor(knownTouch: true);
                            OnDown(id, p);
                            if (_touches.TryGetValue(id, out var touch)) touch.RestoreCursor = protect;
                            TrackCursor();
                        }
                        else if (msg == Native.WM_POINTERUPDATE) { OnMove(id, p); TrackCursor(); }
                        else
                        {
                            bool protect = _touches.TryGetValue(id, out var touch) && touch.RestoreCursor;
                            OnUp(id, p);
                            if (protect) FinishCursorProtection();
                        }
                    }
                    catch (Exception ex) { AppHost.Log(ex); }
                    handled = true; // Avoid mouse promotion; cursor repair also covers drivers that already moved it.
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
                case TouchMonitor.WM_POINTERDEVICECHANGE:
                    // Touchscreen plugged in / removed / re-mapped: move the deck if the auto-chosen screen changed.
                    if (string.IsNullOrEmpty(Cfg.MonitorDevice))
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            var now = FindScreen(Cfg);
                            if (now?.DeviceName != _screen?.DeviceName) AppHost.RecreateDeck();
                        }), DispatcherPriority.Background);
                    }
                    break;
                case Native.WM_POINTERCAPTURECHANGED:
                {
                    uint id = Native.GetPointerId(wParam);
                    if (_touches.Remove(id, out var t))
                    {
                        t.Tile?.PressCancel();
                        if (t.TileDrag && t.Moved) t.Tile?.DragEnd(t.Last);
                        if (t.RestoreCursor) FinishCursorProtection();
                    }
                    break;
                }

                // Mouse (or a touch panel that pretends to be a mouse).
                case Native.WM_LBUTTONDOWN:
                {
                    bool promotedTouch = Native.IsTouchPromotedMouseMessage();
                    if (promotedTouch && HasRecentNativeTouch()) { handled = true; return IntPtr.Zero; }
                    TrackCursor();
                    bool protect = ShouldProtectCursor(promotedTouch);
                    OnDown(MouseId, ClientToDip(lParam));
                    if (_touches.TryGetValue(MouseId, out var t)) t.RestoreCursor = protect;
                    break;
                }
                case Native.WM_MOUSEMOVE:
                    if (Native.IsTouchPromotedMouseMessage() && HasRecentNativeTouch()) { handled = true; return IntPtr.Zero; }
                    if (_touches.ContainsKey(MouseId)) OnMove(MouseId, ClientToDip(lParam));
                    break;
                case Native.WM_LBUTTONUP:
                    if (Native.IsTouchPromotedMouseMessage() && HasRecentNativeTouch() && !_touches.ContainsKey(MouseId))
                    { handled = true; return IntPtr.Zero; }
                    if (_touches.TryGetValue(MouseId, out var up))
                    {
                        bool restore = up.RestoreCursor;
                        OnUp(MouseId, ClientToDip(lParam));
                        if (restore) FinishCursorProtection();
                    }
                    break;
                case Native.WM_RBUTTONUP:
                {
                    if (Native.IsTouchPromotedMouseMessage() && HasRecentNativeTouch()) { handled = true; return IntPtr.Zero; }
                    var v = TileAt(ClientToDip(lParam));
                    if (v != null) AppHost.OpenEditor(_page, v.Row, v.Col);
                    break;
                }
            }
            return IntPtr.Zero;
        }

        bool HasRecentNativeTouch() => _touches.Keys.Any(id => id != MouseId)
            || Environment.TickCount64 - _lastNativeTouch <= CursorRestoreTracker.RepairTailMs;

        bool ShouldProtectCursor(bool knownTouch) => !_preview &&
            _cursorTracker.CanProtect(Cfg.PanelMouse, knownTouch, Environment.TickCount64);

        void TrackCursor()
        {
            if (_preview || _screen == null || Cfg.PanelMouse == PanelMouseMode.Off || !Native.GetCursorPos(out var p)) return;
            var b = _screen.Bounds;
            bool onDeck = b.Contains(p.X, p.Y);
            long now = Environment.TickCount64;
            _cursorTracker.Observe(new CursorPoint(p.X, p.Y), onDeck, now);
            // Native touch works without the mouse position, so restore even during gestures. A mouse-only
            // panel needs its cursor until release, or dragging/clicking would be broken.
            bool activeNativeTouch = _touches.Any(pair => pair.Key != MouseId && pair.Value.RestoreCursor);
            bool activeMouseGesture = _touches.TryGetValue(MouseId, out var mouse) && !mouse.EditOpened;
            if (onDeck && !activeMouseGesture && (activeNativeTouch || now < _cursorRestoreUntil)
                && _cursorTracker.LastOutside is CursorPoint target)
            {
                Native.SetCursorPos(target.X, target.Y);
            }
        }

        void FinishCursorProtection()
        {
            // Repair immediately, and catch late driver/Windows mouse promotion for a short bounded period.
            _cursorRestoreUntil = Environment.TickCount64 + CursorRestoreTracker.RepairTailMs;
            TrackCursor();
        }

        Point ClientToDip(IntPtr lParam)
        {
            var px = new Point(Native.GetXLParam(lParam), Native.GetYLParam(lParam));
            return _source?.CompositionTarget?.TransformFromDevice.Transform(px) ?? px;
        }

        TileView? TileAt(Point p)
        {
            foreach (var v in _tiles)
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
            if (_updateLayer.Visibility == Visibility.Visible)
            {
                t.Consumed = true;
                if (Hit(_updateInstall, p)) InstallPendingUpdate();
                else if (Hit(_updateLater, p)) DismissUpdate();
                return;
            }
            if (_ambientShown)
            {
                // first touch just wakes the deck up
                t.Consumed = true;
                HideAmbient();
                return;
            }
            t.Tile = TileAt(p);
            if (t.Tile == null) return;
            var local = TranslatePoint(p, t.Tile);
            t.StartLocal = local;
            t.TileDrag = t.Tile.CapturesDrag(local);
            t.Tile.PressDown(local);
            if ((Cfg.LongPressToEdit || t.Tile.HandlesLongPress || !string.IsNullOrWhiteSpace(t.Tile.Config?.HoldScript)) && !t.TileDrag) _holdTimer.Start();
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
                if (!t.TileDrag)
                {
                    t.Tile?.PressCancel();
                    t.Swiping = Math.Abs(dx) > Math.Abs(dy) && (SwipeTargets().Count > 1 || IsFolder(_page));
                    if (t.Swiping) SetNativeVisible(false);
                }
            }
            if (t.TileDrag && t.Moved && t.Tile != null)
            {
                t.Tile.DragMove(TranslatePoint(t.Start, t.Tile), TranslatePoint(p, t.Tile));
                return;
            }
            if (t.Swiping && Cfg.Animations != AnimationLevel.Off)
            {
                _drag.BeginAnimation(TranslateTransform.XProperty, null);
                var list = SwipeTargets();
                int idx = list.IndexOf(_page);
                bool edge = IsFolder(_page) ? dx < 0 : (dx > 0 && idx <= 0) || (dx < 0 && idx >= list.Count - 1);
                _drag.X = dx * (edge ? 0.25 : 0.85); // rubber-band at the ends
            }
        }

        void OnUp(uint id, Point p)
        {
            if (!_touches.Remove(id, out var t)) return;
            if (_touches.Count == 0) _holdTimer.Stop();
            _lastInput = DateTime.Now;
            if (t.Consumed) return;

            if (t.TileDrag && t.Moved && t.Tile != null)
            {
                t.Tile.PressCancel();
                t.Tile.DragEnd(TranslatePoint(p, t.Tile));
                return;
            }

            if (t.Moved)
            {
                double dx = p.X - t.Start.X;
                if (t.Swiping && Math.Abs(dx) > ActualWidth * 0.12)
                {
                    if (IsFolder(_page)) { if (dx > 0) { GoBack(); return; } }
                    else
                    {
                        var list = SwipeTargets();
                        int idx = list.IndexOf(_page);
                        if (dx < 0 && idx >= 0 && idx < list.Count - 1) { ShowPage(list[idx + 1], +1); return; }
                        if (dx > 0 && idx > 0) { ShowPage(list[idx - 1], -1); return; }
                    }
                }
                Theme.Animate(_drag, TranslateTransform.XProperty, 0, 250, Cfg.Animations, done: (_, _) => SetNativeVisible(true));
                return;
            }

            var tile = t.Tile;
            if (tile == null) return;
            tile.PressRelease();
            var local = TranslatePoint(p, tile);
            if (tile.Tap(local)) return;
            if (tile.Config != null) RunKey(tile);
        }

        void RunKey(TileView tile)
        {
            if (tile.Config != null && AppHost.PressItem(tile.Config)) tile.Apply(tile.Config, Cfg);
        }

        void CheckLongPress()
        {
            if (_touches.Count == 0) { _holdTimer.Stop(); return; }
            foreach (var t in _touches.Values)
            {
                if (t.Moved || t.TileDrag || t.Tile == null) continue;
                double held = (DateTime.Now - t.Down).TotalMilliseconds;
                var hold = t.Tile.Config?.HoldScript;
                if (!string.IsNullOrWhiteSpace(hold))
                {
                    // keys with a hold action: hold ½ s = run it; keep holding 2.5 s = edit
                    if (!t.HoldFired && held >= 500)
                    {
                        t.HoldFired = true;
                        t.Consumed = true;
                        t.Tile.LongPressFlash();
                        ClickSound.Play(Cfg);
                        _ = MacroRunner.RunAsync(hold, AppHost.Runner);
                    }
                    if (t.EditOpened || held < 2500 || !Cfg.LongPressToEdit) continue;
                    t.EditOpened = true; // only open the editor once
                }
                else
                {
                    if (t.Consumed || held < 650) continue;
                    if (t.Tile.HandlesLongPress && t.Tile.LongPress(t.StartLocal))
                    {
                        t.Consumed = true;
                        t.Tile.LongPressFlash();
                        continue;
                    }
                    if (!Cfg.LongPressToEdit) continue;
                }
                t.Consumed = true;
                t.Tile.LongPressFlash();
                t.EditOpened = true;
                if (t.RestoreCursor) FinishCursorProtection();
                var anchor = t.Tile.Config;
                AppHost.OpenEditor(_page, anchor?.Row ?? t.Tile.Row, anchor?.Col ?? t.Tile.Col);
            }
        }

        // ---------------------------------------------------------------- pages & navigation
        static bool IsFolder(int i) => i >= 0 && i < Cfg.Pages.Count && Cfg.Pages[i].IsFolder;
        /// <summary>Pages you can swipe to (and that get a dot): not folders, and not empty — an empty page is
        /// skipped unless you're on it. Falls back to every non-folder page if all are empty.</summary>
        List<int> SwipeTargets()
        {
            var all = Enumerable.Range(0, Cfg.Pages.Count).Where(i => !Cfg.Pages[i].IsFolder).ToList();
            var used = all.Where(i => Cfg.Pages[i].Buttons.Count > 0 || i == _page).ToList();
            return used.Count > 0 ? used : all;
        }
        int FirstMainPage() { var l = SwipeTargets(); return l.Count > 0 ? l[0] : 0; }

        public void Rebuild()
        {
            if (Cfg.Pages.Count == 0) return;
            _page = Math.Clamp(_page, 0, Cfg.Pages.Count - 1);
            _ambient.ApplyConfig(Cfg);
            foreach (var t in _tiles) t.SetActive(false);
            _pageHost.Children.Clear();
            _drag.BeginAnimation(TranslateTransform.XProperty, null);
            _drag.X = 0;
            (_grid, _tiles) = BuildPage(_page);
            _pageHost.Children.Add(_grid);
            if (!_ambientShown) foreach (var t in _tiles) t.SetActive(true);
            UpdateDots();
            UpdateLive();
        }

        public void RebuildLook()
        {
            BuildBackground();
            Rebuild();
        }

        (Grid, List<TileView>) BuildPage(int index)
        {
            var page = Cfg.Pages[index];
            int rows = Cfg.Rows, cols = Cfg.Cols;
            var grid = new Grid { RenderTransform = new TranslateTransform() };
            for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition());
            for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            var covered = new bool[rows, cols];
            var views = new List<TileView>();
            // items (keys and widgets), largest first so overlaps never hide a big widget
            foreach (var b in page.Buttons.Where(b => b.Row < rows && b.Col < cols).OrderByDescending(b => b.RowSpan * b.ColSpan))
            {
                int rs = Math.Min(Math.Max(1, b.RowSpan), rows - b.Row), cs = Math.Min(Math.Max(1, b.ColSpan), cols - b.Col);
                bool clash = false;
                for (int r = b.Row; r < b.Row + rs; r++) for (int c = b.Col; c < b.Col + cs; c++) clash |= covered[r, c];
                if (clash) continue;
                for (int r = b.Row; r < b.Row + rs; r++) for (int c = b.Col; c < b.Col + cs; c++) covered[r, c] = true;
                var v = TileFactory.Create(b, b.Row, b.Col);
                Grid.SetRow(v, b.Row); Grid.SetColumn(v, b.Col); Grid.SetRowSpan(v, rs); Grid.SetColumnSpan(v, cs);
                try { v.Apply(b, Cfg); } catch (Exception ex) { AppHost.Log(ex); }
                grid.Children.Add(v);
                views.Add(v);
            }
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    if (covered[r, c]) continue;
                    var v = new EmptyTileView(r, c);
                    Grid.SetRow(v, r); Grid.SetColumn(v, c);
                    v.Apply(null, Cfg);
                    grid.Children.Add(v);
                    views.Add(v);
                }
            return (grid, views);
        }

        void SetNativeVisible(bool visible)
        {
            foreach (var t in _tiles) if (t.HasNativeChild) t.SetNativeVisible(visible && !_ambientShown);
        }

        void ShowPage(int index, int direction)
        {
            if (index < 0 || index >= Cfg.Pages.Count) return;
            if (index == _page) { Theme.Animate(_drag, TranslateTransform.XProperty, 0, 200, Cfg.Animations, done: (_, _) => SetNativeVisible(true)); return; }
            foreach (var t in _touches.Values) t.Tile = null;

            var old = _grid;
            var oldTiles = _tiles;
            foreach (var t in oldTiles) { t.SetActive(false); if (t.HasNativeChild) t.SetNativeVisible(false); }
            double fromX = _drag.X;
            _drag.BeginAnimation(TranslateTransform.XProperty, null);
            _drag.X = 0;
            _page = index;
            (_grid, _tiles) = BuildPage(index);
            _pageHost.Children.Add(_grid);
            if (!_ambientShown) foreach (var t in _tiles) t.SetActive(true);
            UpdateDots();
            UpdateLive();

            if (old == null || direction == 0 || Cfg.Animations == AnimationLevel.Off)
            {
                if (old != null) _pageHost.Children.Remove(old);
                return;
            }
            SetNativeVisible(false);
            double w = Math.Max(ActualWidth, 1);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            double ms = Cfg.Animations == AnimationLevel.Full ? 340 : 180;
            var oldT = (TranslateTransform)old.RenderTransform;
            var newT = (TranslateTransform)_grid.RenderTransform;
            oldT.X = fromX;
            newT.X = fromX + direction * w;
            var aOld = new DoubleAnimation(-direction * w, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
            aOld.Completed += (_, _) => { _pageHost.Children.Remove(old); SetNativeVisible(true); };
            oldT.BeginAnimation(TranslateTransform.XProperty, aOld);
            newT.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        }

        void NextPage()
        {
            var l = SwipeTargets(); int i = l.IndexOf(_page);
            if (i >= 0 && i < l.Count - 1) ShowPage(l[i + 1], +1);
        }

        void PrevPage()
        {
            var l = SwipeTargets(); int i = l.IndexOf(_page);
            if (i > 0) ShowPage(l[i - 1], -1);
        }

        void GoToPage(int i)
        {
            i = Math.Clamp(i, 0, Cfg.Pages.Count - 1);
            if (IsFolder(i)) { OpenFolder(i); return; }
            _history.Clear();
            ShowPage(i, i >= _page ? +1 : -1);
        }

        void OpenFolder(int i)
        {
            if (i < 0 || i >= Cfg.Pages.Count || i == _page) return;
            _history.Push(_page);
            ShowPage(i, +1);
        }

        void GoBack()
        {
            int target = _history.Count > 0 ? _history.Pop() : FirstMainPage();
            ShowPage(target, -1);
        }

        /// <summary>Steam/linked game started: show the deck page whose "show when playing" list has the game.</summary>
        void OnGameStarted(GameInfo game)
        {
            if (!Cfg.GamePagesFromSteam) return;
            int match = Cfg.Pages.FindIndex(p => SceneLogic.SplitApps(p.AutoApps).Any(a =>
                a.Equals(game.Name, StringComparison.OrdinalIgnoreCase) || (game.Exe != "" && a.Equals(SceneLogic.StripExe(game.Exe), StringComparison.OrdinalIgnoreCase))));
            if (match < 0 || match == _page) return;
            _pageBeforeAuto ??= _page;
            _autoFromGame = true;
            ShowPage(match, +1);
        }

        void OnGameStopped(GameInfo game)
        {
            if (!_pageBeforeAuto.HasValue || !_autoFromGame) return;
            bool wasGamePage = SceneLogic.SplitApps(Cfg.Pages[Math.Clamp(_page, 0, Cfg.Pages.Count - 1)].AutoApps)
                .Any(a => a.Equals(game.Name, StringComparison.OrdinalIgnoreCase) || a.Equals(game.Exe, StringComparison.OrdinalIgnoreCase));
            if (!wasGamePage) return;
            int back = Math.Clamp(_pageBeforeAuto.Value, 0, Cfg.Pages.Count - 1);
            _pageBeforeAuto = null;
            _autoFromGame = false;
            ShowPage(back, -1);
        }

        void OnForegroundChanged(string app)
        {
            if (!Cfg.AutoPages || app.Length == 0) return;
            int match = Cfg.Pages.FindIndex(p => p.AutoApps.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(a => string.Equals(a.Replace(".exe", "", StringComparison.OrdinalIgnoreCase), app, StringComparison.OrdinalIgnoreCase)));
            if (match >= 0)
            {
                if (match == _page) return;
                _pageBeforeAuto ??= _page;
                ShowPage(match, +1);
            }
            else if (_pageBeforeAuto.HasValue && !_autoFromGame)
            {
                int back = Math.Clamp(_pageBeforeAuto.Value, 0, Cfg.Pages.Count - 1);
                _pageBeforeAuto = null;
                ShowPage(back, -1);
            }
        }

        void UpdateDots()
        {
            _dots.Children.Clear();
            var list = SwipeTargets();
            var accent = Theme.Accent(Cfg);
            if (IsFolder(_page))
            {
                _dots.Visibility = Visibility.Visible;
                _dots.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 2, 10, 2), Background = Theme.Brush(Color.FromArgb(60, 255, 255, 255)),
                    Child = new TextBlock { Text = "‹  " + Cfg.Pages[_page].Name, FontFamily = Theme.UiFont, FontSize = 11, Foreground = Brushes.White },
                });
            }
            else
            {
                _dots.Visibility = list.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                _dots.Children.Add(new TextBlock
                {
                    Text = Cfg.Pages[_page].Name, FontFamily = Theme.UiFont, FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Theme.Brush(Color.FromArgb(170, 255, 255, 255)), Margin = new Thickness(0, 0, 8, 0),
                });
                foreach (var i in list)
                {
                    _dots.Children.Add(new Border
                    {
                        Width = i == _page ? 22 : 7, Height = 7, CornerRadius = new CornerRadius(3.5), Margin = new Thickness(3, 0, 3, 0),
                        Background = Theme.Brush(i == _page ? accent : Color.FromArgb(70, 255, 255, 255)),
                    });
                }
            }
            UpdateDotsMargin();
        }

        void UpdateDotsMargin()
        {
            bool dots = _dots.Visibility == Visibility.Visible;
            double h = Math.Max(ActualHeight, 1);
            double bottom = dots ? Math.Max(14, h * 0.035) : 0;
            double pad = Math.Max(4, Math.Min(ActualWidth, ActualHeight) * 0.012);
            double top = _live != null && _live.Visibility == Visibility.Visible ? _live.Height : 0; // room for the LIVE strip
            _pageHost.Margin = new Thickness(pad, pad + top, pad, pad + bottom);
            _dots.Margin = new Thickness(0, 0, 0, Math.Max(3, bottom * 0.25));
            double s = Math.Max(0.6, h / 360.0);
            _dots.LayoutTransform = new ScaleTransform(s, s);
        }

        // ---------------------------------------------------------------- live updates & idle
        void OnTick()
        {
            MaybeShowUpdate();
            double nightTarget = Cfg.NightDim && NightSchedule.IsNight(DateTime.Now, Cfg.NightFrom, Cfg.NightTo) ? Cfg.NightLevel : 0;
            if (Math.Abs(_night.Opacity - nightTarget) > 0.01 && !_nightAnimating)
            {
                _nightAnimating = true;
                Theme.Animate(_night, OpacityProperty, nightTarget, 1500, Cfg.Animations, done: (_, _) => _nightAnimating = false);
            }
            _ = RefreshMedia();
            AppHost.Fps.Sample();
            UpdateLive();
            if (!_ambientShown && Cfg.IdleSeconds > 0 && _touches.Count == 0 && (DateTime.Now - _lastInput).TotalSeconds >= Cfg.IdleSeconds)
                ShowAmbient();
        }

        async System.Threading.Tasks.Task RefreshMedia()
        {
            try { await AppHost.Media.RefreshAsync(); } catch { }
        }

        LiveContext Live() => new()
        {
            Stats = AppHost.Stats.Current, Media = AppHost.Media.Current, Obs = AppHost.Obs, Fps = AppHost.Fps, Now = DateTime.Now,
        };

        void UpdateLive()
        {
            var c = Live();
            if (_ambientShown) { _ambient.Update(c); return; }
            foreach (var v in _tiles)
            {
                try { v.UpdateLive(c); } catch (Exception ex) { AppHost.Log(ex); }
            }
        }

        void OnMediaChanged() => Dispatcher.InvokeAsync(UpdateLive);
        void OnMicChanged() => Dispatcher.InvokeAsync(UpdateLive);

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
            foreach (var t in _tiles) t.SetActive(false); // stop visualisers, cameras, polling while hidden
            SetNativeVisible(false);
            _ambient.Visibility = Visibility.Visible;
            _ambient.SetActive(true);
            _ambient.Update(Live());
            Theme.Animate(_ambient, OpacityProperty, 1, 900, Cfg.Animations);
        }

        void HideAmbient()
        {
            if (!_ambientShown) return;
            _ambientShown = false;
            _lastInput = DateTime.Now;
            foreach (var t in _tiles) t.SetActive(true);
            UpdateLive();
            Theme.Animate(_ambient, OpacityProperty, 0, 350, Cfg.Animations, done: (_, _) =>
            {
                if (_ambientShown) return;
                _ambient.Visibility = Visibility.Collapsed;
                _ambient.SetActive(false);
                SetNativeVisible(true);
            });
        }

        void OnTwitchAlert(TwitchAlert a) => Dispatcher.InvokeAsync(() =>
        {
            _alerts.Enqueue(a);
            if (!_alertShowing) ShowNextAlert();
        });

        void ShowNextAlert()
        {
            if (_alerts.Count == 0) { _alertShowing = false; return; }
            _alertShowing = true;
            var a = _alerts.Dequeue();
            (_alertIcon.Text, _alertTitle.Text) = a.Kind switch
            {
                "follow" => ("💜", "NEW FOLLOWER"),
                "sub" => ("⭐", "NEW SUB"),
                "gift" => ("🎁", "GIFTED SUBS"),
                "cheer" => ("💎", "BITS"),
                "raid" => ("🚀", "RAID"),
                _ => ("🔔", "ALERT"),
            };
            _alertUser.Text = a.User;
            _alertDetail.Text = a.Detail;
            if (Cfg.TwitchAlertSound) { try { System.Media.SystemSounds.Asterisk.Play(); } catch { } }
            var st = (ScaleTransform)_alert.RenderTransform;
            var lvl = Cfg.Animations;
            var pop = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut };
            st.ScaleX = st.ScaleY = 0.8;
            Theme.Animate(st, ScaleTransform.ScaleXProperty, 1, 450, lvl, pop);
            Theme.Animate(st, ScaleTransform.ScaleYProperty, 1, 450, lvl, pop);
            Theme.Animate(_alert, OpacityProperty, 1, 300, lvl);
            var hold = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            hold.Tick += (_, _) =>
            {
                hold.Stop();
                Theme.Animate(_alert, OpacityProperty, 0, 400, lvl, done: (_, _) => ShowNextAlert());
            };
            hold.Start();
        }

        // ---------------------------------------------------------------- update pop-up
        void BuildUpdatePopup()
        {
            Border Button(string text, Color bg) => new()
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(26, 12, 26, 12), Margin = new Thickness(8, 0, 8, 0), Background = Theme.Brush(bg),
                Child = new TextBlock { Text = text, FontFamily = Theme.UiFont, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White },
            };
            _updateTitle = new TextBlock { FontFamily = Theme.UiFont, FontSize = 28, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
            _updateBody = new TextBlock { FontFamily = Theme.UiFont, FontSize = 17, Foreground = Theme.Brush(Color.FromArgb(200, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, Margin = new Thickness(0, 8, 0, 18) };
            _updateInstall = Button("Install now", Theme.Accent(Cfg));
            _updateLater = Button("Later", Color.FromArgb(70, 255, 255, 255));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            buttons.Children.Add(_updateInstall); buttons.Children.Add(_updateLater);
            var icon = new TextBlock { Text = "\uE896", FontFamily = Theme.IconFont, FontSize = 40, Foreground = Theme.Brush(Theme.Accent(Cfg)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            var card = new Border
            {
                CornerRadius = new CornerRadius(22), Padding = new Thickness(34, 24, 34, 24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = Theme.Brush(Color.FromArgb(245, 0x16, 0x18, 0x22)), BorderBrush = Theme.Brush(Theme.Accent(Cfg)), BorderThickness = new Thickness(2),
                Child = new StackPanel { Children = { icon, _updateTitle, _updateBody, buttons } },
            };
            _updateLayer = new Grid { Visibility = Visibility.Collapsed, Background = Theme.Brush(Color.FromArgb(150, 0, 0, 0)), IsHitTestVisible = false };
            _updateLayer.Children.Add(new Viewbox { Child = new Grid { Width = 720, Height = 360, Children = { card } } });
            _root.Children.Add(_updateLayer);
        }

        /// <summary>Shows the update pop-up on the deck (not while live or recording, since installing restarts TouchDeck;
        /// it waits until you stop). "Later" hides it for that version until TouchDeck next starts.</summary>
        public void OfferUpdate(Services.UpdateChecker.Result r)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!r.Newer || r.Latest == _dismissedUpdate) return;
                _pendingUpdate = r;
                _updateTitle.Text = $"Update available: {r.Latest}";
                _updateBody.Text = $"You're on {Services.UpdateChecker.Current.ToString(3)}. Installing takes a few seconds and restarts TouchDeck.";
                MaybeShowUpdate();
            });
        }

        void MaybeShowUpdate()
        {
            if (_pendingUpdate == null || _updateLayer.Visibility == Visibility.Visible) return;
            if (AppHost.Obs.Connected && (AppHost.Obs.Streaming || AppHost.Obs.Recording)) return; // never mid-stream
            _updateLayer.Opacity = 0;
            _updateLayer.Visibility = Visibility.Visible;
            Theme.Animate(_updateLayer, OpacityProperty, 1, 250, Cfg.Animations);
        }

        void DismissUpdate()
        {
            if (_pendingUpdate != null) _dismissedUpdate = _pendingUpdate.Latest;
            _pendingUpdate = null;
            _updateLayer.Visibility = Visibility.Collapsed;
        }

        async void InstallPendingUpdate()
        {
            var r = _pendingUpdate;
            if (r == null) return;
            _updateLater.Visibility = Visibility.Collapsed;
            ((TextBlock)_updateInstall.Child).Text = "Downloading…";
            _updateBody.Text = "Downloading the update…";
            var progress = new Progress<double>(f => _updateBody.Text = $"Downloading the update… {f:P0}");
            await ((App)Application.Current).InstallUpdate(r, progress);
            // Only reached if it failed (on success TouchDeck exits); the app shows why.
            _updateLater.Visibility = Visibility.Visible;
            ((TextBlock)_updateInstall.Child).Text = "Install now";
            DismissUpdate();
        }

        bool Hit(FrameworkElement el, Point p)
        {
            if (!el.IsVisible) return false;
            var local = TranslatePoint(p, el);
            return local.X >= 0 && local.Y >= 0 && local.X <= el.ActualWidth && local.Y <= el.ActualHeight;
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
