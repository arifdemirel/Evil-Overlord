using System.IO;

namespace NeuroPet.Core;

public sealed class OccasionalSongs
{
    private readonly Queue<string> _recent = new();
    private long _next;
    private int _interval;
    public bool Due(long now, int minutes, bool playing, bool available, Random random)
    {
        if (minutes <= 0) { _next = 0; _interval = 0; return false; }
        long Delay(double from, double to) => (long)(Math.Clamp(minutes,1,240) * 60000 * (from + random.NextDouble() * (to - from)));
        if (minutes != _interval)
        {
            _interval = minutes;
            _next = now + Delay(.4, 1);
        }
        if (playing) _next = Math.Max(_next, now + Delay(.5, 1));
        if (!available || now < _next) return false;
        _next = now + Delay(.7, 1.3);
        return true;
    }

    public int Pick(IReadOnlyList<string> paths, IEnumerable<string>? favourites, Random random, IReadOnlySet<string>? allowed = null)
    {
        var names = favourites?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pool = Enumerable.Range(0, paths.Count).Where(i =>
            (allowed == null || allowed.Contains(paths[i])) &&
            (names == null || names.Contains(Path.GetFileNameWithoutExtension(paths[i])))).ToList();
        if (pool.Count == 0) return -1;
        foreach (var recent in _recent.Reverse())
        {
            if (pool.Count <= 1) break;
            pool.RemoveAll(i => paths[i] == recent);
        }
        int pick = pool[random.Next(pool.Count)];
        _recent.Enqueue(paths[pick]);
        if (_recent.Count > 8) _recent.Dequeue();
        return pick;
    }
}
