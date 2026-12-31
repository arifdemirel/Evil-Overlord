using System.IO;
using System.Text;
using NeuroPet.Core;

namespace NeuroPet.App;

// Read Java's conf/songlists.tsv as a draft. No value in the file is ever
// opened or fetched. Only library keys already known to the app can play.
internal sealed class JavaSongLists
{
    internal List<SongList> Lists { get; } = [];
    internal List<string> Queue { get; } = [];
    internal List<string> AvailableQueue { get; } = [];
    internal int Missing { get; private set; }
    internal int Skipped { get; private set; }
    internal bool Loop { get; private set; }
    internal bool Shuffle { get; private set; }
    internal bool HasQueue { get; private set; }

    // '?' is illegal in a Windows filename. It keeps unresolved catalog
    // references out of the local path namespace until the user relinks one.
    internal static string Label(string key) => key.StartsWith('?')
        ? key[(key.IndexOf('|') + 1)..] : Path.ChangeExtension(key, null);

    internal static async Task<string> Attach(SongPlayer player, string songs, string missing, string file, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (player.AvailableKey(file) != null) return file;
        int separator = missing.IndexOf('|');
        string? id = missing.StartsWith('?') && separator > 1 && KaraokeRequests.ValidId(missing[1..separator])
            ? missing[1..separator] : null;
        string copied = await Task.Run(() => KaraokeCopies.Import(songs, file, id, true, token), token);
        await player.RefreshPlaylistAsync(songs, changed: true);
        token.ThrowIfCancellationRequested();
        if (player.PositionOf(copied) < 0) throw new IOException("Recording not indexed.");
        return copied;
    }

    internal static JavaSongLists Read(string file, string songs, IReadOnlyList<string> files, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var input = File.OpenRead(file);
        if (input.Length > 2 * 1024 * 1024) throw new InvalidDataException();
        using var reader = new StreamReader(input, new UTF8Encoding(false, true));
        var draft = new JavaSongLists();
        var direct = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in files)
        {
            token.ThrowIfCancellationRequested();
            string name = Path.GetFileName(path);
            string key = Path.GetRelativePath(songs, path).Replace('\\', '/');
            if (Path.IsPathRooted(key) || key.StartsWith("../", StringComparison.Ordinal) || !File.Exists(path)) continue;
            if (key == name) direct[name] = key;
            if (!names.TryAdd(name, key)) names[name] = null;
            if (SongRequests.Describe(path).Id is { } id) ids.TryAdd(id, key);
        }
        foreach (var (id, name) in KaraokeRequests.IndexNames(songs, token))
            if (direct.TryGetValue(name, out var local)) ids.TryAdd(id, local);

        List<string>? target = null;
        int count = 0;
        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            if (line.Length == 0 || line[0] == '#') continue;
            if (++count > 10000) throw new InvalidDataException();
            if (line.Length > 4096) { draft.Skipped++; target = null; continue; }
            string[] row = line.Split('\t');
            if (row[0] == "list")
            {
                if (row.Length < 2 || string.IsNullOrWhiteSpace(row[1])) { draft.Skipped++; target = null; continue; }
                if (draft.Lists.Count >= 500) throw new InvalidDataException();
                var list = new SongList { Name = row[1] };
                draft.Lists.Add(list);
                target = list.Tracks;
                continue;
            }
            if (row[0] == "queue")
            {
                target = draft.Queue;
                draft.HasQueue = true;
                draft.Loop = row.ElementAtOrDefault(1) == "loop";
                draft.Shuffle = row.ElementAtOrDefault(2) == "random";
                continue;
            }
            if (target == null || row.Length < 2) { draft.Skipped++; continue; }
            string value = row[1];
            string? key;
            string missing;
            if (row[0] == "file" && value.Length <= 255 && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                Path.GetExtension(value).ToLowerInvariant() is ".mp3" or ".wav" or ".wma" or ".m4a")
            {
                key = direct.GetValueOrDefault(value) ?? names.GetValueOrDefault(value);
                missing = value;
            }
            else if (row[0] == "site" && row.Length >= 6 && KaraokeRequests.ValidId(value))
            {
                key = ids.GetValueOrDefault(value);
                string title = string.Concat(row[2].Where(c => !char.IsControl(c)).Take(160)).Trim();
                missing = $"?{value}|{(title.Length == 0 ? value : title)}";
            }
            else { draft.Skipped++; continue; }
            if (key == null) draft.Missing++;
            else if (target == draft.Queue) draft.AvailableQueue.Add(key);
            target.Add(key ?? missing);
        }
        if (draft.Lists.Count == 0 && draft.Queue.Count == 0) throw new InvalidDataException();
        return draft;
    }

    internal SongList? Apply(LocalPlaylists book, bool appendQueue)
    {
        SongList? selected = null;
        foreach (var list in Lists)
        {
            var added = book.Create(list.Name, list.Tracks);
            selected ??= added;
        }
        if (Queue.Count > 0)
        {
            var saved = book.Create("Imported queue", Queue);
            selected ??= saved;
            if (appendQueue)
                foreach (var key in AvailableQueue) book.Upcoming.AddLast(key);
        }
        return selected;
    }
}
