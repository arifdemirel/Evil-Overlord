using System.Windows;

namespace NeuroPet.Core;

// Monotonic millisecond clocks. Only the matched category is retained.
public sealed class TopicChanges
{
    private readonly Dictionary<string, long> _told = new();
    private string? _seen, _settled;
    private long _since, _lastTalk = -40000;
    private int _comments;

    public void Reset()
    {
        _seen = _settled = null;
        _comments = 0;
        _told.Clear();
        _lastTalk = -40000;
    }

    public bool Observe(string? topic, long now, bool enabled, bool talking)
    {
        if (topic == null) { _seen = null; return false; }
        if (topic != _seen) { _seen = topic; _since = now; return false; }
        if (topic == _settled || now - _since < 3500) return false;
        bool first = _settled == null;
        bool ready = !first && enabled && now - _lastTalk >= 40000 &&
            (!_told.TryGetValue(topic, out var last) || now - last >= 900000);
        if (ready && talking && now - _since < 12000) return false;
        _settled = topic;
        _comments = 0;
        if (first || ready) _told[topic] = now;
        if (!ready || talking) return false;
        _lastTalk = now;
        return true;
    }

    public double Chance(int percent) => Math.Clamp(percent, 0, 100) / 100d * Math.Max(.3, Math.Pow(.88, _comments));
    public void Commented() => _comments++;
}

// Opening chat takes focus. Keep only a recognized category briefly so an explicit
// question can still refer to the window that was active before chat.
public sealed class RecentWindowTopic
{
    private string? _category;
    private long _expires;
    public void Clear() => _category = null;
    public void Observe(string? category, bool ownWindow, long now)
    {
        if (ownWindow) return;
        _category = category;
        _expires = now + 30000;
    }
    public string? Read(long now)
    {
        if (now >= _expires) Clear();
        return _category;
    }
}

public sealed class HoverReaction
{
    private Point? _last;
    private long? _since;
    private long _ready;
    private bool _done;

    public bool Notice(Point cursor, bool over, bool canSpeak, long now)
    {
        if (_last is not Point old || Math.Abs(cursor.X - old.X) + Math.Abs(cursor.Y - old.Y) > 3)
        {
            _done = false;
            _since = null;
        }
        _last = cursor;
        if (!over) { _since = null; return false; }
        _since ??= now;
        if (_done || now < _ready || now - _since < 3000 || !canSpeak) return false;
        _done = true;
        _ready = now + 90000;
        return true;
    }
}
