using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;
using Size = System.Windows.Size;

namespace NeuroPet.App;

// Draw only into the bounded click-through stage. Every pattern eases in and out; never fills the screen.
internal static class StagePyroRenderer
{
    private static readonly Color Red = Color.FromRgb(224, 34, 39);
    private static readonly Color Orange = Color.FromRgb(255, 105, 20);
    private static readonly Color Gold = Color.FromRgb(255, 203, 73);
    private static readonly Color Violet = Color.FromRgb(190, 45, 220);
    private static readonly Color WhiteHot = Color.FromRgb(255, 232, 164);

    internal static void Draw(DrawingContext dc, double width, double height, double center, double scale, StagePyrotechnics cue)
    {
        if (!cue.Active || height < 125 || width < 180) return;
        center = Math.Clamp(center, 0, width);
        scale = Math.Clamp(scale, .55, 1.45);
        double p = cue.Progress, envelope = Math.Pow(Math.Sin(Math.PI * p), .72) * cue.Intensity;
        double floor = height - 9;
        double maxHeight = Math.Min(height - 14, 440 * scale);
        double span = Math.Min(width * .47, 275 * scale);
        double left = Math.Max(0, center - span), right = Math.Min(width, center + span);
        dc.PushClip(new RectangleGeometry(new Rect(left, Math.Max(0, floor - maxHeight), Math.Max(0, right - left), Math.Min(height, maxHeight + 9))));
        Point Place(double side, double rise) => new(Math.Clamp(center + side * span, left + 3, right - 3), floor - Math.Clamp(rise * scale, 0, maxHeight));
        static SolidColorBrush Brush(Color color, double alpha) =>
            new(Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), color.R, color.G, color.B));
        void Line(Point from, Point to, Color color, double alpha, double thickness)
            => dc.DrawLine(new Pen(Brush(color, alpha), Math.Max(.5, thickness * scale)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, from, to);
        void Glow(Point centerPoint, Color color, double radiusX, double radiusY, double alpha)
            => dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), color.R, color.G, color.B),
                Color.FromArgb(0, color.R, color.G, color.B)), null, centerPoint, radiusX * scale, radiusY * scale);
        void Flame(double side, double strength, double offset)
        {
            double pulse = Math.Clamp(envelope * strength, 0, 1);
            var origin = Place(side, 0);
            double h = Math.Min(maxHeight - 8, (185 + 92 * strength) * scale * pulse);
            double bend = Math.Sin(p * Math.PI * 3 + offset + cue.Cycle) * 27 * scale;
            Glow(origin, Red, 54 * pulse, 18 * pulse, 115 * pulse);
            foreach (var layer in new[] { (Width: 30d, Height: 1d, Tint: Red, Alpha: 145d),
                (Width: 21d, Height: .83, Tint: Orange, Alpha: 200d),
                (Width: 11d, Height: .56, Tint: WhiteHot, Alpha: 220d) })
            {
                double w = layer.Width * scale * pulse, rise = h * layer.Height;
                var shape = new StreamGeometry();
                using (var b = shape.Open())
                {
                    b.BeginFigure(new Point(origin.X - w, origin.Y), true, true);
                    b.BezierTo(new Point(origin.X - w * 1.1, origin.Y - rise * .3), new Point(origin.X + bend * .3 - w, origin.Y - rise * .64),
                        new Point(origin.X + bend, origin.Y - rise), true, false);
                    b.BezierTo(new Point(origin.X + bend * .3 + w, origin.Y - rise * .63), new Point(origin.X + w * 1.2, origin.Y - rise * .26),
                        new Point(origin.X + w, origin.Y), true, false);
                }
                dc.DrawGeometry(Brush(layer.Tint, layer.Alpha * envelope), null, shape);
            }
            for (int i = 0; i < 6; i++)
            {
                double t = (p * 1.4 + i / 6d) % 1;
                double x = origin.X + Math.Sin(i * 7.1 + cue.Cycle) * 27 * scale * t;
                double y = origin.Y - h * (.38 + .62 * t);
                Line(new Point(x, y + 13 * scale), new Point(x + bend * .10, y), i % 2 == 0 ? Gold : Orange, 180 * envelope * (1 - t), 1.7);
            }
        }
        void Burst(double side, double rise, double delay, Color tint, int rays)
        {
            double t = Math.Clamp((p - delay) / (1 - delay), 0, 1);
            if (t <= 0 || t >= 1) return;
            double e = Math.Sin(Math.PI * t) * cue.Intensity;
            var origin = Place(side, rise);
            double travel = (12 + 155 * Math.Sqrt(t)) * scale;
            Glow(origin, tint, 45 * e, 35 * e, 125 * e);
            for (int i = 0; i < rays; i++)
            {
                double a = i * Math.Tau / rays + cue.Cycle * .23;
                double r = travel * (.66 + .34 * Math.Sin(i * 2.1 + cue.Cycle) * Math.Sin(i * 2.1 + cue.Cycle));
                var tip = new Point(origin.X + Math.Cos(a) * r, origin.Y + Math.Sin(a) * r + 42 * scale * t * t);
                var tail = new Point(origin.X + Math.Cos(a) * (r - 24 * scale), origin.Y + Math.Sin(a) * (r - 24 * scale) + 34 * scale * t * t);
                Line(tail, tip, i % 3 == 0 ? WhiteHot : i % 3 == 1 ? tint : Gold, 205 * e, 1.8 + (i % 3) * .6);
                dc.DrawEllipse(Brush(tint, 130 * e), null, tip, 2.3 * scale, 2.3 * scale);
            }
        }
        void Comets()
        {
            for (int side = -1; side <= 1; side += 2)
            for (int i = 0; i < 9; i++)
            {
                double t = Math.Clamp((p - i * .045) / .62, 0, 1);
                if (t <= 0 || t >= 1) continue;
                var from = Place(side * (.8 - i * .019), 0);
                var to = Place(-side * (.38 + i * .04), 170 + (i % 4) * 41);
                Point At(double n) => new(from.X + (to.X - from.X) * n, from.Y + (to.Y - from.Y) * n - 70 * scale * Math.Sin(Math.PI * n));
                var tip = At(t); var tail = At(Math.Max(0, t - .15));
                double e = Math.Sin(Math.PI * t) * envelope;
                Line(tail, tip, i % 2 == 0 ? Violet : Orange, 120 * e, 8);
                Line(tail, tip, i % 2 == 0 ? Gold : WhiteHot, 205 * e, 2.2);
                Glow(tip, i % 2 == 0 ? Violet : Gold, 10, 10, 90 * e);
            }
        }
        void Rings()
        {
            foreach (int side in new[] { -1, 1 })
            for (int i = 0; i < 3; i++)
            {
                double t = Math.Clamp((p - i * .13) / (.97 - i * .13), 0, 1);
                if (t <= 0 || t >= 1) continue;
                var origin = Place(side * .42, 154 + i * 19);
                double r = (12 + 150 * t) * scale;
                double fade = Math.Sin(Math.PI * t) * envelope;
                dc.DrawEllipse(null, new Pen(Brush(i == 0 ? Red : i == 1 ? Orange : Violet, 172 * fade), (6 - i * 1.5) * scale),
                    origin, r, r * .72);
            }
            Burst(-.55, 150, .12, Red, 12);
            Burst(.55, 180, .20, Violet, 12);
        }
        void Rain()
        {
            for (int i = 0; i < 36; i++)
            {
                double t = (p * 1.35 + i * .173) % 1;
                double side = Math.Sin(i * 3.31 + cue.Cycle) * .92;
                var head = Place(side + .095 * Math.Sin(i + t * 3), 310 - 300 * t * t);
                var tail = new Point(head.X - 9 * scale, head.Y - (19 + 24 * t) * scale);
                double e = Math.Sin(Math.PI * t) * envelope;
                Line(tail, head, i % 3 == 0 ? Red : i % 3 == 1 ? Orange : Gold, 182 * e, 1.7 + (i % 3) * .45);
            }
        }
        void Lightning(double side, double delay, double strength)
        {
            double t = Math.Clamp((p - delay) / (1 - delay), 0, 1);
            if (t <= 0 || t >= 1) return;
            double e = Math.Pow(Math.Sin(Math.PI * t), .55) * envelope * strength;
            var start = Place(side * .48, 405);
            var ground = Place(side * .84, 4);
            // Stable jagged silhouette over the lifetime of the strike; no strobing or screen-wide flash.
            var points = new Point[10];
            points[0] = start; points[^1] = ground;
            for (int i = 1; i < points.Length - 1; i++)
            {
                double n = i / (double)(points.Length - 1);
                double zigzag = Math.Sin(i * 9.83 + cue.Cycle * 3.17 + side) * (24 + 12 * Math.Sin(n * Math.PI)) * scale;
                points[i] = new Point(start.X + (ground.X - start.X) * n + zigzag, start.Y + (ground.Y - start.Y) * n);
            }
            var blue = Color.FromRgb(99, 137, 255);
            var electric = Color.FromRgb(201, 222, 255);
            int reached = Math.Clamp((int)Math.Ceiling(t * 35), 1, points.Length - 1);
            for (int i = 0; i < reached; i++)
            {
                Line(points[i], points[i + 1], Violet, 85 * e, 15);
                Line(points[i], points[i + 1], blue, 165 * e, 6);
                Line(points[i], points[i + 1], electric, 230 * e, 1.9);
                if (i is not (2 or 4 or 6)) continue;
                int branchSide = i % 4 == 0 ? 1 : -1;
                Point prev = points[i];
                for (int j = 1; j <= 3; j++)
                {
                    var next = new Point(points[i].X + branchSide * (j * 21 + Math.Sin(j * 5 + cue.Cycle) * 9) * scale,
                        points[i].Y + (j * 24 + Math.Sin(j * 5 + i) * 8) * scale);
                    Line(prev, next, Violet, 65 * e, 8);
                    Line(prev, next, blue, 150 * e, 2.6);
                    Line(prev, next, electric, 180 * e, .9);
                    prev = next;
                }
            }
            if (reached == points.Length - 1)
            {
                Glow(ground, blue, 39 * e, 13 * e, 120 * e);
                for (int i = 0; i < 9; i++)
                {
                    double a = Math.PI * i / 8;
                    var tip = new Point(ground.X + Math.Cos(a) * (12 + 52 * t) * scale, ground.Y - Math.Sin(a) * (12 + 30 * t) * scale);
                    var tail = new Point(ground.X + Math.Cos(a) * 12 * scale, ground.Y - Math.Sin(a) * 10 * scale);
                    Line(tail, tip, i % 2 == 0 ? electric : blue, 150 * e, 1.8);
                }
            }
        }
        void Surprise(PyroAccent accent)
        {
            double t = accent.Progress, e = Math.Sin(Math.PI * t) * accent.Intensity;
            double side = (accent.Seed % 2 == 0 ? -1 : 1) * (.45 + (accent.Seed % 4) * .12);
            double rise = 45 + (accent.Seed % 3) * 62;
            var centerPoint = Place(side, rise);
            var smoke = Color.FromRgb(105, 67, 115);
            var soot = Color.FromRgb(55, 32, 58);
            var redHot = Color.FromRgb(255, 65, 25);
            Point Offset(double x, double y) => new(centerPoint.X + x * scale, centerPoint.Y + y * scale);
            void Smoke()
            {
                double spread = 13 + 43 * t;
                for (int j = 0; j < 7; j++)
                {
                    double a = j * Math.Tau / 7 + accent.Seed;
                    var at = Offset(Math.Cos(a) * spread, Math.Sin(a) * spread * .66 - 36 * t);
                    Glow(at, j % 2 == 0 ? smoke : soot, 25 + 13 * t, 20 + 8 * t, 115 * e);
                }
            }
            void Pop(bool fire)
            {
                Smoke();
                // A confined expanding cloud with several hot lobes and a ring of sparks.
                double burst = Math.Sin(Math.PI * Math.Min(1, t * 1.3)) * accent.Intensity;
                Glow(centerPoint, fire ? redHot : Violet, 55 * burst, 42 * burst, 135 * burst);
                for (int i = 0; i < 6; i++)
                {
                    double angle = i * Math.PI / 3 + accent.Seed * .7;
                    var at = Offset(Math.Cos(angle) * (12 + 38 * t), Math.Sin(angle) * (12 + 33 * t));
                    Glow(at, fire ? (i % 2 == 0 ? Gold : Orange) : (i % 2 == 0 ? Violet : Red), 23 * burst, 19 * burst, 175 * burst);
                }
                Glow(centerPoint, fire ? WhiteHot : Color.FromRgb(232, 162, 255), 24 * burst, 20 * burst, 180 * burst);
                double radius = (18 + 94 * t) * scale;
                dc.DrawEllipse(null, new Pen(Brush(fire ? Orange : Violet, 130 * e), 2.4 * scale), centerPoint, radius, radius * .72);
                for (int i = 0; i < 15; i++)
                {
                    double a = i * Math.Tau / 15 + accent.Seed;
                    double r = 28 + 84 * t;
                    var head = Offset(Math.Cos(a) * r, Math.Sin(a) * r + 30 * t * t);
                    var tail = Offset(Math.Cos(a) * (r - 17), Math.Sin(a) * (r - 17) + 22 * t * t);
                    Line(tail, head, fire ? (i % 3 == 0 ? Red : Gold) : Violet, 185 * e, 1.7);
                }
            }
            switch (accent.Kind)
            {
                case EvilSurprise.Hellfire: Pop(true); break;
                case EvilSurprise.SmokeBomb: Pop(false); break;
                case EvilSurprise.Skull:
                    centerPoint = Offset(0, -24 * t);
                    Glow(centerPoint, Violet, 57, 52, 105 * e);
                    var skull = Brush(Color.FromRgb(237, 217, 235), 190 * e);
                    var eye = Brush(Color.FromRgb(77, 18, 72), 230 * e);
                    dc.DrawEllipse(skull, new Pen(Brush(Red, 150 * e), 1.5 * scale), Offset(0, -7), 27 * scale, 25 * scale);
                    dc.DrawRoundedRectangle(skull, null, new Rect(Offset(-15, 8), new Size(30 * scale, 21 * scale)), 5 * scale, 5 * scale);
                    dc.DrawEllipse(eye, null, Offset(-11, -4), 7.5 * scale, 9 * scale);
                    dc.DrawEllipse(eye, null, Offset(11, -4), 7.5 * scale, 9 * scale);
                    dc.DrawEllipse(Brush(Violet, 165 * e), null, Offset(-11, -4), 3 * scale, 3 * scale);
                    dc.DrawEllipse(Brush(Violet, 165 * e), null, Offset(11, -4), 3 * scale, 3 * scale);
                    dc.DrawEllipse(eye, null, Offset(0, 8), 3 * scale, 4 * scale);
                    for (int i = -2; i <= 2; i++) Line(Offset(i * 5, 19), Offset(i * 5, 28), soot, 145 * e, .8);
                    break;
                case EvilSurprise.Bats:
                    for (int i = 0; i < 5; i++)
                    {
                        double x = (i - 2) * (22 + 50 * t);
                        double y = -18 - (i % 3) * 21 - 70 * t;
                        double flap = 6 + 13 * Math.Sin(t * Math.PI * 4 + i);
                        var at = Offset(x, y);
                        var bat = new StreamGeometry();
                        using (var shape = bat.Open())
                        {
                            shape.BeginFigure(new Point(at.X, at.Y - 5 * scale), true, true);
                            shape.LineTo(new Point(at.X - 5 * scale, at.Y - 11 * scale), true, false);
                            shape.LineTo(new Point(at.X - 6 * scale, at.Y - 1 * scale), true, false);
                            shape.LineTo(new Point(at.X - 25 * scale, at.Y - flap * scale), true, false);
                            shape.QuadraticBezierTo(new Point(at.X - 14 * scale, at.Y + 4 * scale), new Point(at.X - 13 * scale, at.Y + 9 * scale), true, false);
                            shape.QuadraticBezierTo(new Point(at.X - 6 * scale, at.Y + 4 * scale), new Point(at.X, at.Y + 11 * scale), true, false);
                            shape.QuadraticBezierTo(new Point(at.X + 6 * scale, at.Y + 4 * scale), new Point(at.X + 13 * scale, at.Y + 9 * scale), true, false);
                            shape.QuadraticBezierTo(new Point(at.X + 14 * scale, at.Y + 4 * scale), new Point(at.X + 25 * scale, at.Y - flap * scale), true, false);
                            shape.LineTo(new Point(at.X + 6 * scale, at.Y - 1 * scale), true, false);
                            shape.LineTo(new Point(at.X + 5 * scale, at.Y - 11 * scale), true, false);
                        }
                        dc.DrawGeometry(Brush(Color.FromRgb(44, 15, 58), 220 * e), new Pen(Brush(Violet, 200 * e), 1.1 * scale), bat);
                    }
                    break;
                case EvilSurprise.DarkMagic:
                    double ring = (24 + 38 * t) * scale;
                    Glow(centerPoint, Violet, 70, 70, 90 * e);
                    dc.DrawEllipse(null, new Pen(Brush(Violet, 200 * e), 2 * scale), centerPoint, ring, ring);
                    dc.DrawEllipse(null, new Pen(Brush(Red, 150 * e), 1.1 * scale), centerPoint, ring * .76, ring * .76);
                    // Original angular sigil: rotating diamonds and eight small arcane ticks.
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.Tau / 8 + t * Math.PI * .7;
                        Point On(double r, double angle) => new(centerPoint.X + Math.Cos(angle) * r, centerPoint.Y + Math.Sin(angle) * r);
                        Line(On(ring * .87, a), On(ring * 1.12, a), i % 2 == 0 ? Red : Violet, 185 * e, 2);
                        if (i % 2 == 0) Line(On(ring * .72, a), On(ring * .72, a + Math.PI / 2), Gold, 130 * e, 1);
                    }
                    break;
            }
        }
        if (cue.MainActive) switch (cue.Pattern)
        {
            case PyroPattern.Inferno:
                Flame(-.80, .82, 0); Flame(-.42, 1, 1.7); Flame(.42, 1, 3.1); Flame(.80, .82, 4.2); break;
            case PyroPattern.AerialBurst:
                Burst(-.55, 235, .03, Red, 22); Burst(.55, 255, .14, Violet, 22); break;
            case PyroPattern.CrossComets: Comets(); break;
            case PyroPattern.Shockwave: Rings(); break;
            case PyroPattern.EmberRain: Rain(); Flame(-.82, .62, 1); Flame(.82, .62, 3); break;
            case PyroPattern.Lightning:
                Lightning(-.78, 0, 1); Lightning(.78, .19, 1); break;
            case PyroPattern.Finale:
                Flame(-.85, .95, 0); Flame(.85, .95, 3);
                Lightning(-.70, .24, .72); Lightning(.70, .36, .72);
                Burst(-.44, 225, .02, Orange, 24); Burst(.44, 255, .12, Red, 24); break;
        }
        if (cue.Accent.Active) Surprise(cue.Accent);
        dc.Pop();
    }
}
