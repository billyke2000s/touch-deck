using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TouchDeck.Services
{
    /// <summary>Big, sharp icons for programs/files via the Windows shell (IShellItemImageFactory),
    /// keeping transparency. Cached per path.</summary>
    public static class IconCache
    {
        static readonly Dictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, ref BITMAP bmp);
        [DllImport("gdi32.dll")] static extern int GetBitmapBits(IntPtr h, int count, byte[] bits);

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

        const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

        public static BitmapSource? Get(string path, int size = 256)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (!Path.IsPathRooted(path))
            {
                // e.g. "explorer.exe" → look in PATH / System32
                var found = FindOnPath(path);
                if (found == null) return null;
                path = found;
            }
            string key = path + "|" + size;
            if (Cache.TryGetValue(key, out var cached)) return cached;
            BitmapSource? result = null;
            try
            {
                if (File.Exists(path) || Directory.Exists(path))
                {
                    SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
                    if (factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF_BIGGERSIZEOK | SIIGBF_ICONONLY, out var hbm) == 0 && hbm != IntPtr.Zero)
                    {
                        try { result = FromHBitmap(hbm); } finally { DeleteObject(hbm); }
                    }
                    Marshal.ReleaseComObject(factory);
                }
            }
            catch { result = null; }
            Cache[key] = result;
            return result;
        }

        static BitmapSource? FromHBitmap(IntPtr hbm)
        {
            var bmp = new BITMAP();
            if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), ref bmp) == 0 || bmp.bmBitsPixel != 32) return null;
            int stride = bmp.bmWidthBytes, h = Math.Abs(bmp.bmHeight);
            var bits = new byte[stride * h];
            bool bottomUp;
            if (bmp.bmBits != IntPtr.Zero)
            {
                // DIB section: raw memory order, bottom-up when height is positive
                Marshal.Copy(bmp.bmBits, bits, 0, bits.Length);
                bottomUp = bmp.bmHeight > 0;
            }
            else
            {
                if (GetBitmapBits(hbm, bits.Length, bits) == 0) return null;
                bottomUp = false;
            }
            // shell bitmaps are premultiplied BGRA
            BitmapSource src = BitmapSource.Create(bmp.bmWidth, h, 96, 96, PixelFormats.Pbgra32, null, bits, stride);
            if (bottomUp) src = new TransformedBitmap(src, new ScaleTransform(1, -1));
            src.Freeze();
            return src;
        }

        static string? FindOnPath(string exe)
        {
            var dirs = new List<string> { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) };
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));
            foreach (var d in dirs)
            {
                try
                {
                    var p = Path.Combine(d, exe);
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }
    }
}
