using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NeuroPet.Core;

public static class DiaryCard
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public static string Save(string folder, DateOnly date, BitmapSource image, bool anniversary) =>
        PetPhoto.SavePng(folder, image, $"{(anniversary ? "Anniversary" : "Diary")}-{date:yyyy-MM-dd}");

    public static BitmapSource Draw(PetJournal journal, DateOnly date, string quote, string speaker,
        BitmapSource portrait, bool anniversary)
    {
        const int width = 376;
        var rows = journal.CardRows(date);
        var ink = Brush("#472F41");
        var accent = Brush("#AD3856");
        var muted = Brush("#814E58");
        var border = Brush("#EFD5C7");
        static SolidColorBrush Brush(string rgb) => new((Color)ColorConverter.ConvertFromString(rgb));
        static FormattedText Text(string value, double size, Brush color, bool bold = false, bool serif = false) =>
            new(value, English, FlowDirection.LeftToRight, new Typeface(new FontFamily(serif ? "Georgia" : "Segoe UI"),
                FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, color, 1);

        var message = Text(quote, 14, ink);
        message.MaxTextWidth = 274;
        int quoteHeight = (int)Math.Ceiling(message.Height) + 46;
        int body = anniversary ? 147 : 105 + rows.Count * 24;
        int artHeight = anniversary ? 183 : 127;
        int height = body + quoteHeight + artHeight + 33;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            void Center(FormattedText line, double y) => dc.DrawText(line, new Point((width - line.Width) / 2, y));
            void Spark(double x, double y, double radius, Brush color)
            {
                var shape = new StreamGeometry();
                using (var draw = shape.Open())
                {
                    draw.BeginFigure(new Point(x, y - radius), true, true);
                    for (int i = 1; i < 8; i++)
                    {
                        double r = i % 2 == 0 ? radius : .34 * radius;
                        draw.LineTo(new Point(x + r * Math.Sin(i * Math.PI / 4), y - r * Math.Cos(i * Math.PI / 4)), true, true);
                    }
                }
                dc.DrawGeometry(color, null, shape);
            }

            dc.DrawRoundedRectangle(Brush("#EBCABA"), null, new Rect(8, 10, 360, height - 15), 18, 18);
            dc.DrawRoundedRectangle(Brush("#FFFAF0"), new Pen(border, 1), new Rect(8, 6, 360, height - 16), 18, 18);
            dc.DrawText(Text(anniversary ? "ANNIVERSARY" : "PET DIARY", 11, accent, true), new Point(34, 26));
            var stamp = Text(date.ToString("dddd, MMM d, yyyy", English), 11, muted);
            dc.DrawText(stamp, new Point(width - 34 - stamp.Width, 26));
            dc.DrawLine(new Pen(border, 1), new Point(34, 49), new Point(width - 34, 49));
            int day = journal.DayNumber(date);
            Center(Text(anniversary ? $"Day {day}" : $"Day {day} together", anniversary ? 42 : 23, accent, true, true), 59);
            if (anniversary)
                Center(Text("Together since " + journal.FirstDay.ToString("MMMM d, yyyy", English), 13, muted), 113);
            else
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    int y = 94 + i * 24;
                    var row = rows[i];
                    dc.DrawText(Text(row.Label, 13, ink), new Point(39, y));
                    var count = Text(row.Value, 13, accent, true);
                    dc.DrawText(count, new Point(width - 39 - count.Width, y));
                    dc.DrawLine(new Pen(border, .65), new Point(39, y + 21), new Point(width - 39, y + 21));
                }
            }
            dc.DrawRoundedRectangle(Brush("#FBE9E3"), null, new Rect(32, body, width - 64, quoteHeight), 12, 12);
            dc.DrawText(Text(speaker, 11, accent, true), new Point(50, body + 10));
            dc.DrawText(message, new Point(50, body + 27));
            double zoom = Math.Min(artHeight / portrait.Height, 280 / portrait.Width);
            double w = portrait.Width * zoom, h = portrait.Height * zoom;
            double foot = height - 23;
            dc.DrawEllipse(Brush("#F3DFD7"), null, new Point(width / 2, foot - 5), w * .44, 6);
            dc.DrawImage(portrait, new Rect((width - w) / 2, foot - h, w, h));
            Spark(50, foot - artHeight * .58, 8, Brush("#DD9D45"));
            Spark(63, foot - artHeight * .42, 4, accent);
            Spark(327, foot - artHeight * .35, 7, accent);
            Spark(314, foot - artHeight * .55, 4, Brush("#DD9D45"));
        }
        var bitmap = new RenderTargetBitmap(width * 3, height * 3, 288, 288, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
