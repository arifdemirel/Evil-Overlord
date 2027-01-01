using System.IO;
// Local MP3s use Windows MCI. Windows Media Player handles other formats
// and files rejected by the MCI decoder.
using System.Runtime.InteropServices;

namespace NeuroPet.Core;

public sealed class SongPlayer : IDisposable
{
    private dynamic? _player;
    public SongPlayer() { }
    private readonly bool _useInjectedMedia;
    internal SongPlayer(object media) { _player = media; _useInjectedMedia = true; }
    internal LocalMp3? Mp3 { get; private set; }
    private SingScore? _score;
    private TimedCaptions? _captions;
    private readonly PerformanceClock _clock = new();
    private double Moment => _clock.Moment(Environment.TickCount64);
    public bool Loud => _score?.Loud(Moment) == true;
    public double Beat => _score?.Beat(Moment + .05) ?? 0;
    public string Caption => _captions?.At(Moment) ?? "";
    public double CaptionPosition => _clock.Position(Environment.TickCount64) + .12;
    public TimedCaptions.Line? CaptionLine(bool backing) => _captions?.Cue(CaptionPosition, backing);
    public (string First, string? Second) Speakers(TimedCaptions.Line line, string lead, string? partner, bool rider) =>
        _score?.Speakers(line, lead, partner, rider) ?? (lead, null);
    private string? _prepared;
    private bool _paused, _hasStarted, _opened, _nearEndBeforeReset;
    private long _requestedAt;
    public bool Playing => _prepared == null && CurrentTitle != null && !_paused;
    public bool NearEnd => _knownDuration > 0 && _knownDuration - _lastPosition < 6;
    private double _lastPosition; private double _knownDuration;
    internal double ReportedPosition => _lastPosition;
    public double FractionHeard => EndedNaturally ? 1 : _knownDuration > 0 ? Math.Clamp(_lastPosition / _knownDuration, 0, 1) : 0;
    public bool EndedNaturally { get; private set; }
    public bool PlaybackFinished()
    {
        if (!Playing) return false;
        EndedNaturally = false;
        if (Mp3 is { } track)
        {
            double position = track.Position;
            if (position < 0) return true;
            long now = Environment.TickCount64;
            if (position > 0)
            {
                _hasStarted = true;
                _lastPosition = position;
                _clock.Observe(position, now);
            }
            // Songs.java uses the final 60 ms as the end boundary and gives
            // a new start or resume 1.5 seconds before checking stopped mode.
            if (_hasStarted && _lastPosition >= _knownDuration - .06) return EndedNaturally = true;
            if (now - _requestedAt <= 1500) return false;
            string mode = track.Mode;
            EndedNaturally = mode == "stopped" && _hasStarted && AtEnd;
            return mode is "" or "stopped";
        }
        if (_player is null) return false;
        try
        {
            int state = (int)_player.playState;
            if (state == 3)
            {
                _hasStarted = true;
                double position = (double)_player.controls.currentPosition;
                double duration = (double)_player.currentMedia.duration;
                if (double.IsFinite(position) && position >= 0)
                {
                    // WMP can rewind to zero before reporting stopped. Keep
                    // the last near-end observation across that transition.
                    _nearEndBeforeReset = position == 0 && (_nearEndBeforeReset || AtEnd);
                    _clock.Observe(position, Environment.TickCount64);
                    _lastPosition = position;
                }
                if (double.IsFinite(duration) && duration > 0) _knownDuration = duration;
            }
            EndedNaturally = _hasStarted && (state == 8 || state == 1 && (AtEnd || _nearEndBeforeReset));
            if (state == 8 || _hasStarted && state == 1) return true;
        }
        catch (COMException) { }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        return !_hasStarted && Environment.TickCount64 - _requestedAt > 15000;
    }
    private bool AtEnd => _knownDuration > 0 && _lastPosition >= _knownDuration - Math.Min(.5, _knownDuration * .2);
    // Share the position sampled by PlaybackFinished with the singer and
    // duet partner instead of calling the media COM object on each frame.
    public string? SingingFrame(string character, bool duet = false, bool sway = true, bool smooth = true) =>
        _score?.FrameName(Moment, character, duet, sway, smooth);
    internal string? StageFrame(string character, bool duet, bool sway, bool smooth, ref bool joined) =>
        _score?.FrameName(Moment, character, duet, sway, smooth, ref joined);
    public int RiderMouth => Playing ? _score?.RiderMouth(Moment) ?? 0 : 0;
    public bool Sounds(string character, bool duet) => _score?.Sounds(Moment, character, duet) ?? true;

    private int _volume = 100;
    private double _mix = -1;
    private bool _mixing;
    public int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 100);
            if (!_mixing || _volume == 0 || _mix > _volume) SetLevel(_volume);
        }
    }

    private void SetLevel(double level)
    {
        if (Mp3 is { } track && Math.Round(_mix) != Math.Round(level))
        {
            if (!track.SetVolume((int)Math.Round(level))) { Stop(); return; }
        }
        else if (_player is not null && Math.Round(_mix) != Math.Round(level))
        {
            try { _player.settings.volume = (int)Math.Round(level); }
            catch (COMException) { }
        }
        _mix = level;
    }

    public void Mix(bool speaking, bool dictating)
    {
        _mixing = true;
        SetLevel(StagePlayback.Mix(_mix, Volume, speaking, dictating));
    }
    public string? CurrentTitle { get; private set; }
    public string? ActiveFile => CurrentTitle == null ? null : _selectedPath;
    private readonly SongLibrary _library = new();
    private string? _selectedPath;
    private SongPlayer(SongLibrary library) => _library = library;
    public SongPlayer NewPlayer() => new(_library);
    public IReadOnlyList<string> Playlist => _library.Current.Paths;
    public int CurrentIndex => _selectedPath == null ? -1 : PositionOf(_selectedPath);
    public int PositionOf(string path) => _library.Current.Keys.TryGetValue(path, out var key) ? Resolve(key) : -1;
    public int Resolve(string key) => _library.Current.Positions.GetValueOrDefault(key, -1);
    public string Key(string path) => _library.Current.Keys[path];
    public string? AvailableKey(string path) => _library.Current.Keys.TryGetValue(path, out var key) && File.Exists(path) ? key : null;
    public string? IndexedPath(string key) => _library.Current.Positions.TryGetValue(key, out var index) ? Playlist[index] : null;

    public string[] AvailableTracks(SongList list) =>
        list.Tracks.Where(key => IndexedPath(key) is { } path && File.Exists(path)).ToArray();

    public void LoadPlaylist(string dir) => _library.Reload(dir);
    public Task RefreshPlaylistAsync(string dir, bool changed = false) => _library.Refresh(dir, changed);

    public void SaveQueue(string path, IEnumerable<string> queue)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        File.WriteAllLines(path, queue.Where(p => PositionOf(p) >= 0)
            .Select(p => Path.GetRelativePath(dir, p)));
    }

    // Resolve references only against the already indexed local library, without opening user-specified URLs.
    public IEnumerable<string> ReadQueue(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var library = Playlist.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadLines(path).Take(10000))
        {
            var entry = line.Trim();
            if (entry.Length == 0 || entry.StartsWith('#') || entry.Contains("://")) continue;
            string full = Path.GetFullPath(entry, dir);
            if (library.TryGetValue(full, out string? track)) yield return track;
        }
    }

    public void PlayAt(int index)
    {
        if (index < 0 || index >= Playlist.Count) return;
        string path = Playlist[index];
        Play(path);
        _selectedPath = CurrentTitle != null ? path : null;
    }

    public void PlayNext() { if (Playlist.Count > 0) PlayAt((CurrentIndex + 1) % Playlist.Count); }
    public void PlayPrevious() { if (Playlist.Count > 0) PlayAt(CurrentIndex < 0 ? Playlist.Count - 1 : (CurrentIndex - 1 + Playlist.Count) % Playlist.Count); }
    public void PlayRandom() { if (Playlist.Count > 0) PlayAt(Random.Shared.Next(Playlist.Count)); }

    // Prefer track-specific timing, then look for the same local title without the version label.
    internal static string Sidecar(string path, string extension)
    {
        string exact = Path.ChangeExtension(path, extension);
        if (File.Exists(exact)) return exact;
        string title = Path.GetFileNameWithoutExtension(path);
        foreach (string suffix in new[] { " (Vocals)", " (Instrumental)", " (Karaoke)" })
        {
            if (!title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || title.Length == suffix.Length) continue;
            string sibling = Path.Combine(Path.GetDirectoryName(path) ?? "", title[..^suffix.Length] + extension);
            if (File.Exists(sibling)) return sibling;
        }
        return exact;
    }

    /// <summary>Song length in seconds from the sibling .sing score file, if present.</summary>
    public static double SingDuration(string mp3Path) => ScoreSeconds(mp3Path) ?? 8;

    // Never treat the fallback playback length as evidence of a catalog match.
    public static double? ScoreSeconds(string path)
    {
        try
        {
            string score = Sidecar(path, ".sing");
            if (!File.Exists(score) || (File.GetAttributes(score) & FileAttributes.ReparsePoint) != 0) return null;
            using var stream = File.OpenRead(score);
            if (stream.Length > 2 * 1024 * 1024) return null;
            using var reader = new StreamReader(stream);
            for (int i = 0; i < 64 && reader.ReadLine() is { } line; i++)
                if (line.StartsWith("seconds=", StringComparison.Ordinal) &&
                    double.TryParse(line.AsSpan(8), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var seconds) &&
                    double.IsFinite(seconds) && seconds > 0) return seconds;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }

    public bool PrepareAt(int index)
    {
        if (index < 0 || index >= Playlist.Count) return false;
        Prepare(Playlist[index]);
        _selectedPath = _prepared;
        return CurrentIndex >= 0;
    }

    private void Prepare(string path)
    {
        Stop();
        if (!File.Exists(path)) return;
        _selectedPath = null;
        _prepared = path;
        CurrentTitle = Path.GetFileNameWithoutExtension(path);
        _hasStarted = _nearEndBeforeReset = EndedNaturally = false;
        _lastPosition = _knownDuration = 0;
        _mix = -1;
    }

    public void Play(string path)
    {
        Prepare(path);
        StartPrepared();
    }

    // Load only the selected local file during the entrance. Windows can
    // prepare its decoder while the cast assembles, without issuing play.
    public bool OpenPrepared()
    {
        if (_prepared is not { } path) return false;
        if (_opened) return true;
        if (!File.Exists(path)) { Stop(); return false; }
        try
        {
            _score = SingScore.Load(path);
            _captions = TimedCaptions.Load(path, _score.CaptionLead);
            if (!_useInjectedMedia) Mp3 = LocalMp3.TryOpen(path, OutputVolume);
            if (Mp3 == null) OpenWindowsPlayer(path);
            else _knownDuration = Mp3.Duration;
            _opened = true;
            return true;
        }
        catch (Exception ex) { return PlaybackError(ex); }
    }

    private int OutputVolume => (int)Math.Round(_mix < 0 ? Volume : _mix);

    private void OpenWindowsPlayer(string path)
    {
        _player ??= Activator.CreateInstance(Type.GetTypeFromProgID("WMPlayer.OCX") ??
            throw new InvalidOperationException("Windows Media Player is unavailable")) ??
            throw new InvalidOperationException("Windows Media Player could not be created");
        _player.settings.autoStart = false;
        _player.settings.volume = OutputVolume;
        _player.URL = path;
    }

    public bool StartPrepared()
    {
        if (!OpenPrepared()) return false;
        if (!File.Exists(_prepared)) { Stop(); return false; }
        try
        {
            if (Mp3 is { } track && (!track.SetVolume(OutputVolume) || !track.Start()))
            {
                track.Dispose();
                Mp3 = null;
                _knownDuration = 0;
                OpenWindowsPlayer(_prepared);
            }
            if (Mp3 == null)
            {
                _player!.settings.volume = OutputVolume;
                _player.controls.play();
            }
            _requestedAt = Environment.TickCount64;
            _prepared = null;
            _opened = false;
            return true;
        }
        catch (Exception ex) { return PlaybackError(ex); }
    }

    private bool PlaybackError(Exception ex)
    {
        Stop();
        try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "song_error.log"), $"{DateTime.Now}: {ex}\n"); } catch { }
        return false;
    }

    public bool SetPaused(bool paused)
    {
        if (_prepared != null || CurrentTitle == null) return false;
        if (_paused == paused) return true;
        if (Mp3 is { } track)
        {
            if (!track.Pause(paused)) return false;
            double position = track.Position;
            if (position >= 0) _lastPosition = position;
            _clock.Set(_lastPosition, Environment.TickCount64, !paused);
            if (!paused) _requestedAt = Environment.TickCount64;
            _paused = paused;
            return true;
        }
        if (_player is null) return false;
        try
        {
            if (paused) _player.controls.pause();
            else
            {
                _player.controls.play();
                _requestedAt = Environment.TickCount64;
            }
            // A pause can land between two regular polls. Freeze at the backend
            // position, falling back to the estimate if the device is changing.
            double position = _clock.Position(Environment.TickCount64);
            if (_hasStarted)
            {
                try
                {
                    double reported = _player.controls.currentPosition;
                    if (double.IsFinite(reported) && reported >= 0) position = _lastPosition = reported;
                }
                catch (Exception error) when (error is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
            }
            _clock.Set(position, Environment.TickCount64, !paused && _hasStarted);
            _paused = paused;
            return true;
        }
        catch (Exception error) when (error is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        { return false; }
    }
    public void Stop()
    {
        if (Mp3 is { } track)
        {
            track.Dispose();
            Mp3 = null;
        }
        else
        {
            try { _player?.controls.stop(); } catch { }
            if (_opened || ActiveFile != null && Path.GetFileName(Path.GetDirectoryName(ActiveFile))?.StartsWith("request-", StringComparison.Ordinal) == true)
                try { _player?.close(); } catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        }
        _opened = false;
        _prepared = null;
        _mixing = false;
        _paused = false;
        CurrentTitle = null;
        _score = null;
        _clock.Set(0, Environment.TickCount64, false);
        _captions = null;
    }

    public void Dispose()
    {
        Stop();
        try { if (_player is IDisposable d) d.Dispose(); } catch { }
        _player = null;
    }
}
