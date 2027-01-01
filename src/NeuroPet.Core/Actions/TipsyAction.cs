using System.Windows;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// Tipsy.java advances in 40 ms steps. Keep the fractional travel and the
// upright pause points independent of WPF's rendering frequency.
internal sealed class TipsyAction(FrameSet? frames, double scale, Func<bool> active, Action hiccup,
    Random random) : MAction
{
    private const int Ring = 48, HicFrames = 20;
    private double _carry, _rest;
    private int _step, _hic = -1, _wait = 50, _stay;
    private bool _finished;
    public override FrameSet? Frames => frames;
    public override bool HasNext(double dt) => !_finished;
    internal string Pose { get; private set; } = "drunk_w00";

    public override void Tick(double dt, Mascot pet, IGround ground)
    {
        Advance(dt);
        _carry += dt * pet.Speed;
        while (_carry >= .04 - 1e-9 && !_finished)
        {
            _carry -= .04;
            if (!ground.IsOnGround(pet.Anchor)) { _finished = true; pet.ReleaseDrag(); return; }
            if (_hic >= 0)
            {
                Pose = $"drunk_h{_hic:00}";
                if (++_hic >= HicFrames)
                {
                    _hic = -1; _wait = 70 + random.Next(110); _step = 0;
                    if (random.NextDouble() < .45) pet.LookRight = !pet.LookRight;
                }
                continue;
            }
            Pose = $"drunk_w{_step % Ring:00}";
            _step++;
            if (_step % Ring == 0 || _step % Ring == Ring / 2)
            {
                if (!active()) { _finished = true; return; }
                if (_wait <= 0) { _hic = 0; hiccup(); continue; }
                _stay = random.NextDouble() < .18 ? Ring / 2 : 0;
            }
            _wait--;
            if (_stay > 0) { _stay--; continue; }
            _rest += (.75 + .75 * Math.Sin(4 * Math.PI * _step / Ring + 1.1) *
                Math.Sin(2 * Math.PI * _step / Ring)) * scale * 1.25;
            int go = (int)_rest;
            _rest -= go;
            if (go <= 0) continue;
            var old = pet.Anchor;
            var next = new Point(old.X + (pet.LookRight ? go : -go), old.Y);
            double margin = Math.Min(34, ground.WorkArea.Width / 2);
            if (next.X < ground.WorkArea.Left + margin || next.X > ground.WorkArea.Right - margin || !ground.IsOnGround(next))
                pet.LookRight = !pet.LookRight;
            else pet.Anchor = next;
        }
    }
}
