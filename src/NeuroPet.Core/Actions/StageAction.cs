using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// Shared approach for photographs, matches and performances. Only singers
// need to pick up the microphone after reaching their spot.
public sealed class StageAction : MAction
{
    private readonly IReadOnlyDictionary<string, FrameSet?> _frames;
    private double _legTime, _vertical;
    private string _phase;
    private readonly bool _photo;
    private readonly FrameSet? _role;
    private readonly double _scale;
    private int _steps, _picture;
    public ImagePair? ApproachPicture => _phase == "approach" ? _role?.Frames[_picture] : null;
    public Point Goal { get; private set; }
    public bool Ready => _phase == "sing";
    private double _pickup;
    // Each singer can join at a different time, even on the same shared score.
    internal bool Joined;
    internal bool PickingUp => !_photo && Ready && _pickup < .48 && _frames["sing"] != null;
    internal bool HasMicrophone => !_photo && Ready && _pickup >= .24;
    internal ImagePair? MicrophonePose => !_photo && Ready && _frames["sing"] is { } set
        ? set.Named(PickingUp ? $"sing_i{Math.Min(11, (int)(_pickup * 25)):00}" : "sing_a00_0")
        : null;
    public double LegTime => _legTime;
    public override FrameSet? Frames => _phase == "approach" && _role != null ? _role :
        _frames[Ready && _photo ? "stay" : _phase] ?? _frames["stay"];
    public override bool HasNext(double dt) => true;

    internal StageAction(IReadOnlyDictionary<string, FrameSet?> frames, Point start, Point goal, bool photo = false,
        double scale = 1, FrameSet? role = null)
    {
        _photo = photo;
        _scale = scale;
        var routine = role ?? frames.GetValueOrDefault("photoRole");
        if (photo && routine?.Role != null) _role = routine;
        _frames = frames;
        Goal = goal;
        _phase = goal.Y - start.Y > 2 ? "fall" : Math.Abs(goal.X - start.X) > (photo ? 1 : 14) ? "approach" : "sing";
        if (Ready) Goal = start;
    }

    private void Enter(string phase)
    {
        _phase = phase;
        _legTime = 0;
        _pickup = 0;
        Joined = false;
    }

    private double Approach(double x, Mascot pet, FrameSet.RoleMotion motion, int ticks)
    {
        // A role consumes one XML pose per 40 ms. The turtle takes three
        // steps per tick until the last eight pixels of its approach.
        double distance = Math.Abs(Goal.X - x);
        for (int tick = 0; tick < ticks && distance > 3; tick++)
        {
            int hurry = pet.CharacterName == "Tuteling" && distance > 8 ? 3 : 1;
            bool run = distance > 150 && motion.Run > 0;
            for (int i = 0; i < hurry; i++)
            {
                _picture = run ? motion.Walk + _steps % motion.Run : _steps % motion.Walk;
                _steps++;
                distance -= motion.Speeds[_picture] * _scale;
            }
        }
        return distance <= 3 ? Goal.X : Goal.X - Math.Sign(Goal.X - x) * distance;
    }

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        var area = ground.WorkArea;
        var current = mascot.Anchor;
        if (!area.Contains(Goal) || Goal.Y < area.Bottom - 2 && !ground.IsOnGround(Goal))
        {
            Goal = new Point(Math.Clamp(Goal.X, area.Left, area.Right), area.Bottom);
            _vertical = 0;
            Enter("fall");
        }
        double step = dt * mascot.Speed;
        int previousTick = (int)(_legTime * 25);
        _legTime += step;
        if (Ready) { _pickup += dt; return; }
        double dx = Goal.X - current.X;
        if (Math.Abs(dx) > 1) mascot.LookRight = dx > 0;
        double x = current.X + Math.Clamp(dx, -step * 230, step * 230);
        double y = current.Y;
        switch (_phase)
        {
            case "fall":
                if (_role != null) x = current.X;
                _vertical = Math.Min(1100, _vertical + 1750 * step);
                y = Math.Min(Goal.Y, y + _vertical * step);
                if (y >= Goal.Y) Enter("land");
                break;
            case "land":
                x = current.X;
                if (_legTime >= .24) Enter(Math.Abs(dx) > 1 ? "approach" : "sing");
                break;
            case "approach":
                if (_role?.Role is { } motion) x = Approach(current.X, mascot, motion, (int)(_legTime * 25) - previousTick);
                if (Math.Abs(x - Goal.X) < 1 || (!_photo && _legTime > 6))
                {
                    Goal = new Point(x, y);
                    Enter("sing");
                }
                break;
        }
        mascot.Anchor = new Point(Math.Clamp(x, area.Left, area.Right), Math.Clamp(y, area.Top, area.Bottom));
    }
}
