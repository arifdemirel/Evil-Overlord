using System.Windows;

namespace NeuroPet.Core;

public sealed record PhotoFormation(Rect Finder, IReadOnlyList<PhotoFormation.Slot> Slots)
{
    public readonly record struct Slot(int Index, double X, bool Mirror);
    public static (double X, double Bottom, double Height) Sticker(string role, double width, double height)
    {
        double size = Math.Min(height * .46, width * .34);
        return (width * (role switch { "Neuron" => .17, "Eviling" => .83, _ => .5 }), height - size * .05, size);
    }

    public static PhotoFormation Arrange(Rect area, IReadOnlyList<(string Role, double X)> cast, double scale)
    {
        if (cast.Count == 0 || area.IsEmpty || !double.IsFinite(scale) || scale <= 0)
            throw new ArgumentException("Invalid photo group or screen.");

        // Position by proximity, then cue the poses in character order.
        var positions = Enumerable.Range(0, cast.Count).OrderBy(i => cast[i].X).ToList();
        int turtle = positions.FindIndex(i => cast[i].Role == "Tuteling");
        if (cast.Count is 2 or 3 && turtle >= 0)
        {
            int index = positions[turtle];
            positions.RemoveAt(turtle);
            positions.Insert(1, index);
        }
        double spacing = cast.Count == 3 && turtle >= 0 ? 43 : 86;
        double gap = Math.Min(spacing * scale, Math.Max(0, area.Width - 140 * scale) / Math.Max(1, cast.Count - 1));
        double span = gap * (cast.Count - 1);
        double margin = Math.Min(area.Width / 2, Math.Max(130 * scale, 70 * scale + span / 2));
        double center = Math.Clamp(cast.Average(p => p.X), area.Left + margin, area.Right - margin);
        double width = Math.Min(area.Width, Math.Max((cast.Count == 1 ? 150 : 260) * scale, span + 140 * scale));
        double height = Math.Min(area.Height, 175 * scale);
        var finder = new Rect(center - width / 2, area.Bottom - height, width, height);
        var slots = positions.Select((index, i) =>
        {
            double x = center - span / 2 + gap * i;
            return new Slot(index, x, x > center + .1 && cast[index].Role != "Tuteling");
        }).OrderBy(slot => cast[slot.Index].Role switch { "Neuron" => 0, "Eviling" => 1, "Tuteling" => 3, _ => 2 });
        return new PhotoFormation(finder, slots.ToArray());
    }
}
