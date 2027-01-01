using System.Drawing;
using System.Globalization;
using Screen = System.Windows.Forms.Screen;

namespace NeuroPet.App;

// Persist Java's primary/geometry keys. Older Windows profiles used device names,
// which Windows can reassign when displays are removed or reconnected.
internal readonly record struct MonitorLayout(string Device, Rectangle Bounds, bool Primary)
{
    internal static MonitorLayout From(Screen s) => new(s.DeviceName, s.Bounds, s.Primary);
    internal string Key => Primary ? "main" :
        FormattableString.Invariant($"{Bounds.X},{Bounds.Y},{Bounds.Width},{Bounds.Height}");

    internal static Screen? Resolve(string? key, Screen[] screens)
    {
        if (string.IsNullOrEmpty(key) || key == "any") return null;
        int index = Find(key, Array.ConvertAll(screens, From));
        return index < 0 ? null : screens[index];
    }

    internal static int Find(string? key, MonitorLayout[] displays)
    {
        if (displays.Length == 0 || string.IsNullOrEmpty(key) || key == "any") return -1;
        int primary = Math.Max(0, Array.FindIndex(displays, d => d.Primary));
        if (key == "main") return primary;
        int legacy = Array.FindIndex(displays, d => string.Equals(d.Device, key, StringComparison.OrdinalIgnoreCase));
        if (legacy >= 0) return legacy;
        var fields = key.Split(',');
        Span<int> values = stackalloc int[4];
        if (fields.Length < 4) return primary;
        for (int i = 0; i < values.Length; i++)
            if (!int.TryParse(fields[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i])) return primary;
        var saved = new Rectangle(values[0], values[1], values[2], values[3]);
        int best = primary;
        double most = .5;
        for (int i = 0; i < displays.Length; i++)
        {
            if (displays[i].Primary) continue;
            var bounds = displays[i].Bounds;
            if (saved.Location == bounds.Location) return i;
            var overlap = Rectangle.Intersect(saved, bounds);
            if (overlap.Width <= 0 || overlap.Height <= 0) continue;
            double fraction = (double)overlap.Width * overlap.Height /
                Math.Min((double)saved.Width * saved.Height, (double)bounds.Width * bounds.Height);
            if (fraction > most) { most = fraction; best = i; }
        }
        return best;
    }
}
