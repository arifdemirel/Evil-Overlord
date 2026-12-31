using System.Runtime.InteropServices;

namespace NeuroPet.App;

// Event-based WinMM capture. All audio stays in memory; only complete utterances
// are handed to the local transcriber. No microphone handles survive disposal.
internal sealed class HandsFreeCapture : IDisposable
{
    private const uint CallbackEvent = 0x00050000, HeaderDone = 0x1;
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Format, Channels;
        public uint SamplesPerSecond, AvgBytesPerSecond;
        public ushort BlockAlign, Bits, Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint Length, Recorded;
        public UIntPtr User;
        public uint Flags, Loops;
        public IntPtr Next;
        public UIntPtr Reserved;
    }
    [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr input, uint device,
        ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr input, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr input, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr input, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr input);
    [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr input);
    [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr input);

    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    internal volatile bool Suppressed;
    internal volatile bool Capturing;
    internal bool Finished => _worker.IsCompleted;

    internal HandsFreeCapture(Action<byte[]> utterance, Action failure)
    {
        _worker = Task.Run(() => Run(utterance, failure));
    }

    private static void Check(uint result)
    {
        if (result != 0) throw new InvalidOperationException("Microphone capture unavailable (" + result + ").");
    }

    private void Run(Action<byte[]> utterance, Action failure)
    {
        var detector = new VoiceActivityBuffer();
        using var signal = new AutoResetEvent(false);
        var headers = new List<(IntPtr Header, IntPtr Data, bool Prepared)>();
        var size = (uint)Marshal.SizeOf<WaveHeader>();
        IntPtr input = IntPtr.Zero;
        try
        {
            var format = new WaveFormat { Format = 1, Channels = 1, SamplesPerSecond = VoiceActivityBuffer.SampleRate,
                AvgBytesPerSecond = VoiceActivityBuffer.SampleRate * 2, BlockAlign = 2, Bits = 16 };
            Check(waveInOpen(out input, uint.MaxValue, ref format, signal.SafeWaitHandle.DangerousGetHandle(),
                IntPtr.Zero, CallbackEvent));
            for (int i = 0; i < 4; i++)
            {
                var data = Marshal.AllocHGlobal(VoiceActivityBuffer.FrameBytes);
                var header = Marshal.AllocHGlobal((int)size);
                headers.Add((header, data, false));
                Marshal.StructureToPtr(new WaveHeader { Data = data, Length = VoiceActivityBuffer.FrameBytes }, header, false);
                Check(waveInPrepareHeader(input, header, size));
                headers[i] = (header, data, true);
                Check(waveInAddBuffer(input, header, size));
            }
            Check(waveInStart(input));
            Capturing = true;
            var handles = new WaitHandle[] { signal, _stop.Token.WaitHandle };
            while (!_stop.IsCancellationRequested)
            {
                if (WaitHandle.WaitAny(handles, 250) == 1) break;
                foreach (var item in headers)
                {
                    var header = Marshal.PtrToStructure<WaveHeader>(item.Header);
                    if ((header.Flags & HeaderDone) == 0) continue;
                    if (Suppressed) detector.Reset();
                    else if (header.Recorded > 0 && header.Recorded <= header.Length)
                    {
                        var pcm = new byte[header.Recorded];
                        Marshal.Copy(item.Data, pcm, 0, pcm.Length);
                        if (detector.Push(pcm) is { } wave && !_stop.IsCancellationRequested)
                            utterance(wave);
                    }
                    if (!_stop.IsCancellationRequested) Check(waveInAddBuffer(input, item.Header, size));
                }
            }
        }
        catch (Exception) { if (!_stop.IsCancellationRequested) failure(); }
        finally
        {
            Capturing = false;
            if (input != IntPtr.Zero) waveInReset(input);
            foreach (var item in headers)
            {
                if (item.Prepared) waveInUnprepareHeader(input, item.Header, size);
                Marshal.FreeHGlobal(item.Header);
                Marshal.FreeHGlobal(item.Data);
            }
            if (input != IntPtr.Zero) waveInClose(input);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        // Wait briefly for waveInReset/unprepare/close, without an unbounded UI wait.
        try { _worker.Wait(1500); } catch (AggregateException) { }
        _ = _worker.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }
}
