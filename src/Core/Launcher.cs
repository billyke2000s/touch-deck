using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TouchDeck.Core
{
    /// <summary>
    /// Opens apps, files and URLs on the monitor your mouse is on (never the deck, which the cursor
    /// can't reach). Uses ShellExecuteEx's hMonitor hint. Apps that remember their own window
    /// position (e.g. OBS) will still reopen where they were last closed.
    /// </summary>
    public static class Launcher
    {
        public static void Open(string file, string args, string? workDir)
        {
            IntPtr mon = IntPtr.Zero;
            if (GetCursorPos(out var p)) mon = MonitorFromPoint(p, 2 /*NEAREST*/);
            var info = new SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
                fMask = SEE_MASK_NOASYNC | (mon != IntPtr.Zero ? SEE_MASK_HMONITOR : 0),
                lpVerb = "open",
                lpFile = file,
                lpParameters = string.IsNullOrEmpty(args) ? null : args,
                lpDirectory = workDir,
                nShow = 1, // SW_SHOWNORMAL
                hMonitor = mon,
            };
            if (!ShellExecuteEx(ref info)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        const uint SEE_MASK_NOASYNC = 0x00000100, SEE_MASK_HMONITOR = 0x00200000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHELLEXECUTEINFO
        {
            public int cbSize;
            public uint fMask;
            public IntPtr hwnd;
            public string? lpVerb, lpFile, lpParameters, lpDirectory;
            public int nShow;
            public IntPtr hInstApp, lpIDList;
            public string? lpClass;
            public IntPtr hkeyClass;
            public uint dwHotKey;
            public IntPtr hMonitor; // union with hIcon
            public IntPtr hProcess;
        }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    }
}
