using System.IO;
using System.Security.Cryptography;
using System.Text;
using NeuroPet.Core;

namespace NeuroPet.App;

// A connection is created only through the Windows folder picker. No path from a
// catalog result, chat command or copied settings file is opened as a library.
internal sealed class KaraokeLibrary
{
    private static readonly Lazy<KaraokeLibrary> Current = new(() => new(Path.Combine(AppContext.BaseDirectory, "karaoke-folder.dpapi")));
    internal static KaraokeLibrary Shared => Current.Value;
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("EvilPet.LibraryFolder.v1");
    private readonly string _preference;
    private CancellationTokenSource _lifetime = new();
    private Task<string[]>? _scan;
    internal string? Folder { get; private set; }
    internal CancellationToken Connection => _lifetime.Token;
    internal event Action? Changed;

    internal KaraokeLibrary(string preference)
    {
        _preference = preference;
        try
        {
            if (File.Exists(preference) && new FileInfo(preference).Length < 65536)
            {
                string folder = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(preference), Purpose,
                    DataProtectionScope.CurrentUser));
                if (Valid(folder)) Folder = folder;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException) { }
    }

    private static bool Valid(string path) => Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\?\") && !path.StartsWith(@"\\.\") && !Path.EndsInDirectorySeparator(path) &&
        !string.IsNullOrWhiteSpace(Path.GetFileName(path));

    internal void Connect(string? path, string songs)
    {
        if (path == null) File.Delete(_preference);
        else
        {
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!Valid(path) || Contains(path, songs) || Contains(songs, path))
                throw new ArgumentException("Choose a separate music folder outside the app's songs folder.");
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(path), Purpose, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(_preference, bytes);
        }
        Folder = path;
        _scan = null;
        _lifetime.Cancel();
        _lifetime.Dispose();
        _lifetime = new();
        Changed?.Invoke();
    }

    private static bool Contains(string root, string file)
    {
        string relative = Path.GetRelativePath(root, file);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(@"..\", StringComparison.Ordinal);
    }

    // The dispatcher owns connection state. Only workers touch the selected folder.
    internal Task<string[]> ListAsync(CancellationToken token)
    {
        if (Folder is not { } root) return Task.FromResult(Array.Empty<string>());
        if (_scan is not { IsCompleted: false })
        {
            var connection = Connection;
            _scan = Task.Run(() =>
            {
                var files = new List<string>();
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new IOException();
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true, MaxRecursionDepth = 8, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden
                };
                foreach (var file in Directory.EnumerateFiles(root, "*", options))
                {
                    connection.ThrowIfCancellationRequested();
                    if (Path.GetExtension(file).ToLowerInvariant() is ".mp3" or ".wav" or ".wma" or ".m4a") files.Add(file);
                    if (files.Count >= 10000) break;
                }
                return files.ToArray();
            }, connection);
        }
        return _scan.WaitAsync(token);
    }

    internal async Task<string> CopyAsync(string songs, string path, string? id, bool timing, CancellationToken token)
    {
        var root = Folder ?? throw new InvalidOperationException("Folder disconnected.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, Connection);
        var ct = linked.Token;
        return await Task.Run(() =>
        {
            if (!Path.IsPathFullyQualified(path) || !Contains(root, path)) throw new IOException();
            for (var parent = Directory.GetParent(path); ; parent = parent.Parent)
            {
                ct.ThrowIfCancellationRequested();
                if (parent == null || (parent.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException();
                if (parent.FullName.Equals(root, StringComparison.OrdinalIgnoreCase)) break;
            }
            return KaraokeCopies.Import(songs, path, id, timing, ct);
        }, ct);
    }
}
