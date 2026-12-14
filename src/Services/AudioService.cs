using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace TouchDeck.Services
{
    public sealed class AudioApp
    {
        public string Key = "";          // stable id (process name, or "master")
        public string Name = "";
        public string ExePath = "";
        public float Volume;
        public bool Muted;
        public float Peak;
        public bool IsMaster;
    }

    /// <summary>
    /// Windows audio: master volume, per-app volume (mixer) and a loopback capture of what the PC
    /// is playing (for the visualiser). Use from the UI thread.
    /// </summary>
    public sealed class AudioService : IDisposable
    {
        readonly MMDeviceEnumerator _enumerator = new();
        MMDevice? _device;
        DateTime _deviceCheckedAt;
        readonly Dictionary<int, (string name, string path)> _procCache = new();

        // ---- visualiser capture ----
        WasapiLoopbackCapture? _capture;
        int _captureUsers;
        const int FftSize = 2048; // power of two
        readonly float[] _ring = new float[FftSize];
        int _ringPos;
        readonly object _ringLock = new();
        readonly Complex[] _fft = new Complex[FftSize];
        int _sampleRate = 48000;
        DateTime _lastAudio;

        MMDevice? Device
        {
            get
            {
                // re-fetch the default device every few seconds so switching headphones/speakers just works
                if (_device == null || (DateTime.Now - _deviceCheckedAt).TotalSeconds > 5)
                {
                    try
                    {
                        var d = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                        if (_device == null || d.ID != _device.ID) { _device?.Dispose(); _device = d; }
                        else d.Dispose();
                    }
                    catch { _device = null; }
                    _deviceCheckedAt = DateTime.Now;
                }
                return _device;
            }
        }

        // ---------------------------------------------------------------- master volume
        public float MasterVolume
        {
            get { try { return Device?.AudioEndpointVolume.MasterVolumeLevelScalar ?? 0; } catch { return 0; } }
            set { try { if (Device != null) Device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(value, 0f, 1f); } catch { } }
        }

        public bool MasterMuted
        {
            get { try { return Device?.AudioEndpointVolume.Mute ?? false; } catch { return false; } }
            set { try { if (Device != null) Device.AudioEndpointVolume.Mute = value; } catch { } }
        }

        // ---------------------------------------------------------------- microphone
        /// <summary>Mute state of the default microphone. Setting it mutes the device in Windows itself,
        /// so every app (Discord, OBS, games, browsers) hears nothing. Both the default and the default
        /// "communications" microphone are muted, in case they are different devices.</summary>
        public bool MicMuted
        {
            get
            {
                try
                {
                    using var d = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                    return d.AudioEndpointVolume.Mute;
                }
                catch { return false; }
            }
            set
            {
                foreach (var role in new[] { Role.Console, Role.Communications })
                {
                    try
                    {
                        using var d = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, role);
                        d.AudioEndpointVolume.Mute = value;
                    }
                    catch { }
                }
            }
        }

        /// <summary>Current level of the default microphone, 0..1 (only moves while some app is using the mic).</summary>
        public float MicPeak
        {
            get
            {
                try
                {
                    _mic ??= _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                    return _mic.AudioMeterInformation.MasterPeakValue;
                }
                catch { _mic = null; return 0; }
            }
        }
        MMDevice? _mic;

        public bool HasMic
        {
            get
            {
                try { using var d = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console); return true; }
                catch { return false; }
            }
        }

        // ---------------------------------------------------------------- per-app sessions
        /// <summary>Apps with an audio session. Sessions of the same program are merged.</summary>
        public List<AudioApp> GetApps(bool includeMaster, bool refresh = true)
        {
            var list = new List<AudioApp>();
            var dev = Device;
            if (dev == null) return list;
            try
            {
                if (includeMaster)
                {
                    float peak = 0;
                    try { peak = dev.AudioMeterInformation.MasterPeakValue; } catch { }
                    list.Add(new AudioApp { Key = "master", Name = "PC", IsMaster = true, Volume = MasterVolume, Muted = MasterMuted, Peak = peak });
                }
                var mgr = dev.AudioSessionManager;
                if (refresh) mgr.RefreshSessions(); // finds new apps; skipped for fast meter updates
                var sessions = mgr.Sessions;
                var byKey = new Dictionary<string, AudioApp>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < sessions.Count; i++)
                {
                    var s = sessions[i];
                    try
                    {
                        if (s.IsSystemSoundsSession) continue;
                        if (s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired) continue;
                        int pid = (int)s.GetProcessID;
                        if (pid == 0 || pid == Environment.ProcessId) continue;
                        var (name, path) = ProcInfo(pid);
                        if (name == "") continue;
                        if (!byKey.TryGetValue(name, out var app))
                        {
                            app = new AudioApp { Key = name, Name = Pretty(name), ExePath = path, Volume = s.SimpleAudioVolume.Volume, Muted = s.SimpleAudioVolume.Mute };
                            byKey[name] = app;
                            list.Add(app);
                        }
                        app.Peak = Math.Max(app.Peak, s.AudioMeterInformation.MasterPeakValue);
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        public void SetAppVolume(string key, float volume) => ForEachSession(key, s => s.SimpleAudioVolume.Volume = Math.Clamp(volume, 0f, 1f));
        public void SetAppMute(string key, bool mute) => ForEachSession(key, s => s.SimpleAudioVolume.Mute = mute);

        void ForEachSession(string key, Action<AudioSessionControl> action)
        {
            if (key == "master") return;
            var dev = Device;
            if (dev == null) return;
            try
            {
                var sessions = dev.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    try
                    {
                        var s = sessions[i];
                        var (name, _) = ProcInfo((int)s.GetProcessID);
                        if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase)) action(s);
                    }
                    catch { }
                }
            }
            catch { }
        }

        (string, string) ProcInfo(int pid)
        {
            if (_procCache.TryGetValue(pid, out var v)) return v;
            string name = "", path = "";
            try
            {
                using var p = Process.GetProcessById(pid);
                name = p.ProcessName;
                try { path = p.MainModule?.FileName ?? ""; } catch { } // may fail for elevated processes
            }
            catch { }
            if (_procCache.Count > 500) _procCache.Clear();
            _procCache[pid] = (name, path);
            return (name, path);
        }

        static string Pretty(string processName)
        {
            var n = processName;
            if (n.Length > 0) n = char.ToUpperInvariant(n[0]) + n[1..];
            return n switch
            {
                "Msedge" => "Edge",
                "Firefox" => "Firefox",
                "Chrome" => "Chrome",
                _ => n.Replace("-Win64-Shipping", "").Replace("_", " "),
            };
        }

        // ---------------------------------------------------------------- visualiser
        /// <summary>Start listening (ref-counted). Pair every call with ReleaseCapture.</summary>
        public void AcquireCapture()
        {
            _captureUsers++;
            if (_capture == null) StartCapture();
        }

        public void ReleaseCapture()
        {
            _captureUsers = Math.Max(0, _captureUsers - 1);
            if (_captureUsers == 0) StopCapture();
        }

        void StartCapture()
        {
            try
            {
                var cap = new WasapiLoopbackCapture();
                _sampleRate = cap.WaveFormat.SampleRate;
                var fmt = cap.WaveFormat;
                cap.DataAvailable += (_, e) => OnData(e.Buffer, e.BytesRecorded, fmt);
                cap.RecordingStopped += (_, e) =>
                {
                    // device changed or was unplugged: restart if still wanted
                    if (_capture == cap) _capture = null;
                    cap.Dispose();
                    if (_captureUsers > 0 && e.Exception != null)
                        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => { if (_capture == null && _captureUsers > 0) StartCapture(); });
                };
                cap.StartRecording();
                _capture = cap;
            }
            catch { _capture = null; }
        }

        void StopCapture()
        {
            var c = _capture;
            _capture = null;
            try { c?.StopRecording(); } catch { }
        }

        void OnData(byte[] buffer, int bytes, WaveFormat fmt)
        {
            int ch = Math.Max(1, fmt.Channels);
            bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat || (fmt.Encoding == WaveFormatEncoding.Extensible && fmt.BitsPerSample == 32);
            int bps = fmt.BitsPerSample / 8;
            int frame = bps * ch;
            if (frame == 0) return;
            lock (_ringLock)
            {
                for (int i = 0; i + frame <= bytes; i += frame)
                {
                    float sum = 0;
                    for (int c = 0; c < ch; c++)
                    {
                        int o = i + c * bps;
                        sum += isFloat ? BitConverter.ToSingle(buffer, o)
                             : bps == 2 ? BitConverter.ToInt16(buffer, o) / 32768f
                             : 0;
                    }
                    _ring[_ringPos] = sum / ch;
                    _ringPos = (_ringPos + 1) % FftSize;
                }
            }
            if (bytes > 0) _lastAudio = DateTime.Now;
        }

        /// <summary>Spectrum split into <paramref name="bands"/> log-spaced bands, each 0..1.</summary>
        public float[] GetSpectrum(int bands, float gain)
        {
            var result = new float[Math.Max(1, bands)];
            if (_capture == null || (DateTime.Now - _lastAudio).TotalMilliseconds > 400) return result; // silence (WASAPI sends nothing)
            lock (_ringLock)
            {
                for (int i = 0; i < FftSize; i++)
                {
                    float s = _ring[(_ringPos + i) % FftSize];
                    float w = (float)(0.5 * (1 - Math.Cos(2 * Math.PI * i / (FftSize - 1)))); // Hann window
                    _fft[i].X = s * w;
                    _fft[i].Y = 0;
                }
            }
            FastFourierTransform.FFT(true, (int)Math.Log2(FftSize), _fft);

            double minHz = 35, maxHz = Math.Min(16000, _sampleRate / 2.0);
            double binHz = (double)_sampleRate / FftSize;
            for (int b = 0; b < result.Length; b++)
            {
                double f0 = minHz * Math.Pow(maxHz / minHz, (double)b / result.Length);
                double f1 = minHz * Math.Pow(maxHz / minHz, (double)(b + 1) / result.Length);
                int i0 = Math.Max(1, (int)(f0 / binHz)), i1 = Math.Max(i0 + 1, (int)(f1 / binHz));
                double peak = 0;
                for (int i = i0; i < i1 && i < FftSize / 2; i++)
                {
                    double mag = Math.Sqrt(_fft[i].X * _fft[i].X + _fft[i].Y * _fft[i].Y);
                    if (mag > peak) peak = mag;
                }
                double db = 20 * Math.Log10(peak + 1e-9);          // roughly -120 .. -10
                double norm = (db + 75) / 60.0;                     // map -75..-15 dB to 0..1
                norm *= 1 + 0.6 * b / result.Length;               // lift the treble a little
                result[b] = (float)Math.Clamp(norm * gain, 0, 1);
            }
            return result;
        }

        /// <summary>Latest waveform samples (for the "wave" style), length n.</summary>
        public float[] GetWave(int n)
        {
            var w = new float[n];
            if (_capture == null || (DateTime.Now - _lastAudio).TotalMilliseconds > 400) return w;
            lock (_ringLock)
            {
                int start = (_ringPos - n + FftSize) % FftSize;
                for (int i = 0; i < n; i++) w[i] = _ring[(start + i) % FftSize];
            }
            return w;
        }

        public void Dispose()
        {
            StopCapture();
            _device?.Dispose();
            _enumerator.Dispose();
        }
    }
}
