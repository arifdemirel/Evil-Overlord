using System.Diagnostics;
using System.Runtime.InteropServices;
using NeuroPet.Core;
using NeuroPet.Core.Actions;

namespace NeuroPet.App;

internal sealed partial class DesktopActivity
{
    // These COM interfaces stay on one background MTA thread, including their release.
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionManager
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        void GetSessionEnumerator(out ISessions sessions);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessions
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object control);
    }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionControl
    {
        void GetState(out int state);
        void GetDisplayName();
        void SetDisplayName();
        void GetIconPath();
        void SetIconPath();
        void GetGroupingParam();
        void SetGroupingParam();
        void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification();
        void GetSessionIdentifier();
        void GetSessionInstanceIdentifier();
        void GetProcessId(out uint pid);
    }

    private sealed record Session(uint Pid, string Name, PlaybackKind Kind, IAudioMeter Meter) : IDisposable
    {
        public void Dispose() => Marshal.ReleaseComObject(Meter);
    }

    private static Session? SelectSession()
    {
        var manager = (ISessionManager)OpenEndpoint(typeof(ISessionManager).GUID);
        try
        {
            manager.GetSessionEnumerator(out var sessions);
            try
            {
                sessions.GetCount(out int count);
                GetWindowThreadProcessId(GetForegroundWindow(), out uint foreground);
                float loudest = .002f;
                Session? found = null;
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        object? item = null;
                        try
                        {
                            sessions.GetSession(i, out item);
                            var control = (ISessionControl)item;
                            control.GetState(out int state);
                            if (state != 1) continue;
                            control.GetProcessId(out uint pid);
                            if (pid == 0 || pid == Environment.ProcessId) continue;
                            var meter = (IAudioMeter)item;
                            meter.GetPeakValue(out float peak);
                            if (peak <= loudest) continue;
                            using var process = Process.GetProcessById((int)pid);
                            string name = process.ProcessName;
                            var kind = PlaybackSource.Identify(name, pid == foreground);
                            found?.Dispose();
                            found = new(pid, name, kind, meter);
                            item = null; // the session owns this reference
                            loudest = peak;
                        }
                        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or
                            InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { }
                        finally { if (item != null) Marshal.ReleaseComObject(item); }
                    }
                    if (found?.Kind == PlaybackKind.Ignore) { found.Dispose(); return null; }
                    return found;
                }
                catch { found?.Dispose(); throw; }
            }
            finally { Marshal.ReleaseComObject(sessions); }
        }
        finally { Marshal.ReleaseComObject(manager); }
    }

    internal sealed record Playback(string Source, PlaybackKind Kind, int Hint, PulseEstimate Pulse, double Duration);
    private sealed class Listener
    {
        internal volatile Playback? Current;
        internal volatile bool Stop;
        internal volatile string? Exclusions;

        internal void Listen()
        {
            while (!Stop)
            {
                try { Sample(); }
                catch (Exception e) when (e is COMException or InvalidCastException or TypeLoadException or InvalidComObjectException)
                { Current = null; Pause(30000); }
            }
            Current = null;
        }

        private void Pause(int milliseconds)
        {
            for (int left = milliseconds; !Stop && left > 0; left -= 250) Thread.Sleep(Math.Min(left, 250));
        }

        private void Sample()
        {
            Session? session = null;
            try
            {
                var rhythm = new DesktopRhythm();
                double refresh = 0, evaluate = 0, lastSound = 0;
                while (!Stop)
                {
                    double now = DanceClock.Seconds;
                    if (session == null || now >= refresh)
                    {
                        var fresh = SelectSession();
                        refresh = now + 2;
                        if (fresh == null && (session == null || now - lastSound > 1.5))
                        { Current = null; Pause(2000); return; }
                        if (fresh != null)
                        {
                            if (session?.Pid != fresh.Pid)
                            {
                                rhythm = new();
                                Current = null;
                                evaluate = now + 4.1;
                                lastSound = now;
                            }
                            session?.Dispose();
                            session = fresh;
                        }
                    }
                    session!.Meter.GetPeakValue(out float peak);
                    now = DanceClock.Seconds;
                    if (peak > .002f) lastSound = now;
                    if (now - lastSound > 1.5) { Current = null; return; }
                    rhythm.Read(now, peak);
                    if (now >= evaluate)
                    {
                        evaluate = now + 1.5;
                        int hint = session.Kind == PlaybackKind.Browser && Exclusions is { } excluded
                            ? WindowScanner.PlaybackHint(excluded) : 0;
                        rhythm.Evaluate(session.Kind, hint);
                        Current = rhythm.Playing && rhythm.Pulse is { } pulse ?
                            new(session.Name, session.Kind, hint, pulse, rhythm.Duration) : null;
                    }
                    Thread.Sleep(16);
                }
            }
            finally { session?.Dispose(); }
        }
    }

    private Listener? _listener;
    internal Playback? Playing => _listener?.Current;

    internal void ListenForMusic(bool enabled, string? exclusions = null)
    {
        if (!enabled)
        {
            if (_listener != null) _listener.Stop = true;
            _listener = null;
            return;
        }
        if (_listener == null)
        {
            _listener = new();
            var worker = new Thread(_listener.Listen)
                { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Desktop playback levels" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }
        _listener.Exclusions = exclusions;
    }
}
