using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using NeuroPet.Core;

namespace NeuroPet.App;

internal static class KaraokeRequests
{
    internal sealed record Result(string? Path, KaraokePage? Page, string[] Connected, bool FolderOffline = false);

    internal static bool Recoverable(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException or
        CryptographicException or ArgumentException or OperationCanceledException or NotSupportedException or
        HttpRequestException or JsonException or InvalidOperationException;

    // Java stores catalog IDs beside the recordings. A row can only select a
    // pre-indexed file in this exact folder. Never open a path from the table.
    internal static bool ValidId(string id) => id.Length is >= 8 and <= 64 &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    internal static Dictionary<string, string> IndexNames(string root, CancellationToken token)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            string index = Path.Combine(root, "karaoke.tsv");
            if (!File.Exists(index) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(index) & FileAttributes.ReparsePoint) != 0) return names;
            using var stream = File.OpenRead(index);
            if (stream.Length > 2 * 1024 * 1024) return names;
            using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true));
            while (reader.ReadLine() is { } line)
            {
                token.ThrowIfCancellationRequested();
                int tab = line.IndexOf('\t');
                if (tab is < 8 or > 64 || !ValidId(line[..tab])) continue;
                var value = line[(tab + 1)..];
                if (value.Length is > 0 and <= 255 && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                    names[line[..tab]] = value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { names.Clear(); }
        return names;
    }

    internal static string? FromIndex(string? root, IEnumerable<string> files, string id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (root == null || !files.Any()) return null;
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!IndexNames(root, token).TryGetValue(id, out var name)) return null;
        var path = files.FirstOrDefault(f => string.Equals(Path.GetDirectoryName(f), root, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
        try
        {
            if (path != null && File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0) return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    internal static Task<string?> MatchAsync(KaraokeEntry entry, string songs, IEnumerable<string> local,
        string? folder, string[] connected, CancellationToken token) => Task.Run(() =>
            FromIndex(songs, local, entry.Id, token) ?? SongRequests.Match(entry, local, SongPlayer.ScoreSeconds, token) ??
            FromIndex(folder, connected, entry.Id, token) ?? SongRequests.Match(entry, connected, SongPlayer.ScoreSeconds, token), token);

    internal static async Task<Result> Resolve(string songs, SongPlayer player, KaraokeLibrary library, string query,
        string? account, Func<bool> allowSearch, CancellationToken token, HttpClient? client = null)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(token, library.Connection);
        var ct = pending.Token;
        await player.RefreshPlaylistAsync(songs).WaitAsync(ct);
        var local = player.Playlist;
        bool random = query.Length == 0;
        if (random && local.Count > 0)
            return new(await Task.Run(() => SongRequests.Any(local, account), ct), null, []);
        var ranked = await Task.Run(() => SongRequests.Rank(local, query, account, 2), ct);
        ct.ThrowIfCancellationRequested();
        if (SongRequests.Choose(ranked, query) is { } have) return new(have, null, []);
        string[] connected;
        bool offline = false;
        try { connected = await library.ListAsync(ct); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { connected = []; offline = true; }
        var other = random ? Array.Empty<SongRequests.Recording>() :
            await Task.Run(() => SongRequests.Rank(connected, query, account, 2), ct);
        ct.ThrowIfCancellationRequested();
        string? file = random ? await Task.Run(() => SongRequests.Any(connected, account), ct)
            : SongRequests.Choose(other, query);
        KaraokePage? page = null;
        KaraokeEntry? best = null;
        if (file == null && ranked.Count == 0 && other.Count == 0 && !offline &&
            SongRequests.CanSend(query) && allowSearch())
        {
            page = await KaraokeCatalog.Search(query, 0, ct, client);
            ct.ThrowIfCancellationRequested();
            if (!allowSearch()) return new(null, null, connected);
            best = SongRequests.Best(page.Items, query, account);
            if (best != null)
            {
                var result = await MatchAsync(best, songs, local, library.Folder, connected, ct);
                ct.ThrowIfCancellationRequested();
                if (result != null && player.PositionOf(result) >= 0) return new(result, page, connected);
                file = result;
            }
        }
        if (file == null) return new(null, page, connected, offline);
        ct.ThrowIfCancellationRequested();
        var copy = await library.CopyAsync(songs, file, best?.Id, true, ct);
        await player.RefreshPlaylistAsync(songs, changed: true);
        ct.ThrowIfCancellationRequested();
        return new(copy, page, connected);
    }
}
