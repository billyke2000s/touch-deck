using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TouchDeck.Core
{
    /// <summary>
    /// Keeps a real mouse off the deck screen, as if the deck monitor had a wall around it.
    /// A low-level mouse hook (on its own thread, so a busy UI never lags the mouse) swallows any
    /// physical mouse move that would land on the deck and slides the cursor along the edge instead.
    /// Touch input is untouched: touch-promoted and injected mouse events pass through, and large
    /// "teleport" jumps from touch panels that pretend to be a mouse are allowed so they keep working
    /// (DeckWindow puts the cursor back after those).
    /// Not configurable on purpose: the cursor should never get lost on the deck.
    /// </summary>
    public sealed class CursorWall : IDisposable
    {
        /// <summary>A jump at least this long (physical px, in one event) is treated as a touch-panel teleport, not a mouse.</summary>
        public const int TeleportPx = 400;

        readonly object _lock = new();
        Rect _deck;
        bool _enabled;
        Thread? _thread;
        uint _threadId;
        IntPtr _hook;
        HookProc? _proc; // kept alive so the GC doesn't collect the delegate
        System.Threading.Timer? _guard;
        long _lastTeleport;

        public readonly record struct Rect(int Left, int Top, int Right, int Bottom)
        {
            public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
        }

        public void Start(Rect deck)
        {
            lock (_lock) { _deck = deck; _enabled = true; }
            if (_thread != null) return;
            _thread = new Thread(HookThread) { IsBackground = true, Name = "TouchDeck cursor wall" };
            _thread.Start();
            // Fallback if Windows ever drops the hook (it does after repeated timeouts) or the
            // cursor was already on the deck at start: walk it back to the nearest other screen.
            _guard = new System.Threading.Timer(_ => Guard(), null, 1000, 500);
        }

        public void Dispose()
        {
            lock (_lock) _enabled = false;
            _guard?.Dispose(); _guard = null;
            if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _thread = null;
        }

        void HookThread()
        {
            _threadId = GetCurrentThreadId();
            _proc = Callback;
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) { AppHost.Log(new Exception("Cursor wall: SetWindowsHookEx failed " + Marshal.GetLastWin32Error())); return; }
            while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && (int)wParam == WM_MOUSEMOVE)
                {
                    var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    Rect deck; bool on;
                    lock (_lock) { deck = _deck; on = _enabled; }
                    bool injected = (info.flags & LLMHF_INJECTED) != 0;
                    bool touch = (unchecked((uint)info.dwExtraInfo.ToInt64()) & 0xFFFFFF00u) == 0xFF515700u;
                    if (on && !injected && !touch && deck.Contains(info.pt.X, info.pt.Y) && GetCursorPos(out var prev))
                    {
                        long dx = info.pt.X - prev.X, dy = info.pt.Y - prev.Y;
                        if (dx * dx + dy * dy >= (long)TeleportPx * TeleportPx || deck.Contains(prev.X, prev.Y))
                        {
                            _lastTeleport = Environment.TickCount64; // touch panel acting as a mouse: let it through
                        }
                        else
                        {
                            var c = Clamp(deck, prev.X, prev.Y, info.pt.X, info.pt.Y, OnAnyScreen);
                            if (c is (int cx, int cy) && (cx != prev.X || cy != prev.Y)) SetCursorPos(cx, cy);
                            return (IntPtr)1; // swallow the move onto the deck
                        }
                    }
                }
            }
            catch { /* never let an exception escape a hook */ }
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        /// <summary>Where the cursor should go instead of (nx,ny) inside the deck: keep the movement along the
        /// edge it hit (slide), on a real screen and outside the deck. Null = stay where it is.</summary>
        public static (int X, int Y)? Clamp(Rect deck, int px, int py, int nx, int ny, Func<int, int, bool> onScreen)
        {
            var a = (X: nx, Y: py); // keep horizontal motion
            var b = (X: px, Y: ny); // keep vertical motion
            bool okA = !deck.Contains(a.X, a.Y) && onScreen(a.X, a.Y);
            bool okB = !deck.Contains(b.X, b.Y) && onScreen(b.X, b.Y);
            if (okA && okB) return Math.Abs(nx - px) >= Math.Abs(ny - py) ? a : b;
            if (okA) return a;
            if (okB) return b;
            return null;
        }

        void Guard()
        {
            Rect deck; bool on;
            lock (_lock) { deck = _deck; on = _enabled; }
            if (!on || !GetCursorPos(out var p) || !deck.Contains(p.X, p.Y)) return;
            // Leave touch-panel-as-mouse alone while it's in use (button held or a teleport just now).
            if (Environment.TickCount64 - _lastTeleport < 1500 || (GetAsyncKeyState(0x01) & 0x8000) != 0) return;
            var t = NearestOutside(deck, p.X, p.Y);
            if (t is (int x, int y)) SetCursorPos(x, y);
        }

        /// <summary>The nearest point just outside the deck (on each side) that is on another screen.</summary>
        static (int X, int Y)? NearestOutside(Rect d, int x, int y)
        {
            (int, int)[] candidates =
            {
                (d.Left - 1, y), (d.Right, y), (x, d.Top - 1), (x, d.Bottom),
            };
            (int, int)? best = null; long bestDist = long.MaxValue;
            foreach (var c in candidates)
            {
                if (!OnAnyScreen(c.Item1, c.Item2)) continue;
                long dist = Math.Abs((long)c.Item1 - x) + Math.Abs((long)c.Item2 - y);
                if (dist < bestDist) { bestDist = dist; best = c; }
            }
            if (best == null)
            {
                // Odd layouts (deck touching only at a corner): fall back to the centre of the primary screen.
                var pri = System.Windows.Forms.Screen.PrimaryScreen?.Bounds;
                if (pri is { } r && !d.Contains(r.X + r.Width / 2, r.Y + r.Height / 2)) best = (r.X + r.Width / 2, r.Y + r.Height / 2);
            }
            return best;
        }

        static bool OnAnyScreen(int x, int y) => MonitorFromPoint(new POINT { X = x, Y = y }, 0 /*DEFAULTTONULL*/) != IntPtr.Zero;

        // ---- Win32 ----
        const int WH_MOUSE_LL = 14, WM_MOUSEMOVE = 0x0200, WM_QUIT = 0x0012;
        const uint LLMHF_INJECTED = 0x1;
        delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint id, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    }
}
