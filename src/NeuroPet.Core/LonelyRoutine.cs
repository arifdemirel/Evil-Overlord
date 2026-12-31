using System.Windows;
using NeuroPet.Core.Actions;

namespace NeuroPet.Core;

public interface ILonelyDancer
{
    Mascot Pet { get; }
    bool Available { get; }
    bool Speaking { get; }
    void Say(string category);
    void Reward();
}

// Driven by the primary rendering callback. No timers or sleeping threads.
public sealed class LonelyRoutine
{
    private enum Phase { Gather, Opening, Invite, Solo, Approach, Question, Wait, Join, Turtle, Together, Lower, Finale }
    private sealed class Part(ILonelyDancer actor, double x, bool inward, double scale)
    {
        public ILonelyDancer Actor { get; } = actor;
        public Mascot Pet => Actor.Pet;
        public LonelyAction Action { get; } = actor.Pet.TakeDanceMark(x, inward, scale);
        public bool StillHere(Rect area) => Pet.OwnsDance(Action) && Actor.Available && area == Pet.WorkArea;
        public void Leave() => Pet.LeaveDance(Action);
    }

    private readonly Part _lead;
    private Part? _sister, _turtle;
    private readonly Rect _area;
    private readonly double _x, _scale;
    private readonly bool _neuro, _tell;
    private int _side;
    private Phase _phase;
    private long _due;
    private bool _done;

    public LonelyRoutine(ILonelyDancer lead, double scale, long now, bool tellVedal)
    {
        var pet = lead.Pet;
        _area = pet.WorkArea;
        _scale = scale;
        double edge = Math.Min(90 * scale, _area.Width / 2);
        _x = Math.Clamp(pet.Anchor.X, _area.Left + edge, _area.Right - edge);
        _neuro = PetResources.SocialRole(pet.CharacterName) == "Neuron";
        _tell = _neuro && tellVedal;
        _lead = new(lead, _x, pet.LookRight, scale);
        _due = now + 20000;
    }

    private void Next(Phase phase, long due) => (_phase, _due) = (phase, due);

    private bool Finish()
    {
        _lead.Leave();
        _sister?.Leave();
        _turtle?.Leave();
        _done = true;
        return false;
    }

    private ILonelyDancer? Find(IEnumerable<ILonelyDancer> cast, string role, double x, double range = double.MaxValue)
    {
        return cast.Where(a => (PetResources.SocialRole(a.Pet.CharacterName) ?? a.Pet.CharacterName) == role
                && a.Pet.WorkArea == _area && a.Pet.IsFree && !a.Pet.IsFollowing && !a.Pet.IsOnErrand && a.Available
                && Math.Abs(a.Pet.Anchor.X - x) < range && (role != "Tuteling" || Math.Abs(a.Pet.Anchor.Y - _area.Bottom) <= 2))
            .MinBy(a => Math.Abs(a.Pet.Anchor.X - x));
    }

    private void Invite(long now, IEnumerable<ILonelyDancer> cast)
    {
        var other = Find(cast, _neuro ? "Eviling" : "Neuron", _x);
        bool Fits(int side) => _x + side * 198 * _scale >= _area.Left && _x + side * 198 * _scale <= _area.Right;
        _side = other?.Pet.Anchor.X >= _x ? 1 : -1;
        if (!Fits(_side)) _side = -_side;
        if (other == null || !Fits(_side)) { Next(Phase.Solo, now + 4200); return; }
        _sister = new(other, _x + _side * 128 * _scale, _side < 0, _scale);
        Next(Phase.Approach, now + 20000);
    }

    private void Join(long now, IEnumerable<ILonelyDancer> cast)
    {
        _sister!.Action.Begin(now, _lead.Action.Zero);
        _sister.Actor.Say("lonely.join");
        double x = _x - _side * 104 * _scale;
        if (x > _area.Left + 50 * _scale && x < _area.Right - 50 * _scale &&
            Find(cast, "Tuteling", x, 420 * _scale) is { } turtle)
        {
            _turtle = new(turtle, x, turtle.Pet.Anchor.X < x, _scale);
            Next(Phase.Turtle, now + 9000);
        }
        else Next(Phase.Together, now + 9000);
    }

    public bool Advance(long now, IEnumerable<ILonelyDancer> cast, bool cancelled = false)
    {
        if (_done) return false;
        if (cancelled || !_lead.StillHere(_area) || _sister?.StillHere(_area) == false) return Finish();
        if (_turtle?.StillHere(_area) == false)
        {
            _turtle.Leave();
            _turtle = null;
            if (_phase == Phase.Turtle) Next(Phase.Together, now + 9000);
        }

        switch (_phase)
        {
            case Phase.Gather when _lead.Action.Ready:
                _lead.Action.Begin(now);
                Next(Phase.Opening, now + 1500);
                break;
            case Phase.Opening when now >= _due:
                _lead.Actor.Say(_tell ? "lonely.vedal" : "lonely.start");
                Next(Phase.Invite, now + 5200);
                break;
            case Phase.Invite when now >= _due:
                Invite(now, cast);
                break;
            case Phase.Approach when _sister!.Action.Ready:
                Next(Phase.Question, now + 500);
                break;
            case Phase.Gather or Phase.Approach when now >= _due:
                return Finish();
            case Phase.Question when now >= _due:
                _sister!.Actor.Say("lonely.what");
                Next(Phase.Wait, now + 1500);
                break;
            case Phase.Wait when now >= _due && (now >= _due + 2100 || !_sister!.Actor.Speaking):
                Next(Phase.Join, now + 250);
                break;
            case Phase.Join when now >= _due:
                Join(now, cast);
                break;
            case Phase.Turtle when _turtle!.Action.Ready:
                _turtle.Action.Begin(now, _lead.Action.Zero);
                _turtle.Actor.Say("lonely.join");
                Next(Phase.Together, now + 9000);
                break;
            case Phase.Turtle when now >= _due:
                _turtle!.Leave();
                _turtle = null;
                Next(Phase.Together, now + 9000);
                break;
            case Phase.Solo or Phase.Together when now >= _due:
                _sister?.Action.Lower(now);
                _turtle?.Action.Lower(now);
                Next(Phase.Lower, _lead.Action.Lower(now));
                break;
            case Phase.Lower when now >= _due:
                if (_sister == null) return Finish();
                _lead.Actor.Reward();
                _sister.Actor.Reward();
                _sister.Leave();
                _sister = null;
                _turtle?.Leave();
                _turtle = null;
                Next(Phase.Finale, now + 150);
                break;
            case Phase.Finale when now >= _due:
                Finish();
                if (!_lead.Pet.Perform("HeartHeartHeartAction")) _lead.Pet.Wink();
                return false;
        }
        _lead.Action.Sample(now, _lead.Pet);
        _sister?.Action.Sample(now, _sister.Pet);
        _turtle?.Action.Sample(now, _turtle.Pet);
        return true;
    }
}
