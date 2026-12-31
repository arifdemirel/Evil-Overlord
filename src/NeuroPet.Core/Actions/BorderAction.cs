using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// Each leg has its own clip and clock. Dragging or choosing a new action cancels the whole route.
public sealed class BorderAction : MAction
{
    private readonly IReadOnlyDictionary<string, FrameSet?> _frames;
    private readonly bool _right;
    private readonly bool _halfway;
    private readonly bool _traverse;
    private double _hold = .55;
    private readonly Func<bool, string?>? _next;
    private readonly Random? _random;
    private readonly bool _walk;
    private double _target;
    private bool _reachCeiling;
    private readonly Point _start;
    private readonly double _heightFraction;
    private double _elapsed;
    public string Phase { get; private set; }
    public double PhaseTime => _elapsed;
    private bool _down;
    public override FrameSet? Frames
    {
        get
        {
            var set = _frames.GetValueOrDefault(_walk && Phase == "approach" ? "walk" : Phase);
            return _down && Phase == "wall" ? set?.Descending ?? set : set;
        }
    }
    public override bool HasNext(double dt) => Phase != "fall";

    public BorderAction(IReadOnlyDictionary<string, FrameSet?> frames, bool right, bool halfway, bool traverse, bool atWall)
    {
        _frames = frames;
        _right = right;
        _halfway = halfway;
        _traverse = traverse;
        Phase = atWall ? "grabWall" : "approach";
    }

    internal BorderAction(IReadOnlyDictionary<string, FrameSet?> frames, bool right, string entry,
        Point start, Random random, Func<bool, string?> next) : this(frames, right, false, start, random)
    {
        _next = next;
        _random = random;
        _walk = entry.StartsWith("GrabWorkArea");
        if (!entry.StartsWith("JumpFrom")) Phase = "approach";
    }

    // The automatic route can change direction or end after any leg.
    private void ContinueRoute(bool ceiling, Rect area, Mascot mascot)
    {
        string? choice = _next!(ceiling);
        if (choice is "HoldOntoCeiling" or "HoldOntoWall")
        {
            int ticks = _random!.Next(500, 1500);
            _hold = mascot.Level.StayTicks(mascot.UseOriginalDurations ? ticks : ticks / 10) / 25d;
            Enter(ceiling ? "grabCeiling" : "grabWall");
        }
        else if (choice == "ClimbAlongCeiling")
        {
            _target = area.Left + Math.Min(64, area.Width / 2) + Math.Max(0, area.Width - 128) * _random!.NextDouble();
            Enter("ceiling");
        }
        else if (choice is "ClimbAlongWall" or "ClimbHalfwayAlongWall")
        {
            _reachCeiling = choice == "ClimbAlongWall";
            _target = area.Top + Math.Min(64, area.Height / 2);
            if (!_reachCeiling) _target += Math.Max(0, area.Height - 128) * _random!.NextDouble();
            _down = _target > mascot.Anchor.Y;
            Enter("wall");
        }
        else Enter("fall");
    }

    internal static bool CanJump(Point anchor, Rect area, bool right)
    {
        if (Math.Abs(area.Bottom - anchor.Y) >= area.Height / 4) return false;
        return right ? anchor.X < area.Right && anchor.X >= area.Right - 400 :
            anchor.X > area.Left && anchor.X < area.Left + 400;
    }

    internal BorderAction(IReadOnlyDictionary<string, FrameSet?> frames, bool right, bool halfway,
        Point start, Random random) : this(frames, right, halfway, !halfway, false)
    {
        Phase = "jump";
        _start = start;
        _heightFraction = random.NextDouble() / 4;
        _hold = (100 + random.NextDouble() * 100) / 25;
    }

    private void Enter(string phase)
    {
        Phase = phase;
        _elapsed = 0;
    }

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        double step = dt * mascot.Speed;
        _elapsed += step;
        double Travel(double fallback) => Frames is { } set
            ? set.Travel(_elapsed, fallback) - set.Travel(_elapsed - step, fallback) : step * fallback;
        Rect area = ground.WorkArea;
        double wall = _right ? area.Right : area.Left;
        double x = mascot.Anchor.X, y = mascot.Anchor.Y;
        double top = area.Top + (_halfway ? area.Height / 2 : 0);
        mascot.LookRight = Phase is "ceiling" or "grabCeiling" ? !_right : _right;
        switch (Phase)
        {
            case "jump":
                double t = Math.Min(1, _elapsed / .7);
                x = _start.X + (wall - _start.X) * t;
                y = _start.Y + (area.Bottom - area.Height * _heightFraction - _start.Y) * t - Math.Sin(t * Math.PI) * 60;
                if (t >= 1) { x = wall; Enter("grabWall"); }
                break;
            case "approach":
                double stride = Travel(_walk ? 100 : 240);
                x += Math.Clamp(wall - x, -stride, stride);
                if (Math.Abs(x - wall) < 1)
                {
                    x = wall;
                    _target = area.Bottom - Math.Min(64, area.Height / 2);
                    Enter(_next == null ? "grabWall" : "wall");
                }
                break;
            case "grabWall":
                x = wall;
                if (_elapsed >= _hold)
                {
                    if (_next != null) ContinueRoute(false, area, mascot);
                    else Enter("wall");
                }
                break;
            case "wall":
                x = wall;
                if (_next != null)
                {
                    double climb = Travel(145);
                    y += Math.Clamp(_target - y, -climb, climb);
                    if (Math.Abs(y - _target) < 1)
                    {
                        if (!_reachCeiling) ContinueRoute(false, area, mascot);
                        else
                        {
                            y = area.Top;
                            double inset = _random!.NextDouble() * Math.Min(100, area.Width / 2);
                            _target = _right ? area.Right - inset : area.Left + inset;
                            Enter("ceiling");
                        }
                    }
                    break;
                }
                y = Math.Max(top, y - Travel(145));
                if (y <= top) Enter(_traverse && !_halfway ? "grabCeiling" : "fall");
                break;
            case "grabCeiling":
                y = area.Top;
                if (_next != null)
                {
                    if (_elapsed >= _hold) ContinueRoute(true, area, mascot);
                }
                else if (_elapsed >= 0.6) Enter("ceiling");
                break;
            case "ceiling":
                y = area.Top;
                if (_next != null)
                {
                    mascot.LookRight = _target > x;
                    double crawl = Travel(125);
                    x += Math.Clamp(_target - x, -crawl, crawl);
                    if (Math.Abs(x - _target) < 1) ContinueRoute(true, area, mascot);
                    break;
                }
                x += (_right ? -1 : 1) * Travel(125);
                if (_right ? x <= area.Left : x >= area.Right) Enter("fall");
                break;
        }
        mascot.Anchor = new Point(Math.Clamp(x, area.Left, area.Right), Math.Clamp(y, area.Top, area.Bottom));
    }
}
