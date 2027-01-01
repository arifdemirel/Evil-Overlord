using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NeuroPet.Core;

// One WinMM alias per playback. Commands never address other players or
// change the system mixer. Only the initial open contains a file name.
internal sealed class LocalMp3 : IDisposable
{
    [DllImport("winmm.dll", EntryPoint = "mciSendStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint Send(string command, StringBuilder? result, int length, nint callback);

    private static long _next;
    private readonly string _alias = "evilpet" + Interlocked.Increment(ref _next).ToString(CultureInfo.InvariantCulture);
    private readonly StringBuilder _answer = new(64);
    private bool _open;
    internal double Duration { get; private set; }

    private LocalMp3() { }

    internal static LocalMp3? TryOpen(string path, int volume)
    {
        if (!OperatingSystem.IsWindows() || !path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) return null;
        string full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\") || full.Length > 240 || full.IndexOfAny(['"', '\r', '\n', '\0']) >= 0) return null;
        var track = new LocalMp3();
        try
        {
            if (Send($"open \"{full}\" type mpegvideo alias {track._alias}", null, 0, 0) != 0) return null;
            track._open = true;
            if (track.Command($"set {track._alias} time format milliseconds") &&
                (track.Duration = track.Seconds("length")) > 0 && track.Mode == "stopped" &&
                track.SetVolume(volume)) return track;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        track.Dispose();
        return null;
    }

    private bool Command(string text) => _open && Send(text, null, 0, 0) == 0;
    private string Status(string field)
    {
        _answer.Clear();
        return _open && Send($"status {_alias} {field}", _answer, _answer.Capacity, 0) == 0
            ? _answer.ToString().Trim() : "";
    }
    private double Seconds(string field) =>
        int.TryParse(Status(field), NumberStyles.None, CultureInfo.InvariantCulture, out int ms) ? ms / 1000d : -1;
    internal double Position => Seconds("position");
    internal string Mode => Status("mode");
    internal bool SetVolume(int volume) => Command($"setaudio {_alias} volume to {Math.Clamp(volume, 0, 100) * 10}");
    internal bool Start() => Command($"play {_alias}");
    internal bool Pause(bool pause) => Command((pause ? "pause " : "resume ") + _alias);
    internal bool Seek(int milliseconds) => milliseconds >= 0 && milliseconds < Duration * 1000 &&
        Command($"seek {_alias} to {milliseconds}") && Start();
    public void Dispose()
    {
        if (!_open) return;
        Command($"close {_alias}");
        _open = false;
    }
}
