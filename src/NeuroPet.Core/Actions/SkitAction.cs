using NeuroPet.Core.Image;
using System.Xml.Linq;

namespace NeuroPet.Core.Actions;

public readonly record struct CloneBirth(int X, int Y, bool PulledUp)
{
    // Only local, non-transient Breed poses can create a companion.
    internal static CloneBirth? Read(XElement action)
    {
        if ((string?)action.Attribute("Class") != "com.group_finity.mascot.action.Breed" ||
            (string?)action.Attribute("BornTransient") == "true" ||
            (string?)action.Attribute("BornBehavior") is not ("Divided" or "PullUp")) return null;
        static int Offset(XAttribute? a) => int.TryParse(a?.Value, out int n) ? Math.Clamp(n, -512, 512) : 0;
        return new(Offset(action.Attribute("BornX")), Offset(action.Attribute("BornY")),
            (string?)action.Attribute("BornBehavior") == "PullUp");
    }
}

// The current action owns all pending births. Dragging, changing character
// or starting another action discards the remaining sequence immediately.
internal sealed class SkitAction(string name, FrameSet first, FrameSet? next, double scale,
    Action<CloneBirth>? spawn) : MAction
{
    internal string Name => name;
    internal bool Breeds => Frames.Birth != null;
    private int _remaining = name == "SacrificeForInvasion" ? 8 : next == null ? 0 : 1;
    public override FrameSet Frames => _clip;
    private FrameSet _clip = first;
    internal double PhaseTime { get; private set; }
    public override bool HasNext(double dt) => true;

    public override void Tick(double dt, Mascot pet, IGround ground)
    {
        if (!ground.IsOnGround(pet.Anchor)) { pet.ReleaseDrag(); return; }
        Advance(dt);
        PhaseTime += dt * pet.Speed;
        if (PhaseTime + 1e-8 < _clip.Seconds) return;
        PhaseTime = Math.Max(0, PhaseTime - _clip.Seconds);
        if (_clip.Effect is { } effect) pet.EmitEffect?.Invoke(effect);
        if (_clip.Birth is { } birth) spawn?.Invoke(birth);
        if (!pet.OwnsSkit(this)) return;
        if (_remaining > 0 && next != null)
        {
            --_remaining;
            _clip = next;
            return;
        }
        pet.FinishSplit(_clip.Birth?.PulledUp == true, scale, name == "SacrificeForInvasion");
    }
}
