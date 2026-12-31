using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

/// <summary>Keep an explicit run-to-user or snack goal through a limited
/// number of falls. Replacing this action cancels the errand naturally.</summary>
public sealed class ErrandAction(FrameSet? run, FrameSet? fall, FrameSet? land,
    double goal, bool snack = false) : MAction
{
    private MAction _step = new MoveAction(run, goal, 185);
    private bool _done;
    public double Goal => goal;
    public bool Snack => snack;
    public int Falls { get; private set; }
    public string Phase => _step is FallAction ? "fall" : _step is PerformAction ? "land" : "run";
    public double PhaseTime => _step.Elapsed;
    public override FrameSet? Frames => _step.Frames;
    public override bool HasNext(double dt) => !_done && Falls <= 6 && Time < 60;

    private void BeginFall(Mascot mascot)
    {
        if (++Falls > 6) { _done = true; return; }
        _step = new FallAction(fall, Math.Sign(goal - mascot.Anchor.X) * 60);
    }

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        if (!HasNext(dt)) return;
        Advance(dt);
        if (_step is MoveAction && !ground.IsOnGround(mascot.Anchor)) BeginFall(mascot);
        if (_done) return;
        if (_step.HasNext(dt)) _step.Tick(dt, mascot, ground);
        if (_step is MoveAction { LostGround: true }) BeginFall(mascot);
        else if (!_step.HasNext(dt))
        {
            if (_step is FallAction) _step = new PerformAction(land, .48);
            else if (_step is PerformAction) _step = new MoveAction(run, goal, 185);
            else _done = true;
        }
        if (_step is MoveAction && ground.IsOnGround(mascot.Anchor) && Math.Abs(goal - mascot.Anchor.X) <= .5)
            _done = true;
    }
}