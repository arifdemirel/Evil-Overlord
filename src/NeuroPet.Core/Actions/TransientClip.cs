using System.IO;
using System.Windows;
using System.Xml;
using System.Xml.Linq;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// A bounded, noninteractive timeline. No JavaScript, new pets or persistent state.
public sealed class TransientClip
{
    private const int MaxTicks = 750;
    private readonly record struct Pose(ImagePair Image, Point? Anchor, Vector Speed, bool Flipped, Vector Offset);
    private readonly Pose[] _ticks;
    private readonly Vector[] _offsets;

    private TransientClip(List<Pose> ticks)
    {
        _ticks = ticks.ToArray();
        _offsets = new Vector[_ticks.Length];
        for (int i = 1; i < _ticks.Length; i++)
        {
            var step = _ticks[i - 1];
            _offsets[i] = _offsets[i - 1] + new Vector(step.Flipped ? -step.Speed.X : step.Speed.X, step.Speed.Y);
        }
    }

    public double Seconds => _ticks.Length / 25d;
    private int Index(double t) => Math.Clamp((int)(t * 25), 0, _ticks.Length - 1);
    public ImagePair At(double t) => _ticks[Index(t)].Image;
    public bool FacesRight(double t, bool initial) => initial != _ticks[Index(t)].Flipped;

    public Point TopLeft(Point origin, double t, bool right, double scale, int width, int height)
    {
        int i = Index(t);
        var anchor = _ticks[i].Anchor ?? new Point(width / 2d, height);
        var delta = _offsets[i];
        double left = FacesRight(t, right) ? anchor.X - width : -anchor.X;
        return origin + (_ticks[i].Offset + new Vector(left + (right ? -delta.X : delta.X), delta.Y - anchor.Y)) * scale;
    }

    internal static TransientClip? Load(string folder, FrameMode mode, string name, bool right, EffectScene scene)
    {
        try
        {
            var definitions = new Dictionary<string, XElement>(StringComparer.Ordinal);
            void Read(string file)
            {
                var path = FrameSet.Configuration(folder, file);
                if (!File.Exists(path)) return;
                using var reader = XmlReader.Create(path, new XmlReaderSettings {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16_000_000 });
                var root = XDocument.Load(reader).Root;
                if (root == null) return;
                var ns = root.Name.Namespace;
                foreach (var node in root.Elements(ns + "ActionList").Elements(ns + "Action"))
                    if ((string?)node.Attribute("Name") is { } key) definitions.TryAdd(key, node);
            }
            if (mode == FrameMode.Original || mode == FrameMode.WalkingOnly && name is not ("Walk" or "Run"))
                Read("actions_original.xml");
            if (!definitions.ContainsKey(name) || definitions[name].Element(definitions[name].Name.Namespace + "Animation") == null)
                Read("actions.xml");
            return Compile(folder, definitions, name, right, scene);
        }
        catch (Exception ex) when (ex is IOException or XmlException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        { return null; }
    }

    internal static TransientClip? Compile(string folder, IReadOnlyDictionary<string, XElement> definitions, string name, bool right, EffectScene scene = default)
    {
        if (!definitions.TryGetValue(name, out var first)) return null;
        var ticks = new List<Pose>();
        var path = new HashSet<XElement>();
        var art = new Dictionary<string, ImagePair>(StringComparer.OrdinalIgnoreCase);
        int budget = 256;
        bool facing = right, finished = false;
        Vector offset = default;
        bool Enabled(XElement x) => x.Attribute("Condition") is not { } c ||
            scene.Value(c.Value, facing) is double value && value != 0;
        int Ticks(XElement x, int fallback) => scene.Value((string?)x.Attribute("Duration"), facing) is > 0 and var n
            ? (int)Math.Clamp(n, 1, MaxTicks) : fallback;
        static Point? Pair(string? text, int limit)
        {
            if (text?.Split(',') is not [var x, var y] || !int.TryParse(x, out int a) || !int.TryParse(y, out int b)
                || a < -limit || a > limit || b < -limit || b > limit) return null;
            return new Point(a, b);
        }
        bool Append(XElement x)
        {
            if (ticks.Count >= MaxTicks) return true;
            if (--budget < 0 || path.Count >= 24 || !path.Add(x)) return false;
            int start = ticks.Count;
            var ns = x.Name.Namespace;
            XElement targetNode = x;
            if (x.Name.LocalName == "ActionReference" && (string?)x.Attribute("Name") is { } reference &&
                definitions.TryGetValue(reference, out var referenced)) targetNode = referenced;
            string? kind = (string?)targetNode.Attribute("Class");
            if (kind is "com.group_finity.mascot.action.Look" or "com.group_finity.mascot.action.Offset"
                or "com.group_finity.mascot.action.SelfDestruct")
            {
                double? Param(string key) => scene.Value((string?)x.Attribute(key) ?? (string?)targetNode.Attribute(key), facing);
                if (kind.EndsWith(".Look")) facing = Param("LookRight") is double side ? side != 0 : !facing;
                else if (kind.EndsWith(".Offset"))
                    offset += new Vector(Math.Clamp(Param("X") ?? 0, -512, 512), Math.Clamp(Param("Y") ?? 0, -512, 512));
                else finished = true;
                path.Remove(x);
                return true;
            }
            if (x.Name.LocalName == "ActionReference")
            {
                if ((string?)x.Attribute("Name") is not { } target || !definitions.TryGetValue(target, out var next) ||
                    !Enabled(next) || !Append(next)) return false;
            }
            else if ((string?)x.Attribute("Type") is "Select" or "Sequence")
            {
                foreach (var child in x.Elements().Where(c => c.Name.LocalName is "Action" or "ActionReference"))
                {
                    if (!Enabled(child)) continue;
                    if (!Append(child)) return false;
                    if (finished || (string?)x.Attribute("Type") == "Select" || ticks.Count >= MaxTicks) break;
                }
            }
            else
            {
                var animation = x.Elements(ns + "Animation").FirstOrDefault(Enabled);
                if (animation == null) return false;
                foreach (var pose in animation.Elements(ns + "Pose"))
                {
                    string file = Path.GetFileName((string?)pose.Attribute("Image") ?? "");
                    if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
                    if (!art.TryGetValue(file, out var pair))
                    {
                        string full = Path.Combine(folder, file);
                        if (art.Count >= 256 || !File.Exists(full)) return false;
                        art[file] = pair = ImagePair.Shared(full, null);
                    }
                    var velocity = Pair((string?)pose.Attribute("Velocity"), 100) ?? default;
                    var tick = new Pose(pair, Pair((string?)pose.Attribute("ImageAnchor"), 4096), new Vector(velocity.X, velocity.Y), facing != right, offset);
                    int duration = Ticks(pose, 1);
                    while (duration-- > 0 && ticks.Count < MaxTicks) ticks.Add(tick);
                    if (ticks.Count >= MaxTicks) break;
                }
            }
            path.Remove(x);
            int length = ticks.Count - start;
            if (length == 0) return finished || x.HasElements;
            int span = Ticks(x, 0);
            if (!finished && span > 0)
            {
                int stop = Math.Min(MaxTicks, start + Math.Min(MaxTicks, span));
                if (ticks.Count > stop) ticks.RemoveRange(stop, ticks.Count - stop);
                while (ticks.Count < stop) ticks.Add(ticks[ticks.Count - length]);
            }
            return true;
        }
        if (!Enabled(first) || !Append(first) || ticks.Count == 0) return null;
        foreach (var image in art.Values) image.Preload();
        return new TransientClip(ticks);
    }
}
