using System.Globalization;
using System.IO;
using NeuroPet.App;
using NeuroPet.Core;
using NeuroPet.Core.Actions;

static partial class Program
{
    private static void CompareTiming(string folder)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var score = SingScore.Load(Path.Combine(folder, "sample.wav"));
        var captions = TimedCaptions.Load(Path.Combine(folder, "sample.wav"));
        static string Caption(TimedCaptions.Line? line) => line == null ? "-" :
            $"{line.Text}@{line.RevealSeconds * 1000:0.######}";
        var dance = new DanceTiming(12, 12, 12, 192, [0, 2, 4, 8, 10, 12]);
        var totals = new Dictionary<string, (int pass, int count)>();
        var pet = new Mascot(new System.Windows.Rect(-5000, -5000, 10000, 10000), folder) { ScanWindows = false };
        FallAction? flight = null;
        FlightMotion? scaled = null;
        var gestures = new GestureTrace(folder);
        var target = new Mascot(pet.WorkArea, folder) { ScanWindows = false };
        var clock = new PerformanceClock();
        var seats = new List<double>();
        double mix = -1;
        var playback = new StagePlayback(0);
        foreach (var line in File.ReadLines(Path.Combine(folder, "reference.txt")))
        {
            var cells = line.Split(' ');
            int index = int.Parse(cells[1]);
            void Compare(string name, object value, int column)
            {
                var (pass, count) = totals.GetValueOrDefault(name);
                bool equal = value is double number ? Math.Abs(double.Parse(cells[column]) - number) < 1e-9 :
                    string.Equals(value.ToString(), cells[column], StringComparison.OrdinalIgnoreCase);
                if (!equal && count == pass) Console.WriteLine($"{name} at {index} expected {cells[column]}, got {value}");
                totals[name] = (pass + (equal ? 1 : 0), count + 1);
            }
            switch (cells[0])
            {
                case "body":
                {
                    var body = ThrowCollisions.Hitbox(new(-540, 720), index, index);
                    Compare("body bounds", body.X, 2);
                    Compare("body bounds", body.Y, 3);
                    Compare("body bounds", body.Width, 4);
                    Compare("body bounds", body.Height, 5);
                    break;
                }
                case "collision":
                {
                    int size = int.Parse(cells[2]);
                    pet.Anchor = new(-540, 720);
                    target.Anchor = new(-540 + int.Parse(cells[3]), 720 + int.Parse(cells[4]));
                    pet.PutDown(int.Parse(cells[5]) * 25, int.Parse(cells[6]) * 25);
                    target.PutDown(0, 0);
                    var hit = new ThrowCollisions().TryHit(pet, ThrowCollisions.Hitbox(pet.Anchor, size, size),
                        target, ThrowCollisions.Hitbox(target.Anchor, size, size), 0);
                    Compare("throw contact", hit, 7);
                    if (cells[7] == "true")
                    {
                        var knock = target.ThrowFlight!.Velocity / 25;
                        var bounce = pet.ThrowFlight!.Velocity / 25;
                        Compare("knockback", knock.X, 8);
                        Compare("knockback", knock.Y, 9);
                        Compare("rebound", bounce.X, 10);
                        Compare("rebound", bounce.Y, 11);
                    }
                    break;
                }
                case "origin" or "heart" or "hit" or "stroke" or "pull" or "flick" or "slide":
                    gestures.Compare(cells, index, Compare);
                    break;
                case "display":
                    var displays = cells[2].Split(';').Select((spec, n) =>
                    {
                        var b = spec.Split(',').Select(int.Parse).ToArray();
                        return new MonitorLayout($"screen{n}", new System.Drawing.Rectangle(b[0], b[1], b[2], b[3]), n == 0);
                    }).ToArray();
                    int selected = MonitorLayout.Find(cells[3], displays);
                    Compare("monitor selection", selected, 4);
                    Compare("monitor key", displays[selected].Key, 5);
                    break;
                case "score":
                    double t = index / 1000d;
                    Compare("lights", score.Loud(t), 2);
                    Compare("smooth singing", score.FrameName(t, "Neuron", true), 3);
                    Compare("reduced singing", score.FrameName(t, "Eviling", true, smooth: false), 4);
                    bool joined = false;
                    Compare("joining singer", score.FrameName(t, "Eviling", true, true, true, ref joined), 5);
                    Compare("rider mouth", score.RiderMouth(t), 6);
                    break;
                case "dance":
                    double beat = index / 24d;
                    Compare("dance entry", dance.Door(beat), 2);
                    Compare("smooth dance", dance.PoseTick(beat, -5, -4, 12, true), 3);
                    Compare("reduced dance", dance.PoseTick(beat, -5, -4, 12, false), 4);
                    break;
                case "start":
                    int mask = int.Parse(cells[2]);
                    var stage = new StagePlayback(1);
                    stage.Update(1, true, false, false, false);
                    Compare("stage start", stage.Update(index + 1, true, (mask & 1) != 0, (mask & 2) != 0, false)
                        == StagePlayback.Cue.Start, 3);
                    break;
                case "caption":
                    Compare("lead caption", Caption(captions.Cue(index / 1000d)), 2);
                    Compare("backing caption", Caption(captions.Cue(index / 1000d, true)), 3);
                    break;
                case "state":
                    if (index == 0) playback = new StagePlayback(0);
                    Compare("stage interruption", playback.Update(index, bool.Parse(cells[2]), true, true, false), 3);
                    break;
                case "mix":
                    int audio = int.Parse(cells[3]);
                    mix = StagePlayback.Mix(index == 0 ? -1 : mix, int.Parse(cells[2]), (audio & 1) != 0, (audio & 2) != 0);
                    Compare("volume envelope", mix, 4);
                    break;
                case "seat":
                    if (index == 0) seats.Clear();
                    var spot = StageSeating.Seat(new System.Windows.Rect(-960, 0, 1920, 800),
                        [int.Parse(cells[3]), int.Parse(cells[4])], seats, int.Parse(cells[5]), double.Parse(cells[2]));
                    if (spot.HasValue) seats.Add(spot.Value);
                    Compare("audience seat", spot?.ToString() ?? "none", 6);
                    break;
                case "flight":
                    if (index == 0)
                    {
                        pet.Anchor = new System.Windows.Point();
                        flight = new FallAction(null, double.Parse(cells[3]) * 25, double.Parse(cells[4]) * 25);
                    }
                    if (cells[2] is "3" or "4")
                    {
                        bool turtle = cells[2] == "3";
                        if (index == 0) scaled = new FlightMotion(new(2, .05, turtle ? .01 : .2),
                            double.Parse(cells[3]), double.Parse(cells[4]));
                        scaled!.Move(1, turtle ? .5 : 1.5, pet, pet, index == 0);
                    }
                    else flight!.Tick(.04, pet, pet);
                    Compare("fall x", pet.Anchor.X, 5);
                    Compare("fall y", pet.Anchor.Y, 6);
                    break;
                case "clock":
                    double reported = double.Parse(cells[2]);
                    if (reported >= 0) clock.Observe(reported, index);
                    Compare("playback clock", clock.Position(index), 3);
                    Compare("shared cast time", clock.Moment(index), 4);
                    break;
                default: throw new InvalidDataException(line);
            }
        }
        foreach (var (name, group) in totals) Console.WriteLine($"{name} {group.pass}/{group.count}");
        int passed = totals.Values.Sum(v => v.pass), count = totals.Values.Sum(v => v.count);
        Console.WriteLine($"Java reference behavior {passed}/{count} ({100d * passed / count:F2}%)");
        if (passed != count || count != 19960) Environment.ExitCode = 1;
    }
}
