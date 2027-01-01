using System.Windows.Media;
using NeuroPet.Core;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using Color = System.Windows.Media.Color;

namespace NeuroPet.App;

internal readonly record struct HeartMotion(double Offset, double Drift, double Size, double Tilt)
{
    internal static HeartMotion Create(Random random) =>
        new((random.NextDouble() - .5) * 74, (random.NextDouble() - .5) * 16,
            .8 + .5 * random.NextDouble(), (random.NextDouble() - .5) * .6 * 180 / Math.PI);

    // Hearts float in a fixed desktop area. Only the point on the head scales with the sprite.
    internal static Point Origin(Rect head, double width, double height, double scale, bool mirror)
    {
        head = HeadStroke.ScaledBounds(head, scale);
        head.Intersect(new Rect(0, 0, width, height));
        if (head.IsEmpty) return new Point(width / 2, height / 8);
        double center = head.Left + head.Width / 2;
        return new Point((int)(mirror ? width - center : center), Math.Max(head.Top, (int)height / 8));
    }

    internal (double X, double Y, double Size, double Angle, double Opacity) At(long elapsed)
    {
        double t = Math.Clamp(elapsed / 1200d, 0, 1);
        double size = t < .2 ? .4 + .66 * Math.Sin(t * 2.5 * Math.PI) : 1;
        return (Offset + Drift * t + 3 * Math.Sin(7 * t + Offset), -6 - 62 * t * (2 - t),
            Size * size, Tilt * (1 - .5 * t), Math.Min(1, (1 - t) / .4));
    }

    private static readonly DrawingImage Evil = Make(Color.FromRgb(230, 62, 78), Color.FromRgb(112, 14, 34));
    private static readonly DrawingImage Tutel = Make(Color.FromRgb(126, 206, 140), Color.FromRgb(38, 104, 62));
    private static readonly DrawingImage Neuro = Make(Color.FromRgb(255, 134, 176), Color.FromRgb(198, 42, 104));
    internal static DrawingImage Art(string account) => account switch
    {
        "Eviling" => Evil, "Tuteling" => Tutel, _ => Neuro
    };

    private static DrawingImage Make(Color fill, Color edge)
    {
        var group = new DrawingGroup();
        using (var drawing = group.Open())
        {
            var outline = new System.Windows.Media.Pen(new SolidColorBrush(edge), 1.5) { LineJoin = PenLineJoin.Round };
            drawing.DrawGeometry(new SolidColorBrush(fill), outline,
                Geometry.Parse("M10,19 C8,16 1,12 1,6 C1,0 8,0 10,4 C12,0 19,0 19,6 C19,12 12,16 10,19 Z"));
            drawing.DrawEllipse(new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)), null, new(5.5, 5.5), 1.7, 1.4);
        }
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }
}
