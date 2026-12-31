using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

public sealed class CookieChaseAction(FrameSet? arms, FrameSet? run, Point target, double scale) : MAction
{
    public Point Target { get; set; } = target;
    private double _hop, _near;
    private bool _running;
    public bool Reached => _near > .45;
    public override FrameSet? Frames => _running ? run : arms ?? run;
    public override bool HasNext(double dt) => !Reached;

    public ImagePair? Pose()
    {
        if (_running || arms == null) return null;
        int tick = (int)(_hop * 25);
        return arms.Named(tick < 6 ? $"beg_i{tick:00}" : $"beg_h{(tick - 6) % 16:00}");
    }

    public override void Tick(double dt, Mascot mascot, IGround ground)
    {
        Advance(dt);
        double dx = Target.X - mascot.Anchor.X;
        if (Math.Abs(dx) > 4) mascot.LookRight = dx > 0;
        double step = dt * mascot.Speed;
        int tick = (int)(_hop * 25);
        bool inHop = tick >= 6 && (tick - 6) % 16 != 0;
        _running = !inHop && Math.Abs(dx) > (_running ? 12 : 46) * scale;
        if (_running)
        {
            double distance = 215 * step;
            double x = Math.Clamp(mascot.Anchor.X + Math.Clamp(dx, -distance, distance), ground.WorkArea.Left, ground.WorkArea.Right);
            mascot.Anchor = new Point(x, mascot.Anchor.Y);
            _hop = 0;
        }
        else _hop += step;
        bool low = Math.Abs(dx) < 48 * scale && mascot.Anchor.Y - Target.Y < 118 * scale;
        _near = low && !_running && tick >= 6 && Elapsed >= 1.6 ? _near + dt : 0;
    }
}
