using System.IO;

namespace NeuroPet.Core;

// The WPF dispatcher owns the current snapshot. A worker only builds a new
// one. All pets can browse the same list without sharing playback state.
internal sealed class SongLibrary
{
    internal sealed class Index
    {
        internal IReadOnlyList<string> Paths { get; }
        internal Dictionary<string, int> Positions { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

        internal Index(string dir, string[] files)
        {
            Paths = Array.AsReadOnly(files);
            for (int i = 0; i < files.Length; i++)
            {
                string key = Path.GetRelativePath(dir, files[i]).Replace('\\', '/');
                Positions[key] = i;
                Keys[files[i]] = key;
            }
        }
    }

    internal Index Current { get; private set; } = new("", []);
    private long _request;
    private Task? _pending;
    private string? _pendingDir;

    private static Index? Scan(string dir)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint };
            var files = Directory.EnumerateFiles(dir, "*", options)
                .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".mp3" or ".wma" or ".wav" or ".m4a")
                .OrderBy(p => p).ToArray();
            return new Index(dir, files);
        }
        catch (DirectoryNotFoundException) { return new Index(dir, []); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private void Publish(long request, Index? index)
    {
        if (request != _request || index == null || Current.Paths.SequenceEqual(index.Paths)) return;
        Current = index;
    }

    internal void Reload(string dir)
    {
        _pending = null;
        Publish(++_request, Scan(dir));
    }

    internal Task Refresh(string dir, bool changed = false)
    {
        if (!changed && _pending is { IsCompleted: false } && _pendingDir == dir) return _pending;
        _pendingDir = dir;
        return _pending = RefreshAsync(dir, ++_request);
    }

    private async Task RefreshAsync(string dir, long request)
    {
        var index = await Task.Run(() => Scan(dir));
        Publish(request, index);
    }
}
