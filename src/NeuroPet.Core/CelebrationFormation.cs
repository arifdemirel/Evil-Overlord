using System.Windows;
using NeuroPet.Core.Actions;

namespace NeuroPet.Core;

// The show owns only the walk and the waving pose. A new action, pickup
// or screen change releases that participant without undoing the new action.
public sealed class CelebrationFormation
{
    private sealed record Fan(Mascot Pet, StageAction Walk, bool Right, int Order);
    private readonly List<Fan> _fans = new();
    private readonly Rect _area;
    private readonly long _deadline;
    private long? _up, _down;

    public double Center { get; }
    public bool Ready => _up.HasValue || _fans.Count == 0;
    public int Count => _fans.Count;

    public CelebrationFormation(Rect area, IEnumerable<Mascot> candidates, double scale, bool birthday, long now)
    {
        if (area.Width <= 0 || area.Height <= 0 || !double.IsFinite(scale) || scale <= 0)
            throw new ArgumentException("A celebration needs a usable screen and pet size.");
        _area = area;
        _deadline = now + (birthday ? 20000 : 25000);
        var cast = candidates.Where(p => p.WorkArea == area && p.CanJoinCelebration)
            .DistinctBy(p => PetResources.Speaker(p.CharacterName))
            .OrderBy(p => PetResources.Speaker(p.CharacterName) switch { "Neuron" => 0, "Eviling" => 1, _ => 2 })
            .ToArray();
        double unit = Math.Min(scale, area.Width / (birthday ? 380 : 300));
        double margin = (birthday ? 190 : 150) * unit;
        Center = cast.Length == 0 ? area.Left + area.Width / 2 :
            Math.Clamp(Math.Truncate(cast.Average(p => p.Anchor.X)), area.Left + margin, Math.Max(area.Left + margin, area.Right - margin));
        bool both = cast.Count(p => PetResources.Speaker(p.CharacterName) != "Tuteling") == 2;
        bool neuroLeft = !both || cast[0].Anchor.X <= cast[1].Anchor.X;
        foreach (var pet in cast)
        {
            string role = PetResources.Speaker(pet.CharacterName);
            bool turtle = role == "Tuteling";
            bool left = turtle ? pet.Anchor.X < Center : (role == "Neuron") == neuroLeft;
            double offset = birthday ? (left ? -1 : 1) * (turtle ? 140 : 82)
                : turtle ? cast.Length == 2 ? 56 : 0
                : both ? left ? -56 : 56 : cast.Length == 2 ? -56 : 0;
            bool right = birthday ? left : both && !turtle && !left;
            var walk = pet.TakeCelebrationPlace(Center + offset * unit, scale);
            _fans.Add(new Fan(pet, walk, right, _fans.Count));
        }
    }

    public void Lower(long now) => _down ??= now;

    public void Advance(long now)
    {
        for (int i = _fans.Count - 1; i >= 0; i--)
        {
            var fan = _fans[i];
            if (fan.Pet.OwnsCelebration(fan.Walk) && fan.Pet.WorkArea == _area &&
                (fan.Walk.Ready || now < _deadline && !_down.HasValue)) continue;
            fan.Pet.LeaveCelebration(fan.Walk);
            _fans.RemoveAt(i);
        }
        if (_fans.Count == 0) return;
        if (_down is long finish && now - finish >= 540) { Release(); return; }
        if (_up == null)
        {
            foreach (var fan in _fans) if (!fan.Walk.Ready) return;
            _up = now;
        }
        foreach (var fan in _fans)
        {
            fan.Pet.LookRight = fan.Right;
            fan.Pet.ShowCelebrationPose(fan.Walk, now - _up.Value - 70 * fan.Order, now - _down);
        }
    }

    internal static int Pose(long sinceRaise, long? sinceLower, bool turtle, bool smooth)
    {
        int intro = turtle ? 8 : 12;
        if (sinceRaise < 0) return -1;
        if (sinceLower is long down)
        {
            int reverse = intro - 1 - (int)(down / 40);
            return reverse > 0 ? reverse : -1;
        }
        long wave = sinceRaise - intro * 40;
        if (wave < 0) return (int)(sinceRaise / 40);
        int period = turtle ? 1000 : 2000;
        int frame = (int)(wave % period * 24 / period);
        return intro + (smooth ? frame : frame - frame % 6);
    }

    public void Release()
    {
        foreach (var fan in _fans) fan.Pet.LeaveCelebration(fan.Walk);
        _fans.Clear();
    }
}
