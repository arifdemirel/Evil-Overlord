using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using NeuroPet.App;
using NeuroPet.Core;

// Loopback only unless the separate acoustic test explicitly names a capture endpoint.
// Keep a single rolling matched-filter window and report only timing and confidence.
internal static class OutputProbe
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints(int flow, uint mask, out nint devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string name, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(ref Guid iid, uint flags, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }
    private static IAudioClient OpenMicrophone(string endpoint)
    {
        if (!endpoint.StartsWith("{0.0.1.", StringComparison.Ordinal)) throw new ArgumentException("Expected a capture device");
        var devices = (IDevices)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"),true)!)!;
        try
        {
            devices.GetDevice(endpoint, out var device);
            try
            {
                var id = typeof(IAudioClient).GUID;
                device.Activate(ref id, 23, IntPtr.Zero, out var result);
                return (IAudioClient)result;
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(devices); }
    }
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, uint streamFlags, long duration, long period, nint format, nint session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint padding);
        void IsFormatSupported(int shareMode, nint format, nint closest);
        void GetMixFormat(out nint format);
        void GetDevicePeriod(out long normal, out long minimum);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(nint handle);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICapture
    {
        void GetBuffer(out nint data, out uint frames, out uint flags, out ulong position, out ulong qpc100ns);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }

    private const double Delay = .08, Length = .032;
    private static double Signal(double t) => t < 0 || t >= Length ? 0 :
        Math.Sin(2*Math.PI*(850*t + 850*t*t/Length)) * Math.Pow(Math.Sin(Math.PI*t/Length), 2);

    internal static void CreateMarker(string path, bool acoustic = false)
    {
        const int rate = 48000, size = rate * 2;
        using var w = new BinaryWriter(File.Open(path, FileMode.CreateNew));
        w.Write("RIFF"u8); w.Write(36+size); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate*2);
        w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(size);
        int peak = acoustic ? 2048 : 260;
        for (int i = 0; i < rate; i++) w.Write((short)Math.Round(peak * Signal((double)i/rate - Delay)));
    }

    private sealed class Detector(int rate, bool microphone)
    {
        // Reject low-frequency handling noise. Apply the identical response to
        // the reference chirp so the filter does not bias the measured delay.
        private sealed class HighPass(int rate)
        {
            private readonly double _k = Math.Exp(-2*Math.PI*750/rate);
            private double _first, _second;
            internal float Filter(float x)
            {
                _first = _k * _first + (1-_k)*x;
                double high = x - _first;
                _second = _k * _second + (1-_k)*high;
                return (float)(high - _second);
            }
        }
        private readonly HighPass _filter = new(rate);
        private static float[] Template(int rate, bool microphone)
        {
            int stride = Math.Max(1, rate/12000);
            var filter = new HighPass(rate);
            var result = new float[(int)(Length*rate/stride)];
            for (int i = 0; i < result.Length*stride; i++)
            {
                float sample = (float)Signal((double)i/rate);
                if (microphone) sample = filter.Filter(sample);
                if (i % stride == 0) result[i/stride] = sample;
            }
            double norm = Math.Sqrt(result.Sum(x => x*(double)x));
            for (int i = 0; i < result.Length; i++) result[i] /= (float)norm;
            return result;
        }
        // 32 ms pulse. Decimate to about 12 kHz and use normalized correlation,
        // so a louder unrelated sound cannot win simply by being louder.
        private readonly int _stride = Math.Max(1, rate / 12000);
        private readonly float[] _template = Template(rate, microphone);
        private readonly float[] _ring = new float[2*(int)(Length*rate / Math.Max(1,rate/12000))];
        private int _index, _count;
        private double _energy;
        internal double Peak, Timestamp;
        internal void Push(float value, double time)
        {
            if (microphone) value = _filter.Filter(value);
            if (_count++ % _stride != 0) return;
            int n = _template.Length;
            _energy += (double)value*value - (double)_ring[_index]*_ring[_index];
            _ring[_index] = _ring[_index+n] = value;
            _index = (_index+1) % n;
            if (_energy < 1e-10 || _count < (n-1)*_stride) return;
            double dot = 0;
            for (int i = 0; i < n; i++) dot += _template[i] * _ring[_index+i];
            double score = Math.Abs(dot) / Math.Sqrt(_energy);
            if (score <= Peak) return;
            Peak = score;
            Timestamp = time - (n-1)*_stride/(double)rate;
        }
        internal void Reset()
        {
            Array.Clear(_ring);
            _count = _index = 0;
            _energy = Peak = Timestamp = 0;
        }
    }

    private static (double At, double Score) Listen(ManualResetEventSlim ready, CancellationToken token, string? input = null)
    {
        var client = input == null ? (IAudioClient)DesktopActivity.OpenEndpoint(typeof(IAudioClient).GUID) : OpenMicrophone(input);
        ICapture? capture = null;
        bool started = false;
        try
        {
            client.GetMixFormat(out nint format);
            int rate = Marshal.ReadInt32(format,4), channels = Marshal.ReadInt16(format,2);
            try
            {
                ushort type = (ushort)Marshal.ReadInt16(format);
                if (type == 0xfffe) type = (ushort)Marshal.ReadInt16(format,24);
                if (type != 3 || Marshal.ReadInt16(format,14) != 32 || channels < 1 || rate is < 11025 or > 384000)
                    throw new NotSupportedException("Expected a 32-bit float Windows output mix");
                client.Initialize(0, input == null ? 0x20000u : 0u, 1_000_000, 0, format, 0);
            }
            finally { Marshal.FreeCoTaskMem(format); }
            var id = typeof(ICapture).GUID;
            client.GetService(ref id, out var service);
            capture = (ICapture)service;
            var detector = new Detector(rate, input != null);
            client.Start();
            started = true;
            ready.Set();
            while (!token.IsCancellationRequested)
            {
                capture.GetNextPacketSize(out uint available);
                if (available == 0) { Thread.Sleep(2); continue; }
                capture.GetBuffer(out nint p, out uint frames, out uint flags, out _, out ulong qpc);
                try
                {
                    if ((flags & 1) != 0 && detector.Peak < .65) detector.Reset();
                    if ((flags & 4) != 0 || qpc == 0) continue;
                    for (int i = 0; i < frames; i++)
                    {
                        float sample = (flags & 2) != 0 ? 0 : BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, i*channels*4));
                        detector.Push(sample, qpc / 1e7 + i/(double)rate);
                    }
                }
                finally { capture.ReleaseBuffer(frames); }
            }
            return (detector.Timestamp, detector.Peak);
        }
        finally
        {
            if (started) client.Stop();
            if (capture != null) Marshal.ReleaseComObject(capture);
            Marshal.ReleaseComObject(client);
            ready.Set();
        }
    }

    internal static void Run(string java, string? input = null)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var results = new Dictionary<string,List<double>>();
                var acoustic = new Dictionary<string,List<double>>();
                var delays = new List<double>();
                for (int trial = 0; trial < 3; trial++)
                foreach (string name in input == null ? new[] { "C# MCI", "Java MCI", "WMP" } : new[] { "C# MCI", "Java MCI" })
                {
                    using var ready = new ManualResetEventSlim();
                    using var micReady = new ManualResetEventSlim();
                    using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    var listener = Task.Factory.StartNew(() => Listen(ready, cancel.Token),
                        CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    var mic = input == null ? null : Task.Factory.StartNew(() => Listen(micReady, cancel.Token, input),
                        CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    long start;
                    (double At, double Score) sample;
                    (double At, double Score) heard = default;
                    try
                    {
                        if (mic != null)
                        {
                            if (!micReady.Wait(3000)) throw new TimeoutException("Microphone did not start");
                            if (mic.IsCompleted) await mic;
                        }
                        if (!ready.Wait(3000)) throw new TimeoutException("Output device did not start");
                        if (listener.IsCompleted) await listener;
                        if (name == "Java MCI")
                        {
                            var config = new ProcessStartInfo(java) { UseShellExecute = false,
                                CreateNoWindow = true, RedirectStandardOutput = true };
                            foreach (string arg in new[] { "-cp", ".;source/lib/jna.jar", "DesktopReference", "marker" })
                                config.ArgumentList.Add(arg);
                            using var child = Process.Start(config)!;
                            string? line = await child.StandardOutput.ReadLineAsync(cancel.Token);
                            await child.WaitForExitAsync(cancel.Token);
                            if (child.ExitCode != 0 || !long.TryParse(line, out start)) throw new IOException("Java probe failed");
                        }
                        else
                        {
                            using var player = name == "WMP"
                                ? new SongPlayer(Activator.CreateInstance(Type.GetTypeFromProgID("WMPlayer.OCX", true)!)!)
                                : new SongPlayer();
                            player.LoadPlaylist(Environment.CurrentDirectory);
                            if (!player.PrepareAt(player.PositionOf(Path.GetFullPath("marker.mp3"))) || !player.OpenPrepared() ||
                                (player.Mp3 != null) != (name == "C# MCI")) throw new IOException("Unexpected playback backend");
                            await Task.Delay(480);
                            start = Stopwatch.GetTimestamp();
                            if (!player.StartPrepared()) throw new IOException("Start failed");
                            await Task.Delay(750);
                        }
                    }
                    finally
                    {
                        cancel.Cancel();
                        // Join even on player failure before disposing the signal shared with Listen.
                        try { sample = await listener; }
                        finally { if (mic != null) heard = await mic; }
                    }
                    double elapsed = 1000*(sample.At-start/(double)Stopwatch.Frequency);
                    if (sample.Score < .65 || elapsed < 65 || elapsed > 740)
                        throw new IOException($"No reliable output marker for {name}, correlation {sample.Score:F3}");
                    Console.WriteLine($"{name} trial {trial+1} marker {elapsed:F1} ms, adjusted {elapsed-Delay*1000:F1} ms, correlation {sample.Score:F3}");
                    if (!results.TryGetValue(name, out var times)) results[name] = times = new();
                    times.Add(elapsed-Delay*1000);
                    if (mic != null)
                    {
                        double extra = (heard.At - sample.At) * 1000;
                        if (heard.Score < .55 || extra < 0 || extra > 450)
                            throw new IOException($"No reliable microphone marker (correlation {heard.Score:F3}, candidate offset {extra:F1} ms). Check earcup placement, mute and playback routing.");
                        double latency = elapsed + extra - Delay*1000;
                        Console.WriteLine($"{name} mic adjusted {latency:F1} ms, mix to mic {extra:F1} ms, correlation {heard.Score:F3}");
                        if (!acoustic.TryGetValue(name, out var timesAtMic)) acoustic[name] = timesAtMic = new();
                        timesAtMic.Add(latency);
                        delays.Add(extra);
                    }
                }
                foreach (var (name, times) in results)
                    Console.WriteLine($"PASS {name} cue to output mix median {times.Order().ElementAt(1):F1} ms (3 trials)");
                foreach (var (name, times) in acoustic)
                    Console.WriteLine($"PASS {name} cue to microphone median {times.Order().ElementAt(1):F1} ms (3 trials)");
                if (delays.Count == 6)
                    Console.WriteLine($"PASS mix to microphone median {delays.Order().Skip(2).Take(2).Average():F1} ms (6 trials)");
            }
            catch (Exception e) { Console.Error.WriteLine(e); Environment.ExitCode = 1; }
            finally { app.Shutdown(); }
        };
        app.Run();
    }
}
