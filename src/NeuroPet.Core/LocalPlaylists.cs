using System.IO;
using System.Text.Json.Serialization;

namespace NeuroPet.Core;

public sealed class SongList
{
    public string Name { get; set; } = "";
    public List<string> Tracks { get; set; } = [];
    public override string ToString() => Name;

    public bool Add(string key)
    {
        if (Tracks.Contains(key, StringComparer.OrdinalIgnoreCase)) return false;
        Tracks.Add(key);
        return true;
    }

    public bool Move(int index, int delta)
    {
        int to = index + delta;
        if ((uint)index >= Tracks.Count || (uint)to >= Tracks.Count) return false;
        (Tracks[to], Tracks[index]) = (Tracks[index], Tracks[to]);
        return true;
    }
}

// Persist library-relative identifiers only. Resolution always goes through
// SongPlayer's index, so a stale entry never opens an arbitrary file or URL.
public sealed class LocalPlaylists
{
    public List<SongList> Lists { get; set; } = [];
    public LinkedList<string> Upcoming { get; set; } = new();
    public string Source { get; set; } = "";
    private readonly List<string> _played = [];
    [JsonIgnore] public bool InRound => _played.Count != 0;

    public SongList? Find(string name) =>
        Lists.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    private static string Clean(string name)
    {
        string text = string.Concat(name.Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        return text.Length <= 40 ? text : text[..(char.IsHighSurrogate(text[39]) ? 39 : 40)].TrimEnd();
    }

    public SongList? Create(string name, IEnumerable<string> tracks)
    {
        string stem = Clean(name);
        if (stem.Length == 0) return null;
        string candidate = stem;
        for (int n = 2; Find(candidate) != null; n++) candidate = $"{stem} {n}";
        var list = new SongList { Name = candidate, Tracks = tracks.ToList() };
        Lists.Add(list);
        return list;
    }

    public bool Rename(SongList list, string name)
    {
        string next = Clean(name);
        if (next.Length == 0 || !Lists.Contains(list) || Find(next) is { } other && other != list) return false;
        if (Find(Source) == list) Source = next;
        list.Name = next;
        return true;
    }

    public void Delete(SongList list)
    {
        if (Find(Source) == list) Source = "";
        Lists.Remove(list);
    }

    public void Normalize()
    {
        Lists ??= [];
        Upcoming ??= new();
        Source ??= "";
        Lists.RemoveAll(p => p == null || string.IsNullOrWhiteSpace(p.Name));
        foreach (var list in Lists)
        {
            list.Tracks ??= [];
            list.Tracks.RemoveAll(string.IsNullOrWhiteSpace);
        }
        if (Upcoming.Any(string.IsNullOrWhiteSpace)) Upcoming = new(Upcoming.Where(t => !string.IsNullOrWhiteSpace(t)));
    }

    public void Clear()
    {
        Upcoming.Clear();
        EndRound();
    }

    public void EndRound() => _played.Clear();

    public void Mix(Random random)
    {
        string[] order = Upcoming.ToArray();
        random.Shuffle(order);
        var cursor = Upcoming.First;
        foreach (var key in order) { cursor!.Value = key; cursor = cursor.Next; }
    }

    // The queue can change while a menu is open. Predicates use node identity
    // so that a stale selection cannot start or consume a different entry.
    public int Take(SongPlayer player, LinkedListNode<string> entry)
    {
        if (entry.List != Upcoming) return -1;
        int index = player.Resolve(entry.Value);
        if (index < 0 || !File.Exists(player.Playlist[index])) return -1;
        Upcoming.Remove(entry);
        _played.Add(entry.Value);
        return index;
    }

    public int Next(SongPlayer player, bool shuffle, bool repeatAll, Random random)
    {
        if (Upcoming.Count == 0 && repeatAll && InRound)
        {
            foreach (var key in _played) Upcoming.AddLast(key);
            _played.Clear();
        }
        while (Upcoming.First is { } entry)
        {
            if (shuffle)
                for (int i = random.Next(Upcoming.Count); i > 0; i--) entry = entry.Next!;
            int index = Take(player, entry);
            if (index >= 0) return index;
            Upcoming.Remove(entry);
        }
        EndRound();
        return -1;
    }
}
