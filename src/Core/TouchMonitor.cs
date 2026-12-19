using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TouchDeck.Core
{
    /// <summary>
    /// Asks Windows which monitor each touchscreen (HID digitizer) is mapped to, so the deck locks on to
    /// the screen you can actually touch instead of guessing from its size.
    /// </summary>
    public static class TouchMonitor
    {
        public sealed record TouchScreenInfo(string MonitorDevice, string Product);

        /// <summary>All touch digitizers and the monitor device name (e.g. \\.\DISPLAY2) each one is mapped to.</summary>
        public static List<TouchScreenInfo> Find()
        {
            var list = new List<TouchScreenInfo>();
            try
            {
                uint count = 0;
                if (!GetPointerDevices(ref count, null) || count == 0) return list;
                var devs = new POINTER_DEVICE_INFO[count];
                if (!GetPointerDevices(ref count, devs)) return list;
                for (int i = 0; i < count; i++)
                {
                    var d = devs[i];
                    if (d.pointerDeviceType != POINTER_DEVICE_TYPE_TOUCH || d.monitor == IntPtr.Zero) continue;
                    var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                    if (!GetMonitorInfo(d.monitor, ref mi)) continue;
                    list.Add(new TouchScreenInfo(mi.szDevice, (d.productString ?? "").Trim()));
                }
            }
            catch (Exception ex) { AppHost.Log(ex); }
            return list;
        }

        /// <summary>Get WM_POINTERDEVICECHANGE when a touchscreen is plugged in, removed or re-mapped.</summary>
        public static void RegisterNotifications(IntPtr hwnd)
        {
            try { RegisterPointerDeviceNotifications(hwnd, false); } catch { }
        }

        public const int WM_POINTERDEVICECHANGE = 0x0238;
        const int POINTER_DEVICE_TYPE_TOUCH = 3;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct POINTER_DEVICE_INFO
        {
            public uint displayOrientation;
            public IntPtr device;
            public int pointerDeviceType;
            public IntPtr monitor;
            public uint startingCursorId;
            public ushort maxActiveContacts;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 520)] public string productString;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor, rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)] static extern bool GetPointerDevices(ref uint count, [In, Out] POINTER_DEVICE_INFO[]? devices);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hmon, ref MONITORINFOEX mi);
        [DllImport("user32.dll")] static extern bool RegisterPointerDeviceNotifications(IntPtr hwnd, bool notifyRange);
    }
}
