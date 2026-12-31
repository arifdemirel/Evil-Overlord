using System.Windows;

namespace NeuroPet.Core;

/// <summary>Short horizontal pushes on Tuteling's shell. Coordinates are unscaled sprite pixels.</summary>
public sealed class ShellFlick(Point origin, Rect body, long started)
{
    private readonly Queue<(long At, Point Position)> _way = new([(started, origin)]);
    private long _lastTime = started;
    private Point _last = origin;
    private readonly double _pressX = origin.X;
    private int _side;
    private bool _turned;

    public double Push(Point p, long now, bool released)
    {
        if (now - _lastTime >= 6)
        {
            double dx = p.X - _last.X;
            if (Math.Abs(dx) > 3)
            {
                _turned |= _side != 0 && Math.Sign(dx) != _side;
                _side = Math.Sign(dx);
            }
            _way.Enqueue((now, p));
            _lastTime = now;
            _last = p;
            while (_way.Count > 2 && now - _way.Peek().At > 130) _way.Dequeue();
        }
        var first = _way.Peek();
        long ms = _lastTime - first.At;
        if (ms is < 12 or > 260 || now - _lastTime > 130 || Math.Abs(_last.X - _pressX) < 24) return 0;
        var speed = (_last - first.Position) * (1000d / ms);
        if (Math.Abs(speed.X) < 620 || Math.Abs(speed.X) < (speed.Y < 0 ? 2.6 : 1.8) * Math.Abs(speed.Y)) return 0;
        if (HeadStroke.Outside(body, _last) < (_turned ? 48 : released ? 0 : 10)) return 0;
        return speed.X * .55 / 25;
    }
}
