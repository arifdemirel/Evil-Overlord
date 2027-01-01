using System.Windows;
using NeuroPet.Core;

static partial class Program
{
    private static void TestThrowCollisions(string root)
    {
        Mascot NewPet() => new Dancer(root, "Eviling", 400).Pet;
        var a = NewPet();
        var b = NewPet();
        var c = NewPet();
        var d = NewPet();
        var hits = new ThrowCollisions();
        Rect Body(Mascot pet) => ThrowCollisions.Hitbox(pet.Anchor, 100, 100);
        bool Hit(Mascot source, Mascot target, long ms = 0) =>
            hits.TryHit(source, Body(source), target, Body(target), ms);
        Check(Body(a) == new Rect(380, 725, 40, 70) && ThrowCollisions.Hitbox(a.Anchor, double.NaN, 90).IsEmpty,
            "throw bounds use the body, ignoring the invisible sprite margin");
        a.PutDown(500, 0, false);
        Check(!a.CanBump && !Hit(a, b), "throw collision toggle suppresses the whole flight");
        a.ReleaseDrag(500, -100);
        Check(!Hit(a, b), "ordinary falls and skits cannot start collisions");
        a.PutDown(174, 0);
        Check(!Hit(a, b), "slow releases do not knock another pet");
        a.PutDown(500, -250);
        b.Anchor = new Point(440, 800);
        Check(!Hit(a, b), "bodies sharing only an edge do not collide");
        Check(ThrowCollisions.Hitbox(a.Anchor, 128, 128) == new Rect(374, 704, 51, 89),
            "fractional sprite margins truncate to Java pixel bounds");
        b.Anchor = new Point(450, 800);
        Check(!Hit(a, b), "overlapping image margins cannot cause a bump");
        b.Anchor = a.Anchor;
        b.WorkArea = new Rect(-1200, 0, 1200, 800);
        Check(!Hit(a, b), "a throw stays on one monitor");
        b.WorkArea = a.WorkArea;
        b.DragTo(a.Anchor);
        Check(!Hit(a, b), "a held target keeps its drag");
        b = NewPet();
        Check(Hit(a, b) && a.ThrowFlight!.Velocity == new Vector(-150, -200) &&
            b.ThrowFlight!.Velocity.X == 525 && b.ThrowFlight.Velocity.Y < -400 &&
            b.ThrowFlight.Generation == 1 && b.CheckLanding() == Mascot.DropResult.Pending,
            "throw transfers momentum, rebounds and avoids a second user throw penalty");
        Check(!Hit(b, a, 100) && !Hit(c, b, 200), "pair cooldown prevents an immediate return hit");
        Check(Hit(b, c, 300) && c.ThrowFlight!.Generation == 2 && !Hit(c, d, 301),
            "a knock can chain once and then stops");
        a.PutDown(500, -100);
        Check(!Hit(a, b, 1199) && Hit(a, b, 1200), "same pair may collide again after 1200 ms");
        var opposite = NewPet();
        opposite.PutDown(-4800, -2000);
        Check(Hit(opposite, d, 1300) && d.ThrowFlight!.Velocity == new Vector(-1125, -700),
            "extreme pointer velocities produce bounded knockback");
        for (int i = 0; i < 240 && d.ThrowFlight != null; i++) d.Tick(.02);
        Check(d.ThrowFlight == null && d.CurrentOnGround, "knocked pet returns to the ground");
        hits = new ThrowCollisions();
        for (int i = 0; i < 8; i++)
        {
            a.PutDown(500, 0);
            if (!Hit(a, NewPet(), i * 50)) throw new Exception("unexpected early collision limit");
        }
        a.PutDown(500, 0);
        Check(!Hit(a, NewPet(), 800) && Hit(a, NewPet(), 1001), "eight knocks per second cap recovers as contacts expire");
    }
}
