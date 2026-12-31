using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.Core.Image;

static partial class Program
{
    private static void TestHeadRide(string root)
    {
        var chat = new Companion();
        string? Ask(string text) => chat.Interpret(text, DateTimeOffset.Now)?.Action;
        Check(Ask("Hop onto her head") == "carry" && Ask("Climb up on your head") == "carry" &&
            Ask("Jump off her head") == "down" && Ask("Put the turtle down") == "down",
            "English commands for mounting and dismounting");
        Check(Ask("Don't jump on her head") != "carry" && Ask("Jump on my head") != "carry" &&
            Ask("Why climb onto her head?") != "carry", "reject unwanted ride requests");
        var seat = HeadRide.Seat("Eviling", new Point(720, 800), false, 1);
        Check(seat == new Point(719, 703) && HeadRide.Seat("Weuron", new Point(320, 640), true, 2) ==
            new Point(328, 394), "head seat follows the character, scale and direction");
        var origin = new Point(280, 800);
        var ride = new HeadRide(origin, seat, .5);
        HeadRide.Pose At(long ms, FrameMode mode = FrameMode.Smooth) => ride.Sample(ms, seat, false, mode);
        Check(At(0).Carrier == "carry_i00" && At(319).Carrier == "carry_i07" && At(319).Rider == null &&
            At(320).Rider == "ride_j00" && At(559).Rider == "ride_j05", "eight carrier poses and six crouch poses precede the jump");
        var halfway = At((560 + ride.LandingMs) / 2);
        Check(halfway.Position.Y < seat.Y && halfway.Position.X > origin.X && halfway.Position.X < seat.X &&
            halfway.Rider?.StartsWith("ride_f") == true && !At(ride.LandingMs - 1).Right,
            "shell arcs above the seat and turns before landing");
        Check(At(ride.LandingMs).Carrier == "carry_l00" && At(ride.SeatedMs - 1).Carrier == "carry_l11" &&
            At(ride.LandingMs).Attached && At(ride.LandingMs).Position == seat, "twelve shared landing frames align the rider");
        Check(At(ride.SeatedMs).Carrier == "carry_a00" && At(ride.SeatedMs + 950).Carrier == "carry_a12" &&
            At(ride.SeatedMs + 1900).Carrier == "carry_a00" && At(ride.SeatedMs + 940, FrameMode.Original).Carrier == "carry_a06",
            "seated pair shares a 950 ms beat with reduced frame sampling");
        Check(ride.LeaveMs - ride.SeatedMs == 15400 &&
            new HeadRide(seat, seat, 0).LandingMs == 1160 &&
            new HeadRide(new Point(-2000, 800), seat, 1).LandingMs == 2080, "ride time bounds short and long jumps");
        var area = new Rect(-1200, 0, 1200, 800);
        Check(HeadRide.ExitGoal(area, new Point(-120, 703), 800, true, 1) == new Point(-232, 800),
            "hop down turns inward at the monitor edge");
        var folder = Path.Combine(root, "img", "Tuteling");
        var air = FrameSet.Load(folder, "ride_f");
        var crouch = FrameSet.Load(folder, "ride_j");
        var turtle = new Dancer(root, "Tuteling", 719).Pet;
        Check(HeadRide.Prepare(turtle) && At(560).Position == origin && At(ride.LandingMs - 1).Position != seat,
            "ride begins on the floor and reaches its destination at the first landing pose");
        turtle.Anchor = seat;
        turtle.ReleaseDrag(200, 0);
        Check(!HeadRide.Prepare(turtle), "a manual ride waits for an airborne pet");
        turtle.Tick(.04);
        Check(turtle.Anchor.X > seat.X, "waiting to ride preserves a fall in progress");
        turtle.Anchor = seat;
        turtle.HopDown(800, 1, air, crouch);
        turtle.Tick(.20);
        Check(turtle.Anchor.Y < seat.Y && turtle.CurrentFramePair()?.Name.StartsWith("ride_f") == true,
            "dismount follows a second arc");
        turtle.Tick(.60);
        Check(turtle.Anchor.Y == 800 && turtle.CurrentFramePair()?.Name == "ride_j05", "dismount reaches the ground crouched");
        turtle.Tick(.21);
        Check(turtle.CurrentFramePair()?.Name == "ride_j00", "dismount plays the crouch in reverse");
        turtle.Tick(.05);
        turtle.Tick(.02);
        Check(turtle.IsFree && turtle.CurrentOnGround, "dismount frees the turtle on landing");
        foreach (var (name, prefix) in new[] { ("Neuron", "n"), ("Eviling", "e"), ("Weuron", "w") })
        {
            var girl = new Dancer(root, name, 720).Pet;
            var sprites = FrameSet.Load(folder, "ride_" + prefix);
            Check(girl.Carry() && Enumerable.Range(0, 12).All(i =>
            {
                girl.CarryPose = $"carry_l{i:00}";
                return girl.CurrentFramePair()?.Name == girl.CarryPose && sprites?.Named($"ride_{prefix}_l{i:00}") != null;
            }), name + " has all matching landing sprites");
            girl.LowerArms();
            Check(girl.CurrentFramePair()?.Name == "carry_i07", name + " reverses the carrier pose when Tutel leaves");
        }
        var settings = new PetSettings { AutoRps = false };
        Check(settings.AutoHeadRide && settings.AutoLonelyDance && settings.AutoPlay && !settings.AutoRps,
            "autonomous play switches are independent");
    }
}
