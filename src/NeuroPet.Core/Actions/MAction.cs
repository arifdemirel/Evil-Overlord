// Action contract, ported from original action/Action.java + ActionBase.java:
// an action ticks until it has no next frame, then the mascot picks another.
using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

public interface IGround
{
    Rect WorkArea { get; }
    bool IsOnGround(Point anchor);
    double FloorY(double x);
}

public abstract class MAction
{
    public double Elapsed => Time;
    protected double Time { get; private set; }
    public abstract FrameSet? Frames { get; }
    public abstract bool HasNext(double dt);
    public abstract void Tick(double dt, Mascot mascot, IGround ground);
    public void Start() => Time = 0;
    protected void Advance(double dt) => Time += dt;
}
