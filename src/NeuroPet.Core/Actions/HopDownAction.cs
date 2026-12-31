using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

internal sealed class HopDownAction(Point from, Point goal, double scale, FrameSet air, FrameSet crouch) : MAction
{
    private int Step => Math.Min(25, (int)(Time * 25));
    public override FrameSet Frames => Step < 20 ? air : crouch;
    public ImagePair Picture => Step < 20
        ? air.Named($"ride_f{Step * 24 / 20:00}") ?? air.Frames[0]
        : crouch.Named($"ride_j{25 - Step:00}") ?? crouch.Frames[0];
    public override bool HasNext(double dt) => Time < 1.04;

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        double t = Math.Min(1, Time / .8);
        var area = ground.WorkArea;
        mascot.LookRight = goal.X > from.X;
        mascot.Anchor = new Point(Math.Clamp(from.X + (goal.X - from.X) * t, area.Left, area.Right),
            Math.Clamp(from.Y + (goal.Y - from.Y) * t * t - 136 * scale * t * (1 - t), area.Top, area.Bottom));
    }
}
