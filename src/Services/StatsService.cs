using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using TouchDeck.Core;

namespace TouchDeck.Services
{
    public sealed class StatsSnapshot
    {
        public double Cpu;            // 0-100
        public double Ram;            // 0-100
        public double RamUsedGb, RamTotalGb;
        public double Gpu = -1;       // 0-100, -1 = unknown
        public double GpuTemp = -1;   // °C, -1 = unknown
        public double VramUsedGb = -1, VramTotalGb = -1;
        public string GpuName = "GPU";
        public double NetDownBps, NetUpBps;
        public double[] CpuHistory = Array.Empty<double>();
        public double[] GpuHistory = Array.Empty<double>();
        public double Vram => VramTotalGb > 0 ? VramUsedGb / VramTotalGb * 100 : -1;
    }

    /// <summary>Samples CPU / RAM / GPU / network once a second on a background thread.
    /// GPU uses NVIDIA's NVML when present, otherwise Windows' "GPU Engine" counters.</summary>
    public sealed class StatsService : IDisposable
    {
        public const int HistoryLength = 90;
        public StatsSnapshot Current { get; private set; } = new();
        public event Action? Updated; // background thread

        readonly Timer _timer;
        readonly Queue<double> _cpuHist = new(), _gpuHist = new();
        ulong _lastIdle, _lastTotal;
        long _lastRx, _lastTx;
        DateTime _lastNetTime;
        int _busy;

        // NVML
        bool _nvmlOk;
        IntPtr _nvDevice;
        string _gpuName = "GPU";

        // Fallback counters
        List<PerformanceCounter> _gpuCounters = new();
        PerformanceCounter? _vramCounter;
        DateTime _countersRefreshed = DateTime.MinValue;
        bool _countersBroken;

        public StatsService()
        {
            InitNvml();
            _timer = new Timer(_ => Tick(), null, 200, 1000);
        }

        void InitNvml()
        {
            try
            {
                if (Native.nvmlInit_v2() != 0) return;
                if (Native.nvmlDeviceGetHandleByIndex_v2(0, out _nvDevice) != 0) return;
                var sb = new StringBuilder(96);
                if (Native.nvmlDeviceGetName(_nvDevice, sb, (uint)sb.Capacity) == 0) _gpuName = sb.ToString();
                _nvmlOk = true;
            }
            catch { _nvmlOk = false; } // no NVIDIA driver: DllNotFoundException
        }

        void Tick()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var s = new StatsSnapshot { GpuName = _gpuName };

                // CPU
                if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
                {
                    ulong total = kernel.Value + user.Value; // kernel time includes idle time
                    ulong dTotal = total - _lastTotal, dIdle = idle.Value - _lastIdle;
                    if (_lastTotal != 0 && dTotal > 0) s.Cpu = Math.Clamp(100.0 * (1.0 - (double)dIdle / dTotal), 0, 100);
                    _lastTotal = total; _lastIdle = idle.Value;
                }

                // RAM
                var mem = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
                if (Native.GlobalMemoryStatusEx(ref mem))
                {
                    s.RamTotalGb = mem.ullTotalPhys / 1073741824.0;
                    s.RamUsedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0;
                    s.Ram = s.RamTotalGb > 0 ? s.RamUsedGb / s.RamTotalGb * 100 : 0;
                }

                // GPU
                if (_nvmlOk) ReadNvml(s); else ReadGpuCounters(s);

                // Network
                ReadNetwork(s);

                Push(_cpuHist, s.Cpu);
                Push(_gpuHist, Math.Max(0, s.Gpu));
                s.CpuHistory = _cpuHist.ToArray();
                s.GpuHistory = _gpuHist.ToArray();

                Current = s;
                Updated?.Invoke();
            }
            catch { }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        void ReadNvml(StatsSnapshot s)
        {
            try
            {
                if (Native.nvmlDeviceGetUtilizationRates(_nvDevice, out var u) == 0) s.Gpu = u.gpu;
                if (Native.nvmlDeviceGetTemperature(_nvDevice, 0, out var t) == 0) s.GpuTemp = t;
                if (Native.nvmlDeviceGetMemoryInfo(_nvDevice, out var m) == 0)
                {
                    s.VramTotalGb = m.total / 1073741824.0;
                    s.VramUsedGb = m.used / 1073741824.0;
                }
            }
            catch { _nvmlOk = false; }
        }

        void ReadGpuCounters(StatsSnapshot s)
        {
            if (_countersBroken) return;
            try
            {
                // Engine instances come and go with processes, so re-enumerate every few seconds.
                if ((DateTime.Now - _countersRefreshed).TotalSeconds > 5)
                {
                    foreach (var c in _gpuCounters) c.Dispose();
                    _gpuCounters = new PerformanceCounterCategory("GPU Engine").GetInstanceNames()
                        .Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase))
                        .Select(n => new PerformanceCounter("GPU Engine", "Utilization Percentage", n, true))
                        .ToList();
                    if (_vramCounter == null)
                    {
                        var inst = new PerformanceCounterCategory("GPU Adapter Memory").GetInstanceNames().FirstOrDefault();
                        if (inst != null) _vramCounter = new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", inst, true);
                    }
                    _countersRefreshed = DateTime.Now;
                }
                double sum = 0;
                foreach (var c in _gpuCounters)
                {
                    try { sum += c.NextValue(); } catch { }
                }
                s.Gpu = Math.Clamp(sum, 0, 100);
                if (_vramCounter != null) s.VramUsedGb = _vramCounter.NextValue() / 1073741824.0;
            }
            catch { _countersBroken = true; }
        }

        void ReadNetwork(StatsSnapshot s)
        {
            try
            {
                long rx = 0, tx = 0;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                    var st = ni.GetIPStatistics();
                    rx += st.BytesReceived; tx += st.BytesSent;
                }
                var now = DateTime.UtcNow;
                if (_lastNetTime != default)
                {
                    double dt = (now - _lastNetTime).TotalSeconds;
                    if (dt > 0)
                    {
                        s.NetDownBps = Math.Max(0, (rx - _lastRx) / dt);
                        s.NetUpBps = Math.Max(0, (tx - _lastTx) / dt);
                    }
                }
                _lastRx = rx; _lastTx = tx; _lastNetTime = now;
            }
            catch { }
        }

        static void Push(Queue<double> q, double v)
        {
            q.Enqueue(v);
            while (q.Count > HistoryLength) q.Dequeue();
        }

        public static string FormatRate(double bytesPerSec)
        {
            double bits = bytesPerSec * 8;
            if (bits >= 1e9) return $"{bits / 1e9:0.0} Gb/s";
            if (bits >= 1e6) return $"{bits / 1e6:0.0} Mb/s";
            if (bits >= 1e3) return $"{bits / 1e3:0} kb/s";
            return $"{bits:0} b/s";
        }

        public void Dispose()
        {
            _timer.Dispose();
            foreach (var c in _gpuCounters) c.Dispose();
            _vramCounter?.Dispose();
            if (_nvmlOk) { try { Native.nvmlShutdown(); } catch { } }
        }
    }
}
