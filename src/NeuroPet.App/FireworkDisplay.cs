using System.Windows;
using System.Windows.Media;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;
using Color = System.Windows.Media.Color;
using Vector = System.Windows.Vector;

namespace NeuroPet.App;

// Simulate only active shots. Sample the closed form of the 33 ms drag
// and gravity steps so a slow render never queues a backlog of frames.
internal sealed class FireworkDisplay(double duration, bool grand, bool economy, Random random)
{
    internal enum Shape { Ball, Willow, Ring, Heart }
    private static readonly Shape[] Types =
        [Shape.Ball, Shape.Ball, Shape.Ring, Shape.Willow, Shape.Ball, Shape.Heart, Shape.Willow, Shape.Ring];
    private static readonly Color[] Hues = [Color.FromRgb(255,116,176), Color.FromRgb(255,66,70),
        Color.FromRgb(120,232,132), Color.FromRgb(255,204,96), Color.FromRgb(116,206,255), Color.FromRgb(190,140,255)];
    private static Pen Trail(Color color, double width)
    {
        var pen = new Pen(new SolidColorBrush(color), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }
    private static readonly Pen[] Bright = Hues.Select(c => Trail(c, 2.4)).ToArray();
    private static readonly Pen[] Dim = Hues.Select(c => Trail(Color.FromArgb(102, c.R, c.G, c.B), 1.5)).ToArray();
    private static readonly Pen Flash = Trail(Colors.FloralWhite, 3);
    private readonly List<Shot> _live = new(8);
    private double _next;
    private int _side;
    internal int Launched { get; private set; }
    internal IReadOnlyList<Shot> Shots => _live;

    internal sealed class Shot
    {
        internal readonly record struct Star(Vector Velocity, int Lifetime, int Hue);
        internal readonly Shape Kind;
        internal readonly Point Origin;
        internal readonly Star[] Stars;
        internal readonly double Born, Climb, End;
        private readonly double _baseY, _drag, _gravity;

        internal Shot(Shape kind, int hue, double width, double height, double x, double radius, double born,
            bool reduced, Random rng)
        {
            Kind = kind;
            Born = born;
            Origin = new Point(Math.Clamp(x, radius, width - radius),
                radius + rng.NextDouble() * Math.Max(0, height * .66 - radius * 1.6));
            _baseY = height - Math.Min(60, height * .1);
            Climb = .78 + .24 * (_baseY - Origin.Y) / height;
            _drag = kind == Shape.Willow ? .945 : .927;
            _gravity = (kind == Shape.Heart ? .012 : kind == Shape.Willow ? .105 : .055) * radius / 170;
            int count = kind switch { Shape.Heart => 62, Shape.Ring => 78, Shape.Willow => 74, _ => 124 };
            Stars = new Star[reduced ? count / 2 : count];
            int ring = reduced ? 23 : 46;
            double flat = .44 + rng.NextDouble() * .4, tilt = rng.NextDouble() * Math.PI;
            int second = (hue + rng.Next(1, Hues.Length)) % Hues.Length;
            double speed = radius * (1 - _drag) / _drag;
            int longest = 0;
            for (int i = 0; i < Stars.Length; i++)
            {
                double t = Math.Tau * i / Stars.Length;
                Vector v;
                bool inner = false;
                if (kind == Shape.Heart)
                {
                    double m = Math.Sin(t);
                    v = new(.98 * m * m * m, -(13 * Math.Cos(t) - 5 * Math.Cos(2*t) -
                        2 * Math.Cos(3*t) - Math.Cos(4*t)) / 16.5);
                }
                else if (kind == Shape.Ring && i < ring)
                {
                    double angle = Math.Tau * i / ring;
                    double u = Math.Cos(angle), w = Math.Sin(angle) * flat;
                    v = new(u * Math.Cos(tilt) - w * Math.Sin(tilt), u * Math.Sin(tilt) + w * Math.Cos(tilt));
                }
                else
                {
                    inner = kind == Shape.Ring || kind == Shape.Ball && i % 5 < 2;
                    double angle = rng.NextDouble() * Math.Tau;
                    double length = kind == Shape.Willow ? .62 + .36 * rng.NextDouble() :
                        (inner ? .56 : 1) * (.93 + .1 * rng.NextDouble());
                    double z = rng.NextDouble();
                    length *= Math.Sqrt(1 - z * z);
                    v = new(length * Math.Cos(angle), length * Math.Sin(angle));
                }
                int life = (kind == Shape.Willow ? 62 : kind == Shape.Heart ? 46 : 38) + rng.Next(kind == Shape.Willow ? 22 : 11);
                Stars[i] = new(v * speed, life, inner ? second : hue);
                longest = Math.Max(longest, life);
            }
            End = Born + Climb + longest * .033;
        }

        internal (double Travel, double Drop) Motion(double ticks)
        {
            double travel = _drag * (1 - Math.Pow(_drag, ticks)) / (1 - _drag);
            return (travel, _gravity * (ticks - travel) / (1 - _drag));
        }

        internal void Draw(DrawingContext dc, double time)
        {
            double age = time - Born;
            if (age < Climb)
            {
                Point At(double u) => new(Origin.X, Origin.Y + (_baseY - Origin.Y) * (1-u) * (1-u));
                dc.DrawLine(Bright[Stars[0].Hue], At(Math.Max(0, age / Climb - .12)), At(age / Climb));
                return;
            }
            double ticks = (age - Climb) / .033;
            var head = Motion(ticks);
            var tail = Motion(Math.Max(0, ticks - (Kind == Shape.Willow ? 7 : 3)));
            foreach (var star in Stars)
            {
                double ageFraction = ticks / star.Lifetime;
                if (ageFraction >= 1) continue;
                var pen = ageFraction < .08 ? Flash : ageFraction > .67 ? Dim[star.Hue] : Bright[star.Hue];
                var a = Origin + star.Velocity * tail.Travel;
                var b = Origin + star.Velocity * head.Travel;
                a.Y += tail.Drop;
                b.Y += head.Drop;
                dc.DrawLine(pen, a, b);
            }
        }
    }

    internal void Advance(double time, double width, double height)
    {
        for (int i = _live.Count - 1; i >= 0; i--)
            if (time >= _live[i].End) _live.RemoveAt(i);
        double left = duration - time;
        if (time < _next || left <= .9 || _live.Count >= (grand ? 8 : 5) || width <= 0 || height <= 0) return;
        bool finale = grand && left < 5.2;
        Shape shape = Launched == 0 || finale && Launched % 4 == 0 ? Shape.Heart : Types[random.Next(Types.Length)];
        int hue = Launched == 0 ? 0 : shape switch { Shape.Willow => 3, Shape.Heart => random.Next(2), _ => random.Next(Hues.Length) };
        _side = (_side + random.Next(1, 3)) % 3;
        double x = width * (Launched == 0 ? .5 : (_side + .5) / 3 + (random.NextDouble() - .5) * .26);
        double radius = Math.Min(Math.Min(width * .42, height * .34),
            Math.Clamp(height / 864, .75, 2.2) * (Launched == 0 ? 165 : 112 + 62 * random.NextDouble()));
        _live.Add(new Shot(shape, hue, width, height, x, radius, time, economy, random));
        Launched++;
        _next = time + (finale ? random.Next(190, 370) : grand ? random.Next(420, 1040) : random.Next(700, 1500)) / 1000d;
    }

    internal void Draw(DrawingContext dc, double time)
    {
        foreach (var shot in _live) shot.Draw(dc, time);
    }
}
