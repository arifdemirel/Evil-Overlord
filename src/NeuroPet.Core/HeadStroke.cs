using System.Windows;

namespace NeuroPet.Core;

// The original Petting controller samples at 25 Hz. Pointer events can arrive
// much faster or stop altogether while a hand is held still.
public sealed class HeadStroke
{
    public const int LingerMs = 900;
    private readonly Point _origin;
    private readonly Rect _picture;
    private readonly double _phase;
    private readonly long _catchAt;
    private long _sample, _farSince;
    private int _away, _far, _still, _steps;
    private double _speed, _lean, _push, _press;
    private double _heartDue = .6;
    private Point? _last;
    private Rect _shell;
    public bool Down { get; private set; } = true;
    public bool Pulled { get; private set; }
    public void Release() => Down = false;

    // Called once per hand sample. Faster strokes produce hearts more often.
    public bool EmitHeart(Random random)
    {
        if (!Down || Pulled) return false;
        _heartDue -= .028 + .10 * _speed;
        if (_heartDue > 0) return false;
        _heartDue = .8 + .4 * random.NextDouble();
        return true;
    }

    public HeadStroke(Point origin, Rect picture, Rect shell, long started, bool peeking = false, double? screenX = null)
    {
        _origin = origin;
        _picture = picture;
        _phase = Math.Truncate(screenX ?? origin.X) % 7;
        _shell = shell;
        _sample = started;
        _catchAt = peeking ? started + 180 : long.MaxValue;
    }

    // Java scales the sprite bounds once. Gesture thresholds stay in desktop pixels.
    public static Rect ScaledBounds(Rect bounds, double scale) => bounds.IsEmpty ? Rect.Empty :
        new((int)(bounds.X * scale), (int)(bounds.Y * scale), (int)(bounds.Width * scale), (int)(bounds.Height * scale));

    public static bool Hit(Rect head, Point point, bool repeat, bool turtle)
    {
        if (head.IsEmpty) return false;
        if (repeat && !turtle) head.Inflate(12, 12);
        return point.X >= head.Left && point.X < head.Right && point.Y >= head.Top && point.Y < head.Bottom;
    }

    // Positions are in desktop units, increasing to the right even on mirrored sprites.
    // 'pointer' stays relative to the original picture. 'local' follows the current one.
    public void Sample(long now, Point pointer, Point local, Rect current, Rect head, Rect currentShell)
    {
        if (!Down || Pulled || now - _sample < 40) return;
        _sample = now;
        if (!currentShell.IsEmpty) _shell = currentShell;
        bool small = !_shell.IsEmpty;
        double distance = Math.Min((pointer - _origin).Length, Math.Min(
            Outside(small ? _shell : _picture, pointer), Outside(small ? _shell : current, local)));
        _away = distance > (small ? 12 : 28) ? _away + 1 : 0;
        _far = distance > (small ? 34 : 80) ? _far + 1 : 0;
        if (_far == 1) _farSince = now;
        Pulled = _away >= (small ? 4 : 9) || (_far >= 2 && now - _farSince >= 60) ||
            now >= _catchAt;

        _steps++;
        if (head.IsEmpty)
        {
            _speed *= .85;
            Spring(0, 0);
            return;
        }
        double motion = _last == null ? 0 : (pointer - _last.Value).Length;
        _last = pointer;
        _speed += (Math.Min(1, motion / 14) - _speed) * .25;
        _still = motion < 1.5 ? _still + 1 : 0;
        double target = Math.Clamp((local.X - head.Left - head.Width / 2) /
            Math.Max(20, head.Width * .3), -1, 1);
        double pressure = .6 + 1.4 * _speed;
        if (_still > 12)
        {
            target = target * .45 + .55 * Math.Sin((_steps + _phase) * .21);
            pressure = .75 + .75 * Math.Sin(_steps * .42);
        }
        Spring(target, pressure);
    }

    internal static double Outside(Rect rect, Point p) =>
        (p - new Point(Math.Clamp(p.X, rect.Left, rect.Right), Math.Clamp(p.Y, rect.Top, rect.Bottom))).Length;

    internal void Relax() => Spring(0, 0);
    private void Spring(double target, double pressure)
    {
        _push += (target - _lean) * .30 - _push * .45;
        _lean += _push;
        _press += (pressure - _press) * .35;
    }

    public int Pose(bool mirrored)
    {
        int lean = (int)Math.Floor(Math.Clamp(_lean, -1, 1) * 4 + .5);
        int pressure = (int)Math.Floor(Math.Clamp(_press, 0, 2) + .5);
        return 3 * (4 + (mirrored ? -lean : lean)) + pressure;
    }
}
