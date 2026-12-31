using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

/// <summary>One side of a meeting. The higher pet follows its partner down
/// after a fall. Both keep their original roles until interrupted or reunited.</summary>
internal sealed class PartnerAction : MAction
{
    private readonly IReadOnlyDictionary<string, FrameSet?> _frames;
    private readonly FrameSet? _run, _idle;
    private readonly bool _wait;
    private readonly double _speed;
    private MAction _step;
    private Point _goal;
    private bool _grounded, _waitForLanding;
    private double _waiting;
    private int _falls;
    private LedgeExit? _exit;
    private double? _launchY;
    internal bool HeadingToEdge => _exit.HasValue;
    internal void Shift(double dx)
    {
        if (_exit.HasValue && _step is MoveAction dash) dash.Shift(dx);
    }
    internal void ResetExit()
    {
        _exit = null;
        _step = new StayAction(_idle, 0);
    }
    public string? Offer { get; init; }
    public double OfferSeconds { get; init; }

    public PartnerAction(IReadOnlyDictionary<string, FrameSet?> frames, FrameSet? run, FrameSet? idle,
        Point goal, bool wait, double delay, double speed)
    {
        _frames = frames;
        _run = run;
        _idle = idle;
        _wait = wait;
        _goal = goal;
        _speed = speed;
        _step = new StayAction(idle, delay);
    }

    private double _preparing;
    public override FrameSet? Frames => _preparing > 0 ? _run?.CatchPose : _step.Frames;
    public double PhaseTime => _preparing > 0 ? _preparing : _step.Elapsed;
    internal bool InFlight => _step is PackFall;
    internal LandingRecovery? Recovery => _step as LandingRecovery;
    public bool Running => !HeadingToEdge && _step is MoveAction;
    public bool Settled => !HeadingToEdge && _step is MoveAction or StayAction;
    public override bool HasNext(double dt) => Time < 60 && _falls <= 6 &&
        _waiting < (Offer != null ? OfferSeconds : 20);
    public void Track(Point partner, bool grounded, bool waitForLanding = false)
    {
        _goal = partner;
        _grounded = grounded;
        _waitForLanding = waitForLanding;
        if (!HeadingToEdge && _step is MoveAction move) move.Retarget(partner.X);
    }

    private void Fall(Mascot pet, bool leaveLedge)
    {
        _exit = null;
        _falls++;
        _waiting = _preparing = 0;
        double direction = Math.Sign(_goal.X - pet.Anchor.X);
        // A full-width ledge, or a jump blocked by the ceiling, has no usable exit.
        if (leaveLedge) pet.Anchor = new Point(pet.Anchor.X, Math.Min(pet.WorkArea.Bottom, pet.Anchor.Y + 4));
        _step = new PackFall(_frames["fall"], direction * 60 / 25, 0);
    }

    private void FollowDown(Mascot pet)
    {
        // Do not repeat a jump that landed back on the same surface.
        bool blocked = _launchY.HasValue && Math.Abs(pet.Anchor.Y - _launchY.Value) <= 2;
        _launchY = null;
        if (blocked || pet.ExitToward(_goal.X) is not { } exit)
        {
            Fall(pet, true);
            return;
        }
        _exit = exit;
        _waiting = _preparing = 0;
        _step = new MoveAction(_frames["dash"], exit.X, 200) { UsePoseSpeed = true };
    }

    public override void Tick(double dt, Mascot pet, IGround ground)
    {
        Advance(dt);
        if (!InFlight && !ground.IsOnGround(pet.Anchor)) Fall(pet, false);
        if (InFlight)
        {
            _step.Tick(dt, pet, ground);
            if (!_step.HasNext(dt)) _step = new LandingRecovery(_frames["land"], _frames["stay"]);
            return;
        }
        if (_step is LandingRecovery or StayAction && _step.HasNext(dt))
        {
            _step.Tick(dt, pet, ground);
            return;
        }
        if (_exit is { } exit)
        {
            if (_grounded && _goal.Y <= pet.Anchor.Y + 4)
            {
                ResetExit();
            }
            else
            {
                _step.Tick(dt, pet, ground);
                if (_step is MoveAction { LostGround: true }) Fall(pet, false);
                else if (!_step.HasNext(dt))
                {
                    _falls++;
                    _launchY = pet.Anchor.Y;
                    _exit = null;
                    pet.LookRight = exit.Direction > 0;
                    _step = new PackFall(_frames["fall"], exit.Vx, exit.Vy);
                }
                return;
            }
        }
        if (_grounded && _goal.Y > pet.Anchor.Y + 4)
        {
            FollowDown(pet);
            return;
        }
        if (_wait || _waitForLanding && (!_grounded || _goal.Y < pet.Anchor.Y - 4))
        {
            _preparing = 0;
            if (_step is not StayAction) _step = new StayAction(_idle, 0);
            if (_goal.X != pet.Anchor.X) pet.LookRight = _goal.X > pet.Anchor.X;
            _waiting += dt;
            _step.Tick(dt, pet, ground);
            return;
        }
        _waiting = 0;
        if (_step is not MoveAction) _step = new MoveAction(_run, _goal.X, _speed) { UsePoseSpeed = true };
        if (_step.HasNext(dt)) _step.Tick(dt, pet, ground);
        _preparing = _run?.CatchPose != null && Math.Abs(_goal.X - pet.Anchor.X) < .01 ? _preparing + dt : 0;
        if (_step is MoveAction { LostGround: true }) Fall(pet, false);
    }
}
