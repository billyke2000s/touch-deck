using System;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace TouchDeck.Services
{
    /// <summary>
    /// Reads the game's FPS from RivaTuner Statistics Server's shared memory ("RTSSSharedMemoryV2").
    /// RTSS ships with MSI Afterburner and must be running. Layout follows RTSSSharedMemory.h as used by
    /// other open-source readers [not verified against official docs].
    /// </summary>
    public sealed class FpsService
    {
        const uint Signature = 0x52545353; // 'RTSS'
        public double Fps { get; private set; } = -1;
        public double FrameTimeMs { get; private set; } = -1;
        public string App { get; private set; } = "";
        public bool Available { get; private set; }
        readonly Queue<double> _hist = new();
        public double[] History => _hist.ToArray();

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        /// <summary>Call about once a second.</summary>
        public void Sample()
        {
            try
            {
                using var mmf = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
                using var view = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                if (view.ReadUInt32(0) != Signature) { SetNone(); return; }
                uint entrySize = view.ReadUInt32(8);
                uint arrOffset = view.ReadUInt32(12);
                uint arrSize = view.ReadUInt32(16);
                if (entrySize < 284 || arrSize == 0 || arrSize > 1024) { SetNone(); return; }

                GetWindowThreadProcessId(GetForegroundWindow(), out uint fgPid);
                double bestFps = -1, bestFt = -1; string bestName = ""; bool bestIsFg = false; uint bestTime = 0;
                for (uint i = 0; i < arrSize; i++)
                {
                    long o = arrOffset + (long)i * entrySize;
                    uint pid = view.ReadUInt32(o);
                    if (pid == 0) continue;
                    uint t0 = view.ReadUInt32(o + 268), t1 = view.ReadUInt32(o + 272), frames = view.ReadUInt32(o + 276), ftUs = view.ReadUInt32(o + 280);
                    if (t1 <= t0 || frames == 0) continue;
                    double fps = 1000.0 * frames / (t1 - t0);
                    bool isFg = pid == fgPid;
                    // prefer the foreground app, otherwise the most recently updated one
                    if (bestFps < 0 || (isFg && !bestIsFg) || (isFg == bestIsFg && t1 > bestTime))
                    {
                        var nameBytes = new byte[260];
                        view.ReadArray(o + 4, nameBytes, 0, 260);
                        int len = Array.IndexOf(nameBytes, (byte)0);
                        bestName = Encoding.Default.GetString(nameBytes, 0, len < 0 ? 260 : len);
                        bestFps = fps; bestFt = ftUs / 1000.0; bestIsFg = isFg; bestTime = t1;
                    }
                }
                Available = true;
                Fps = bestFps;
                FrameTimeMs = bestFt;
                App = System.IO.Path.GetFileNameWithoutExtension(bestName);
            }
            catch { SetNone(); }
            _hist.Enqueue(Math.Max(0, Fps));
            while (_hist.Count > StatsService.HistoryLength) _hist.Dequeue();
        }

        void SetNone() { Available = false; Fps = -1; FrameTimeMs = -1; App = ""; }
    }
}
