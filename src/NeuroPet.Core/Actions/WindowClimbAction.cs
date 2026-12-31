using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// Approach the underside, cross it, climb a side and settle on the top edge.
public sealed class WindowClimbAction(IReadOnlyDictionary<string, FrameSet?> frames, Point start, Rect window) : MAction
{
    private readonly bool _exitRight = start.X <= window.Left + window.Width / 2;
    private readonly Point? _catch;
    private readonly bool _sideJump;
    private readonly double _hold = .36;
    private double? _crossing;
    private double? _wallStop;
    private readonly double _standSeconds = .6;
    private readonly double _inset = 45;
    private double _phaseTime;
    private bool _down;
    public double PhaseTime => _phaseTime;
    public Rect Window => window;
    public string Phase { get; private set; } = "jump";
    public override FrameSet? Frames
    {
        get
        {
            var set = frames.GetValueOrDefault(Phase is "done" or "stand" ? "stay" : Phase);
            return Phase == "wall" && _down ? set?.Descending ?? set : set;
        }
    }
    public override bool HasNext(double dt) => Phase != "done";

    private void Enter(string phase) { _phaseTime = 0; Phase = phase; }

    internal static string? JumpBehavior(Point anchor, Rect window, bool onFloor)
    {
        if (anchor.X >= window.Left && anchor.X < window.Right)
            return onFloor && anchor.Y > window.Bottom ? "JumpFromBottomOfIE" : null;
        if (Math.Abs(window.Bottom - anchor.Y) >= window.Height / 4) return null;
        return anchor.X < window.Left ? "JumpOnIELeftWall" :
            anchor.X > window.Right ? "JumpOnIERightWall" : null;
    }

    // Automatic entry follows the pack's jump targets. A manual climb still
    // takes the full, uninterrupted route across the underside.
    internal WindowClimbAction(IReadOnlyDictionary<string, FrameSet?> frames, Point start, Rect window,
        string entry, BehaviorWeights weights, Random random) : this(frames, start, window)
    {
        _hold = weights.Level.StayTicks(random.Next(100, 200)) / 25d;
        _sideJump = entry != "JumpFromBottomOfIE";
        if (_sideJump)
        {
            _exitRight = entry == "JumpOnIERightWall";
            _catch = new Point(_exitRight ? window.Right : window.Left,
                window.Bottom - random.NextDouble() * window.Height / 4);
        }
        else
        {
            _catch = new Point((3 * start.X + window.Left + random.NextDouble() * window.Width) / 4, window.Bottom);
            string? next = weights.Choose(entry, ["ClimbIEBottom", "GrabIEBottomLeftWall", "GrabIEBottomRightWall"], random);
            if (next == "ClimbIEBottom")
            {
                _crossing = window.Left + random.NextDouble() * window.Width;
                next = weights.Choose(next, ["GrabIEBottomLeftWall", "GrabIEBottomRightWall"], random);
            }
            _exitRight = next == "GrabIEBottomRightWall";
        }
        if (window.Height > 128 && weights.Choose(null, ["HoldOntoIEWall", "ClimbIEWall"], random) == "HoldOntoIEWall")
            _wallStop = window.Top + 64 + random.NextDouble() * (window.Height - 128);
        _standSeconds = weights.Level.StayTicks(random.Next(10, 20)) / 25d;
        _inset = random.NextDouble() * 100;
    }

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        double step = dt * mascot.Speed;
        _phaseTime += step;
        double Travel(double fallback) => Frames is { } set
            ? set.Travel(_phaseTime, fallback) - set.Travel(_phaseTime - step, fallback) : step * fallback;
        double side = _exitRight ? window.Right : window.Left;
        Point target = _catch ?? new Point(_exitRight ? window.Left + 15 : window.Right - 15, window.Bottom);
        double y = mascot.Anchor.Y, x = mascot.Anchor.X;
        mascot.LookRight = _exitRight;
        switch (Phase)
        {
            case "jump":
                double t = Math.Min(1, _phaseTime / .7);
                mascot.LookRight = target.X >= start.X;
                x = start.X + (target.X - start.X) * t;
                y = start.Y + (target.Y - start.Y) * t - Math.Sin(t * Math.PI) * 60;
                if (t >= 1) { x = target.X; y = target.Y; Enter(_sideJump ? "grabWall" : "grabCeiling"); }
                break;
            case "grabCeiling":
                if (_phaseTime >= _hold) Enter("ceiling");
                break;
            case "ceiling":
                double destination = _crossing ?? side;
                mascot.LookRight = destination >= x;
                double crawl = Travel(130);
                x += Math.Clamp(destination - x, -crawl, crawl);
                if (Math.Abs(x - destination) < 1)
                {
                    x = destination;
                    if (_crossing.HasValue) { _crossing = null; Enter("ceiling"); }
                    else Enter("grabWall");
                }
                break;
            case "grabWall":
                mascot.LookRight = !_exitRight;
                if (_phaseTime >= (_sideJump ? _hold : .36)) Enter("wall");
                break;
            case "wall":
                mascot.LookRight = !_exitRight;
                double stop = _wallStop ?? window.Top + Math.Min(64, window.Height / 2);
                _down = stop > y;
                double climb = Travel(145);
                y += Math.Clamp(stop - y, -climb, climb);
                if (Math.Abs(y - stop) < .01)
                {
                    y = stop;
                    if (_wallStop.HasValue) { _wallStop = null; _down = false; Enter("wall"); }
                    else
                    {
                        y = window.Top;
                        x = side + (_exitRight ? -4 : 4);
                        Enter(mascot.CharacterName == "Tuteling" ? "stand" : "sit");
                    }
                }
                break;
            case "sit":
                mascot.LookRight = !_exitRight;
                if (_phaseTime >= .2) Enter("stand");
                break;
            case "stand":
                mascot.LookRight = !_exitRight;
                if (_phaseTime >= _standSeconds) Enter("walk");
                break;
            case "walk":
                mascot.LookRight = !_exitRight;
                double inside = Math.Clamp(_inset, 4, Math.Max(4, window.Width - 4));
                double goal = side + (_exitRight ? -inside : inside);
                var walk = frames.GetValueOrDefault("walk");
                double stride = walk == null ? 50 * step :
                    walk.Travel(_phaseTime, 50) - walk.Travel(_phaseTime - step, 50);
                x += Math.Clamp(goal - x, -stride, stride);
                if (Math.Abs(goal - x) < .01) { x = goal; Enter("done"); }
                break;
        }
        Rect area = ground.WorkArea;
        mascot.Anchor = new Point(Math.Clamp(x, area.Left, area.Right), Math.Clamp(y, area.Top, area.Bottom));
    }
}
