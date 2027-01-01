using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using NeuroPet.Core.Image;

namespace NeuroPet.Core;

/// <summary>Renders the supplied wear.tsv placements in unmirrored sprite coordinates.
/// The pet renderer mirrors the finished layers together. See NeuroPet Wear.java.</summary>
public sealed class Wardrobe
{
    private record Placement(double X, double Y, double Degrees, double NeckX, double NeckY);
    private readonly Dictionary<string, Placement> _placements = new();
    private readonly Dictionary<string, MascotImage?> _art = new();
    private readonly string _directory;
    public static readonly string[] Choices = { "auto", "none", "santa", "nightcap", "party", "scarf", "lunar", "beanie", "pumpkin", "heart" };

    public Wardrobe(string pack)
    {
        _directory = Path.Combine(pack, "ui", "wear");
        var table = Path.Combine(pack, "source", "resources", "wear.tsv");
        using var updated = typeof(Wardrobe).Assembly.GetManifestResourceStream("NeuroPet.wear.tsv");
        if (updated == null && !File.Exists(table)) return;
        using var input = new StreamReader(updated ?? File.OpenRead(table));
        while (input.ReadLine() is string row)
        {
            if (row.StartsWith('#')) continue;
            var fields = row.Split('\t');
            if (fields.Length < 6) continue;
            var numbers = new double[5];
            bool valid = true;
            for (int i = 0; i < numbers.Length; i++)
                valid &= double.TryParse(fields[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])
                    && double.IsFinite(numbers[i]);
            if (valid) _placements[fields[0]] = new(numbers[0], numbers[1], numbers[2], numbers[3], numbers[4]);
        }
    }

    internal static bool LunarHoliday(DateTime date)
    {
        if (date.Month > 2 || date.Year is < 1902 or > 2099) return false;
        var start = new ChineseLunisolarCalendar().ToDateTime(date.Year, 1, 1, 0, 0, 0, 0);
        return date >= start.AddHours(-8) && date < start.AddDays(5);
    }

    public static string Automatic(DateTime date, bool sleeping)
    {
        if (sleeping) return "nightcap";
        int day = date.Month * 100 + date.Day;
        if (day is >= 1218 and <= 1226) return "santa";
        if (day is 1231 or 101) return "party";
        if (LunarHoliday(date)) return "lunar";
        if (day == 214) return "heart";
        return day is >= 1025 and <= 1031 ? "pumpkin" : "none";
    }

    public DrawingImage? Umbrella(string character, string frame)
    {
        var key = character.Replace(" Classic", "", StringComparison.Ordinal) + "/" + frame;
        if (character == "Tuteling" || !_placements.TryGetValue(key, out var h) || Math.Abs(h.Degrees) > 32 || _placements.ContainsKey(key + "#b")) return null;
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            double k = character == "Tuteling" ? .72 : 1;
            dc.PushTransform(new TranslateTransform(h.X, h.Y));
            dc.PushTransform(new ScaleTransform(k, k));
            var edge = new Pen(Brushes.MidnightBlue, 2);
            dc.DrawLine(new Pen(Brushes.DarkSlateBlue, 3), new Point(-40,-54), new Point(-40,34));
            dc.DrawGeometry(null, new Pen(Brushes.DeepPink, 4), System.Windows.Media.Geometry.Parse("M-40,31 C-40,47 -57,47 -57,34"));
            dc.DrawGeometry(Brushes.MediumPurple, edge, System.Windows.Media.Geometry.Parse(
                "M-99,-13 Q-88,-51 -40,-51 Q8,-51 19,-13 Q4,-22 -10,-13 Q-25,-22 -40,-13 Q-55,-22 -70,-13 Q-85,-22 -99,-13 Z"));
            dc.DrawGeometry(Brushes.HotPink, edge, System.Windows.Media.Geometry.Parse(
                "M-70,-13 Q-65,-47 -40,-51 L-40,-13 Q-55,-22 -70,-13 Z M-40,-51 Q8,-51 19,-13 Q4,-22 -10,-13 Q-14,-44 -40,-51 Z"));
            dc.DrawEllipse(Brushes.Gold, edge, new Point(-40,-52), 3,3);
            dc.Pop(); dc.Pop();
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    internal (double X, double Y, double Angle)? PlacementFor(string key) =>
        _placements.TryGetValue(key, out var value) ? (value.X, value.Y, value.Degrees) : null;

    public DrawingImage? Overlay(string character, string frame, string front, string? behind = null)
    {
        if (front is "none" or "auto" && behind is null or "none" or "auto") return null;
        bool turtle = character == "Tuteling";
        var key = character.Replace(" Classic", "", StringComparison.Ordinal) + "/" + frame;
        if (!_placements.ContainsKey(key) && !_placements.ContainsKey(key + "#b")) return null;
        var group = new DrawingGroup();
        using (var draw = group.Open())
        {
            foreach (string layer in new[] { key + "#b", key })
            {
                string item = layer == key ? front : behind ?? front;
                if (item is "none" or "auto" || !Choices.Contains(item) || !_placements.TryGetValue(layer, out var h) ||
                    item == "scarf" && (turtle || h.NeckY == 0)) continue;
                if (!_art.TryGetValue(item, out var art))
                {
                    string file = Path.Combine(_directory, item + ".png");
                    // The pack is fixed for the lifetime of this wardrobe.
                    // A missing holiday hat must not hit disk on every pose.
                    _art[item] = art = File.Exists(file) ? new ImagePair(file, null).Get(false) : null;
                }
                if (art == null) continue;
                double size = turtle ? 0.56 : 1;
                draw.PushTransform(new TranslateTransform(h.X, h.Y));
                draw.PushTransform(new RotateTransform(h.Degrees));
                if (item == "lunar")
                {
                    foreach (int side in new[] { -1, 1 })
                    {
                        draw.PushTransform(new TranslateTransform(side * (turtle ? 27 : 30) * size, 8 * size));
                        draw.PushTransform(new RotateTransform(-0.7 * h.Degrees));
                        draw.PushTransform(new ScaleTransform(-side * size / 6, size / 6));
                        draw.DrawImage(art.Source, new Rect(-art.Width / 2d, -24, art.Width, art.Height));
                        draw.Pop(); draw.Pop(); draw.Pop();
                    }
                }
                else
                {
                    (double x, double y, double tilt, double down) fit = turtle ? item switch
                    {
                        "santa" => (262d, 329, 7, 4),
                        "nightcap" => (264, 334, 7.2, 5),
                        "party" => (189, 292, 7.6, 1),
                        "beanie" => (265, 367, 7, 5),
                        "pumpkin" => (263, 368, 6.5, 5),
                        _ => (260, 354, 4.8, 7)
                    } : (art.Width / 2d, item == "scarf" ? 192 : 276, 0, 0);
                    draw.PushTransform(item == "scarf"
                        ? new TranslateTransform(h.NeckX, h.NeckY)
                        : new TranslateTransform(0, fit.down));
                    draw.PushTransform(new RotateTransform(-fit.tilt));
                    draw.PushTransform(new ScaleTransform(size / 6, size / 6));
                    draw.DrawImage(art.Source, new Rect(-fit.x, -fit.y, art.Width, art.Height));
                    draw.Pop(); draw.Pop(); draw.Pop();
                }
                draw.Pop(); draw.Pop();
            }
        }
        if (group.Bounds.IsEmpty) return null;
        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }
}
