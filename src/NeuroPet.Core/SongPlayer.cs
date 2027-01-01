using System.IO;
// Plays MP3s from assets/NeuroPet/songs via the built-in Windows Media
// Player COM object (WMPlayer.OCX) - no NuGet package needed, strictly local.
using System.Runtime.InteropServices;

namespace NeuroPet.Core;

public sealed class SongPlayer : IDisposable
{
    private dynamic? _player;
    public SongPlayer() { }
    internal SongPlayer(object media) => _player = media;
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
    private bool _paused, _hasStarted;
    private long _requestedAt;
    public bool Playing => _prepared == null && CurrentTitle != null && !_paused;
    public bool NearEnd => _knownDuration > 0 && _knownDuration - _lastPosition < 6;
    private double _lastPosition; private double _knownDuration;
    public double FractionHeard => EndedNaturally ? 1 : _knownDuration > 0 ? Math.Clamp(_lastPosition / _knownDuration, 0, 1) : 0;
    public bool EndedNaturally { get; private set; }
    public bool PlaybackFinished()
    {
        if (!Playing || _player is null) return false;
        EndedNaturally = false;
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
                    _clock.Observe(position, Environment.TickCount64);
                    _lastPosition = position;
                }
                if (double.IsFinite(duration) && duration > 0) _knownDuration = duration;
            }
            EndedNaturally = _hasStarted && (state == 8 || state == 1 && _knownDuration > 0 &&
                _lastPosition >= _knownDuration - Math.Min(.5, _knownDuration * .2));
            if (state == 8 || _hasStarted && state == 1) return true;
        }
        catch (COMException) { }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        return !_hasStarted && Environment.TickCount64 - _requestedAt > 15000;
    }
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
        if (_player is not null && Math.Round(_mix) != Math.Round(level))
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
        _hasStarted = EndedNaturally = false;
        _lastPosition = _knownDuration = 0;
        _mix = -1;
    }

    public void Play(string path)
    {
        Prepare(path);
        StartPrepared();
    }

    public bool StartPrepared()
    {
        if (_prepared is not { } path) return false;
        if (!File.Exists(path)) { Stop(); return false; }
        try
        {
            _score = SingScore.Load(path);
            _captions = TimedCaptions.Load(path, _score.CaptionLead);
            _player ??= Activator.CreateInstance(Type.GetTypeFromProgID("WMPlayer.OCX") ??
                throw new InvalidOperationException("Windows Media Player is unavailable")) ??
                throw new InvalidOperationException("Windows Media Player could not be created");
            _player.settings.autoStart = false;
            _player.settings.volume = (int)Math.Round(_mix < 0 ? Volume : _mix);
            _player.URL = path;
            _player.controls.play();
            _requestedAt = Environment.TickCount64;
            _prepared = null;
            return true;
        }
        catch (Exception ex)
        {
            Stop();
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "song_error.log"), $"{DateTime.Now}: {ex}\n"); } catch { }
            return false;
        }
    }

    public bool SetPaused(bool paused)
    {
        if (_player is null || _prepared != null || CurrentTitle == null) return false;
        if (_paused == paused) return true;
        try
        {
            if (paused) _player.controls.pause();
            else
            {
                _player.controls.play();
                _requestedAt = Environment.TickCount64;
            }
            long now = Environment.TickCount64;
            _clock.Set(_clock.Position(now), now, !paused && _hasStarted);
            _paused = paused;
            return true;
        }
        catch (Exception error) when (error is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        { return false; }
    }
    public void Stop()
    {
        try { _player?.controls.stop(); } catch { }
        if (ActiveFile != null && Path.GetFileName(Path.GetDirectoryName(ActiveFile))?.StartsWith("request-", StringComparison.Ordinal) == true)
            try { _player?.close(); } catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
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
