using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using NeuroPet.Core.Image;

static partial class Program
{
    private static void TestManualClimbs(string root)
    {
        var dir = Path.Combine(root, "img", "Eviling");
        var area = new Rect(-1200, 0, 1200, 800);
        var actor = new Mascot(area, dir) { ScanWindows = false, Speed = 1.5 };
        foreach (var mode in new[] { FrameMode.Smooth, FrameMode.Original })
        {
            var clips = FrameSet.LoadActions(dir, mode, "Run", "ClimbWall", "ClimbCeiling");
            var map = new Dictionary<string, FrameSet?>
            {
                ["approach"] = clips["Run"], ["wall"] = clips["ClimbWall"], ["ceiling"] = clips["ClimbCeiling"]
            };
            foreach (bool right in new[] { false, true })
            {
                actor.Anchor = new Point(-600, 800);
                var route = new BorderAction(map, right, false, true, false);
                void Step(double seconds) => route.Tick(seconds / actor.Speed, actor, actor);
                int sign = right ? 1 : -1;
                Step(.18);
                Step(.25);
                Check(Math.Abs(actor.Anchor.X + 600 - sign * clips["Run"].Travel(.43, 240)) < .001,
                    $"{mode} manual approach integrates the running poses across unequal frames");
                Step(400);
                Step(.56);
                Step(.43);
                Check(route.Phase == "wall" && Math.Abs(800 - actor.Anchor.Y - clips["ClimbWall"].Travel(.43, 145)) < .001,
                    $"{mode} manual wall phase starts its own pose clock");
                Step(400);
                Step(.61);
                Step(.001);
                Step(.429);
                double edge = right ? area.Right : area.Left;
                Check(route.Phase == "ceiling" && Math.Abs(actor.Anchor.X - edge + sign * clips["ClimbCeiling"].Travel(.43, 125)) < .001,
                    $"{mode} ceiling stays attached at the starting edge and follows its poses");
                Step(400);
                Check(!route.HasNext(0) && area.Contains(actor.Anchor), $"{mode} manual crossing ends at the opposite edge");
            }

            actor.Anchor = new Point(-750, 800);
            var window = new WindowClimbAction(map, actor.Anchor, new Rect(-900, 100, 600, 500));
            void Advance(double seconds) => window.Tick(seconds / actor.Speed, actor, actor);
            Advance(.71);
            Advance(.37);
            Advance(.43);
            Check(window.Phase == "ceiling" && Math.Abs(actor.Anchor.X + 885 - clips["ClimbCeiling"].Travel(.43, 130)) < .001,
                $"{mode} manual underside route uses the ceiling poses");
            Advance(400);
            Advance(.37);
            Advance(.43);
            Check(window.Phase == "wall" && Math.Abs(600 - actor.Anchor.Y - clips["ClimbWall"].Travel(.43, 145)) < .001,
                $"{mode} manual window ascent uses the wall poses");
        }
    }
}
