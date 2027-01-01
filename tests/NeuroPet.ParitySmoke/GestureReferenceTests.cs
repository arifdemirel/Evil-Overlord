using System.Windows;
using NeuroPet.App;
using NeuroPet.Core;
using NeuroPet.Core.Actions;

static partial class Program
{
    private sealed class GestureTrace(string folder)
    {
        private readonly Mascot _turtle = new(new Rect(-720, 0, 720, 480), folder) { ScanWindows = false };
        private ShellSlideAction? _slide;
        private HeadStroke? _hand;
        private sealed class ConstantRandom(double value) : Random
        {
            public override double NextDouble() => value;
        }
        private readonly Random _interval = new ConstantRandom(.5);
        private HeartMotion _motion;

        public void Compare(string[] row, int index, Action<string, object, int> check)
        {
            if (row[0] == "heart")
            {
                if (index == 0) _motion = HeartMotion.Create(new ConstantRandom(double.Parse(row[2])));
                var frame = _motion.At(40 * index);
                check("heart x", frame.X, 3);
                check("heart y", frame.Y, 4);
                check("heart size", frame.Size, 5);
                check("heart tilt", frame.Angle, 6);
                check("heart fade", frame.Opacity, 7);
                return;
            }
            double scale = double.Parse(row[2]);
            var image = new Rect(0, 0, 128 * scale, 128 * scale);
            var head = HeadStroke.ScaledBounds(new(32, 16, 64, 32), scale);
            var body = HeadStroke.ScaledBounds(new(32, 64, 64, 32), scale);
            double center = 64 * scale;
            switch (row[0])
            {
                case "origin":
                    var origin = HeartMotion.Origin(new Rect(17, int.Parse(row[3]), 53, 28),
                        image.Width, image.Height, scale, index != 0);
                    check("heart origin x", origin.X, 4);
                    check("heart origin y", origin.Y, 5);
                    break;
                case "hit":
                    var pixel = new Point(int.Parse(row[3]), int.Parse(row[4]));
                    check("head hit", HeadStroke.Hit(head, pixel, (index & 1) != 0, (index & 2) != 0), 5);
                    break;
                case "stroke":
                    if (index == 0) _hand = new HeadStroke(new(center, 32 * scale), image, Rect.Empty, 0, screenX: -300 + center);
                    var pos = new Point(center + int.Parse(row[4]), 32 * scale);
                    if (bool.Parse(row[5]))
                        _hand!.Sample((index + 1) * 40, pos, pos, image, head, Rect.Empty);
                    else
                    {
                        _hand!.Release();
                        _hand.Relax();
                    }
                    check("stroke pose", _hand.Pose(row[3] == "1"), 6);
                    check("heart emission", _hand.EmitHeart(_interval), 7);
                    break;
                case "pull":
                    var shell = row[3] == "1" ? body : Rect.Empty;
                    if (index == 0) _hand = new HeadStroke(new(center, 80 * scale), image, shell, 0);
                    var pointer = new Point(int.Parse(row[4]), 80 * scale);
                    _hand!.Sample((index + 1) * 40, pointer, pointer, image, head, shell);
                    check("pickup", _hand.Pulled, 5);
                    break;
                case "flick":
                    var flick = new ShellFlick(new(center, 80 * scale), body, 0, scale);
                    if (row[5] == "2") flick.Push(new(center - 4, 80 * scale), 6, false);
                    var end = new Point(center + int.Parse(row[3]), 80 * scale + int.Parse(row[4]));
                    check("shell flick", flick.Push(end, index, row[5] != "0"), 6);
                    break;
                case "slide":
                    if (index == 0)
                    {
                        int push = int.Parse(row[3]);
                        _turtle.Anchor = new Point(push < 0 ? -600 : -120, 480);
                        _slide = new ShellSlideAction(null!, push, scale, null);
                    }
                    _slide!.Tick(.04, _turtle, _turtle);
                    check("shell position", _turtle.Anchor.X, 4);
                    check("shell spin", _slide.Pose, 5);
                    check("shell stop", _slide.Rested, 6);
                    check("shell speed", _slide.Velocity, 7);
                    break;
                default: throw new System.IO.InvalidDataException(row[0]);
            }
        }
    }
}
