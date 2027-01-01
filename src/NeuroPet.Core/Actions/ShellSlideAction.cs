using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// Velocities in the original Slide action are measured in pixels per 40 ms step.
// Keep collisions, drag and the spin phase independent of the dispatcher rate.
internal sealed class ShellSlideAction(FrameSet frames, double push, double scale,
    Func<double, double, double>? contact) : MAction
{
    private double _carry, _turn;
    private double? _position;
    private int _bump = -1;
    internal double Velocity { get; private set; } = Math.CopySign(Math.Clamp(Math.Abs(push) / scale, 9, 30) * scale, push);
    internal int Pose { get; private set; }
    internal bool Rested { get; private set; }
    public override FrameSet Frames => frames;
    public override bool HasNext(double dt) => !Rested;

    public override void Tick(double dt, Mascot pet, IGround ground)
    {
        Advance(dt);
        _carry += dt * pet.Speed;
        while (_carry >= .04 - 1e-9 && !Rested)
        {
            _carry -= .04;
            if (!ground.IsOnGround(pet.Anchor)) { pet.ReleaseDrag(Velocity * 25); return; }
            var area = ground.WorkArea;
            double margin = Math.Min(32 * scale, area.Width / 2);
            // Preserve subpixel travel between steps. A moving platform can relocate the shell.
            double x = _position ?? pet.Anchor.X;
            if (Math.Abs(pet.Anchor.X - x) > 3) x = pet.Anchor.X;
            x += Velocity;
            bool bumped = false;
            if (x < area.Left + margin && Velocity < 0 || x > area.Right - margin && Velocity > 0)
            {
                x = Velocity < 0 ? area.Left + margin : area.Right - margin;
                bumped = Math.Abs(Velocity) > 5 * scale;
                Velocity *= -.72;
            }
            if (contact != null && Math.Abs(Velocity) >= 2 * scale)
            {
                double after = contact(x, Velocity);
                bumped |= after != Velocity;
                Velocity = after;
            }
            if (bumped) _bump = 0;
            _position = x;
            pet.Anchor = new Point(Math.Floor(x + .5), pet.Anchor.Y);
            if (!ground.IsOnGround(pet.Anchor)) { pet.ReleaseDrag(Velocity * 25); return; }
            _turn += Velocity * .14 / scale;
            Velocity = Math.CopySign(Math.Max(0, Math.Abs(Velocity) * .976 - .1 * scale), Velocity);
            int spin = ((int)Math.Floor(_turn) % 24 + 24) % 24;
            bool slow = Math.Abs(Velocity) < 1.6 * scale;
            Pose = slow && _bump >= 0 ? 24 + _bump : spin;
            if (_bump >= 0 && ++_bump >= 12) _bump = -1;
            if (!slow) continue;
            if (spin == 0) { Rested = true; break; }
            _turn += _turn >= 0 ? 1 : -1;
            if (Math.Abs(Velocity) < .8 * scale)
                Velocity = Math.CopySign(.8 * scale, Velocity == 0 ? _turn : Velocity);
        }
    }
}
