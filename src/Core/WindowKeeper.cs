using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace TouchDeck.Core
{
    /// <summary>
    /// Keeps other apps' windows off the deck screen. Whenever a window appears on, moves to, or is
    /// activated on the deck monitor, it's moved to the screen your mouse is on (or the main screen),
    /// keeping its size where it fits and its maximised state. Shell parts (taskbars, desktop, Start,
    /// menus, tooltips) and TouchDeck's own windows are left alone.
    /// Uses out-of-context WinEvent hooks, so it needs no admin rights and nothing is injected into other apps.
    /// </summary>
    public sealed class WindowKeeper : IDisposable
    {
        readonly List<IntPtr> _hooks = new();
        WinEventProc? _proc;
        IntPtr _deckMon;
        CursorWall.Rect _deck;
        readonly uint _ownPid = (uint)Environment.ProcessId;
        readonly HashSet<IntPtr> _pending = new();
        Dispatcher? _dispatcher;

        static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "#32768", "#32769", "#32770_tooltip",
            "tooltips_class32", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "ForegroundStaging",
            "MultitaskingViewFrame", "TaskListThumbnailWnd", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow",
            "Xaml_WindowedPopupClass", "SysShadow", "IME", "MSCTFIME UI", "Windows.UI.Input.InputSite.WindowClass",
        };

        /// <summary>Number of window hooks currently installed by the running keeper (Status page).</summary>
        public static int HooksActive { get; private set; }

        /// <summary>Call on a thread with a message loop (the UI thread).</summary>
        public void Start(CursorWall.Rect deck)
        {
            Dispose();
            _deck = deck;
            _deckMon = MonitorFromPoint(new POINT { X = deck.Left + (deck.Right - deck.Left) / 2, Y = deck.Top + (deck.Bottom - deck.Top) / 2 }, 0);
            if (_deckMon == IntPtr.Zero) return;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _proc = OnEvent;
            void Hook(uint min, uint max)
            {
                var h = SetWinEventHook(min, max, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
                if (h != IntPtr.Zero) _hooks.Add(h);
            }
            Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
            Hook(EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND);
            Hook(EVENT_SYSTEM_MINIMIZEEND, EVENT_SYSTEM_MINIMIZEEND);
            Hook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW);
            Hook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE);
            HooksActive = _hooks.Count;
            // Sweep anything already sitting on the deck.
            EnumWindows((h, _) => { Consider(h); return true; }, IntPtr.Zero);
        }

        public void Dispose()
        {
            foreach (var h in _hooks) UnhookWinEvent(h);
            if (_hooks.Count > 0) HooksActive = 0;
            _hooks.Clear();
            _pending.Clear();
        }

        void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != 0) return;
            Consider(hwnd);
        }

        void Consider(IntPtr hwnd)
        {
            try
            {
                if (_pending.Contains(hwnd) || !ShouldMove(hwnd)) return;
                // Move a moment later: moving inside the event (or mid-creation) can fight the app's own placement.
                _pending.Add(hwnd);
                var t = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (s, _) =>
                {
                    ((DispatcherTimer)s!).Stop();
                    _pending.Remove(hwnd);
                    try { if (ShouldMove(hwnd)) MoveOff(hwnd); } catch (Exception ex) { AppHost.Log(ex); }
                }, _dispatcher ?? Dispatcher.CurrentDispatcher);
                t.Start();
            }
            catch (Exception ex) { AppHost.Log(ex); }
        }

        bool ShouldMove(IntPtr hwnd)
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
            if (GetAncestor(hwnd, GA_ROOT) != hwnd) return false;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == _ownPid) return false;
            if (MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST) != _deckMon) return false;
            long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64(), ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((style & WS_CHILD) != 0) return false;
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return false;
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return false;
            var cls = new StringBuilder(256);
            GetClassName(hwnd, cls, cls.Capacity);
            if (ShellClasses.Contains(cls.ToString())) return false;
            // Real app windows: have a caption, or are unowned popups big enough to matter (borderless/fullscreen apps).
            if (!GetWindowRect(hwnd, out var r) || r.Right - r.Left < 120 || r.Bottom - r.Top < 80) return false;
            bool caption = (style & WS_CAPTION) == WS_CAPTION;
            bool unowned = GetWindow(hwnd, GW_OWNER) == IntPtr.Zero;
            return caption || unowned;
        }

        void MoveOff(IntPtr hwnd)
        {
            // Target: the screen the mouse is on (the cursor wall keeps it off the deck), else the main screen.
            IntPtr target = IntPtr.Zero;
            if (GetCursorPos(out var c)) { var m = MonitorFromPoint(c, MONITOR_DEFAULTTONEAREST); if (m != _deckMon) target = m; }
            if (target == IntPtr.Zero) target = MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY);
            if (target == _deckMon)
            {
                // Deck is the primary screen: pick any other monitor.
                IntPtr other = IntPtr.Zero;
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) => { if (m != _deckMon) { other = m; return false; } return true; }, IntPtr.Zero);
                if (other == IntPtr.Zero) return;
                target = other;
            }
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(target, ref mi)) return;
            var work = mi.rcWork;

            bool maximized = IsZoomed(hwnd);
            if (maximized) ShowWindow(hwnd, SW_RESTORE);
            GetWindowRect(hwnd, out var r);
            int w = Math.Min(r.Right - r.Left, work.Right - work.Left);
            int h = Math.Min(r.Bottom - r.Top, work.Bottom - work.Top);
            // Same relative spot on the new screen, clamped inside it.
            double fx = (double)(r.Left - _deck.Left) / Math.Max(1, (_deck.Right - _deck.Left) - w);
            double fy = (double)(r.Top - _deck.Top) / Math.Max(1, (_deck.Bottom - _deck.Top) - h);
            fx = double.IsFinite(fx) ? Math.Clamp(fx, 0, 1) : 0.5; fy = double.IsFinite(fy) ? Math.Clamp(fy, 0, 1) : 0.5;
            int x = work.Left + (int)((work.Right - work.Left - w) * fx);
            int y = work.Top + (int)((work.Bottom - work.Top - h) * fy);
            SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
            if (maximized) ShowWindow(hwnd, SW_MAXIMIZE);
        }

        // ---- Win32 ----
        const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MOVESIZEEND = 0x000B, EVENT_SYSTEM_MINIMIZEEND = 0x0017,
                   EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_LOCATIONCHANGE = 0x800B,
                   WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
        const int OBJID_WINDOW = 0, GWL_STYLE = -16, GWL_EXSTYLE = -20, GA_ROOT = 2, GW_OWNER = 4, DWMWA_CLOAKED = 14,
                  SW_RESTORE = 9, SW_MAXIMIZE = 3;
        const long WS_CHILD = 0x40000000, WS_CAPTION = 0x00C00000, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
        const uint MONITOR_DEFAULTTOPRIMARY = 1, MONITOR_DEFAULTTONEAREST = 2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr l);
        delegate bool MonitorEnumProc(IntPtr mon, IntPtr hdc, IntPtr rect, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc fn, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc fn, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    }
}
