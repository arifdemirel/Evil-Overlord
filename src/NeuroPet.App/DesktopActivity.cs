using System.Runtime.InteropServices;
using System.Diagnostics;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using WinForms = System.Windows.Forms;

namespace NeuroPet.App;

// Read only uptime, foreground geometry, CPU counters and the playback meter.
// No screen, key or audio content is needed for these reactions.
internal sealed partial class DesktopActivity : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Tick; }
    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out Bounds box);
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    private long _lastIdle, _lastTotal;
    private double _cpu;
    private bool _cpuBusy;
    private bool _gpuBusy;
    private double? _gpu;
    private Task<double?>? _gpuSample;
    private long _nextGpu;
    private string _runningRule = "";
    private bool Note(string reason) { QuietReason = reason; return true; }
    private Task<(string Rule, string? Reason)>? _runningSample;
    private string? _runningReason;
    public string? QuietReason { get; private set; }

    private static string? BackgroundRule(string[] names, int[] ports)
    {
        if (AnyRunning(names)) return "A listed application is running";
        if (ports.Length == 0) return null;
        try
        {
            var listeners = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            if (QuietRules.ActiveService(ports, listeners) is int port) return $"Local service on port {port}";
        }
        catch (Exception ex) when (ex is System.Net.NetworkInformation.NetworkInformationException or PlatformNotSupportedException) { }
        return null;
    }
    private long _nextRunning;

    private static bool AnyRunning(string[] names)
    {
        foreach (string name in names)
        {
            try
            {
                var processes = Process.GetProcessesByName(name);
                try { if (processes.Any(p => p.Id != Environment.ProcessId)) return true; }
                finally { foreach (var process in processes) process.Dispose(); }
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            { }
        }
        return false;
    }

    private bool ExtraBusy(PetSettings settings)
    {
        long now = Environment.TickCount64;
        bool gpuEnabled = settings.DetectBusy && settings.AutoGpuQuiet;
        if (_gpuSample?.IsCompleted == true)
        {
            if (_gpuSample.Status == TaskStatus.RanToCompletion && gpuEnabled)
                _gpu = _gpuSample.Result;
            else { _ = _gpuSample.Exception; _gpu = null; }
            _gpuSample = null;
        }
        if (gpuEnabled)
        {
            if (_gpuSample == null && now >= _nextGpu)
            {
                _nextGpu = now + 5000;
                _gpuSample = Task.Run(GpuPerformance.Sample);
            }
            _gpuBusy = _gpu is double load && QuietRules.CpuBusy(load, settings.QuietGpuPercent, _gpuBusy);
        }
        else { _gpu = null; _gpuBusy = false; _nextGpu = 0; }

        var names = QuietRules.EnabledApps(settings, foreground: false);
        var ports = QuietRules.EnabledPorts(settings);
        string rule = string.Join(",", names) + "|" + string.Join(",", ports);
        if (!string.Equals(rule, _runningRule, StringComparison.OrdinalIgnoreCase))
        { _runningRule = rule; _runningReason = null; _nextRunning = 0; }
        if (_runningSample?.IsCompleted == true)
        {
            if (_runningSample.Status == TaskStatus.RanToCompletion &&
                string.Equals(_runningSample.Result.Rule, rule, StringComparison.OrdinalIgnoreCase))
                _runningReason = _runningSample.Result.Reason;
            else _ = _runningSample.Exception;
            _runningSample = null;
        }
        if ((names.Length > 0 || ports.Length > 0) && _runningSample == null && now >= _nextRunning)
        {
            _nextRunning = now + 5000;
            _runningSample = Task.Run(() => (rule, BackgroundRule(names, ports)));
        }
        return _gpuBusy ? Note($"GPU load {_gpu:P0}") : _runningReason != null && Note(_runningReason);
    }

    private bool _away;
    private IAudioMeter? _meter;

    private static string? ForegroundProcessName(IntPtr handle)
    {
        GetWindowThreadProcessId(handle, out uint pid);
        if (pid == 0 || pid == Environment.ProcessId) return null;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        { return null; }
    }

    public bool Busy(PetSettings settings)
    {
        QuietReason = null;
        bool extraBusy = ExtraBusy(settings);
        bool fullscreen = settings.DetectBusy && (settings.QuietFullscreen ?? settings.AutoQuiet);
        if (settings.DetectBusy && settings.AutoQuiet)
        {
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                var total = kernel + user;
                if (_lastTotal > 0 && total > _lastTotal)
                    _cpu = Math.Clamp(_cpu * .6 + .4 * (1 - (idle - _lastIdle) / (double)(total - _lastTotal)), 0, 1);
                _lastIdle = idle;
                _lastTotal = total;
                _cpuBusy = QuietRules.CpuBusy(_cpu, settings.QuietCpuPercent, _cpuBusy);
                if (_cpuBusy) return Note($"CPU load {_cpu:P0}");
            }
        }
        else { _cpu = 0; _cpuBusy = false; _lastTotal = _lastIdle = 0; }
        if (extraBusy) return true;
        var names = QuietRules.EnabledApps(settings, foreground: true);
        if (!fullscreen && names.Length == 0) return false;
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero || handle == GetShellWindow()) return false;
        if (names.Length != 0 && QuietRules.Matches(ForegroundProcessName(handle), names)) return Note("A listed application is in front");
        return fullscreen && ForegroundFullscreen(handle) && Note("Fullscreen application");
    }

    internal static bool ForegroundFullscreen() => ForegroundFullscreen(GetForegroundWindow());

    private static bool ForegroundFullscreen(IntPtr handle)
    {
        if (handle == IntPtr.Zero || handle == GetShellWindow() || !GetWindowRect(handle, out var window)) return false;
        var monitor = WinForms.Screen.FromHandle(handle).Bounds;
        return window.Left <= monitor.Left && window.Right >= monitor.Right &&
               window.Top <= monitor.Top && window.Bottom >= monitor.Bottom;
    }

    internal static uint? IdleMilliseconds()
    {
        var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref input) ? unchecked((uint)Environment.TickCount - input.Tick) : null;
    }

    public bool UserActive() => PetJournal.ActiveIdle(IdleMilliseconds());

    public bool Returned(int minutes)
    {
        if (IdleMilliseconds() is not uint idle) return false;
        bool returned = _away && idle < 5000;
        _away = idle >= Math.Clamp(minutes, 1, 60) * 60000;
        return returned;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints(int flow, uint mask, out IntPtr devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(ref Guid iid, uint flags, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeter { void GetPeakValue(out float value); }

    internal static object OpenEndpoint(Guid id)
    {
        var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        var devices = (IDevices)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, true)!)!;
        try
        {
            devices.GetDefaultAudioEndpoint(0, 1, out var device);
            try
            {

                device.Activate(ref id, 23, IntPtr.Zero, out var instance);
                return instance;
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(devices); }
    }

    internal bool CanSingNow()
    {
        if (IdleMilliseconds() is not < 600000) return false;
        var h = GetForegroundWindow();
        if (h != 0 && h != GetShellWindow() && GetWindowRect(h, out var w))
        {
            var monitor = WinForms.Screen.FromHandle(h).Bounds;
            if (w.Left <= monitor.Left && w.Right >= monitor.Right && w.Top <= monitor.Top && w.Bottom >= monitor.Bottom) return false;
        }
        try
        {
            _meter ??= (IAudioMeter)OpenEndpoint(typeof(IAudioMeter).GUID);
            _meter.GetPeakValue(out float level);
            return level <= .012;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or TypeLoadException) { return false; }
    }

    public void Dispose()
    {
        if (_meter != null) Marshal.ReleaseComObject(_meter);
        _meter = null;
        ListenForMusic(false);
    }
}

public partial class MainWindow
{
    private readonly DesktopActivity _desktop = new();
    private static bool _busy;
    private void CheckDesktop()
    {
        bool wasBusy = _busy;
        _busy = _desktop.Busy(_settings);
        if (wasBusy != _busy)
        {
            foreach (var p in Pets)
            {
                p._mascot.ScanWindows = !_busy && !_gameMode && !_settings.PerformanceMode;
                if (_busy) p.StopVoice();
            }
        }
        bool returned = _settings.AwayGreetings && _desktop.Returned(_settings.AwayMinutes);
        bool quiet = _gameMode || _busy || Memory.Silent(DateTimeOffset.Now);
        bool enabled = _settings.MusicDance && !quiet && !_paused && IsVisible &&
            !Pets.Any(p => p._mascot.IsSinging || p._songPlayer?.CurrentTitle != null);
        _desktop.ListenForMusic(enabled, _settings.WindowComments ? _settings.ExcludedTitles : null);
        UpdateDesktopDance(_desktop.Playing, DanceClock.Seconds);
        if (quiet || _paused || !IsVisible) return;
        if (returned && _settings.IdleChatter)
        {
            _life.Touch(6);
            Respond(Memory.RememberFacts && Memory.Nickname.Length > 0 ? $"Welcome back, {Memory.Nickname}!" : "Welcome back!");
        }
    }

    private DanceClock _danceClock = new();
    private DesktopActivity.Playback? _lastPlayback;
    private double _danceAfter;

    internal void UpdateDesktopDance(DesktopActivity.Playback? playback, double now)
    {
        if (_lastPlayback?.Source != playback?.Source)
        {
            foreach (var pet in Pets) pet._mascot.EndDesktopDance();
            _danceClock = new();
            _danceAfter = 0;
        }
        bool changed = playback != _lastPlayback;
        _lastPlayback = playback;
        if (playback == null || playback.Duration < 5) return;
        if (Pets.Any(p => p._mascot.DancingToDesktop))
        {
            if (changed) _danceClock.Follow(playback.Pulse, now, false);
            return;
        }
        if (now < _danceAfter) return;
        _danceClock.Follow(playback.Pulse, now, true);
        int beats = 24 + 8 * Random.Shared.Next(4);
        bool started = false;
        foreach (var pet in Pets)
        {
            if (!pet.AvailableForPair || pet._mount != null || pet._rider != null || pet._menuPressed ||
                pet.ContextMenu.IsOpen || pet.HasConversation || !pet._mascot.IsFree || pet._mascot.PursuingSnack ||
                !pet._mascot.CurrentOnGround || pet._mascot.IsFollowing) continue;
            pet._mascot.DanceTo(_danceClock, beats, true);
            started |= pet._mascot.DancingToDesktop;
        }
        int rest = playback.Kind == PlaybackKind.Player || playback.Hint > 0 ?
            Random.Shared.Next(18, 54) : Random.Shared.Next(30, 81);
        _danceAfter = now + (started ? beats * _danceClock.Period + rest : 6);
    }

    private string ListeningReport()
    {
        foreach (var pet in Pets)
            if (pet._songPlayer?.CurrentTitle is { } title) return $"We're playing {title}.";
        if (!_settings.MusicDance) return "Desktop dancing is off. You can enable it in Settings → Music.";
        if (_desktop.Playing is not { } playing) return "I haven't detected music yet.";
        string tempo = playing.Pulse.Confidence >= .22 ? $" About {playing.Pulse.Bpm:0} beats per minute." : "";
        return $"I hear music from {playing.Source}.{tempo}";
    }
}
