
// Discovers animation frames in the original asset layout:
//   img/{character}/{action}_hNN.png, {action}_xNN.png, {action}_NN.png
// Tries preferred action names in order and uses the first that has files.
using System.IO;
using System.Xml.Linq;
using System.Windows;
using System.Globalization;

namespace NeuroPet.Core.Image;

public sealed class FrameSet
{
    public string ActionName { get; }
    public IReadOnlyList<ImagePair> Frames { get; }

    private readonly Dictionary<string, ImagePair> _named;
    public ImagePair? Named(string name) => _named.TryGetValue(name, out var pair) ? pair : null;
    private FrameSet(string actionName, IReadOnlyList<ImagePair> frames, IReadOnlyList<string> files)
    {
        ActionName = actionName; Frames = frames;
        _named = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < files.Count; i++) _named[Path.GetFileNameWithoutExtension(files[i])] = frames[i];
    }
    // The original engine advances one XML duration unit every 40 ms.
    private int _warming;
    internal void WarmOnce()
    {
        if (Volatile.Read(ref _warming) != 0 || Interlocked.Exchange(ref _warming, 1) != 0) return;
        _ = Task.Run(() =>
        {
            foreach (var pair in Frames) pair.Preload();
        });
    }

    internal sealed record RoleMotion(int Walk, int Run, double[] Speeds);
    internal RoleMotion? Role { get; private set; }
    internal Actions.DanceTiming? Dance { get; private init; }
    private int[]? _ends;
    private double[]? _distance;
    private Vector[]? _motion;
    private Dictionary<ImagePair, Point>? _sharedAnchors;
    internal Point? SharedAnchor(ImagePair pair) =>
        _sharedAnchors != null && _sharedAnchors.TryGetValue(pair, out var anchor) ? anchor : null;
    internal readonly record struct Physics(double Gravity, double DragX, double DragY);
    internal Physics? Flight { get; private init; }
    internal Actions.TransientBirth? Effect { get; private init; }
    internal Actions.CloneBirth? Birth { get; private init; }

    private static Physics ReadPhysics(XElement action)
    {
        double Number(string key, double fallback, double max) =>
            double.TryParse((string?)action.Attribute(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) &&
            v >= 0 && v <= max ? v : fallback;
        // The spelling "Registance" is part of the original file format.
        return new(Number("Gravity", 2, 20), Number("RegistanceX", .05, 1), Number("RegistanceY", .1, 1));
    }

    // Signed cumulative offset of a non-looping pose sequence, before mirroring.
    internal Vector OffsetAt(double seconds)
    {
        if (_ends == null || _motion == null || seconds <= 0) return default;
        double tick = seconds * 25;
        if (tick >= _ends[^1]) return _motion[^1];
        int i = Array.BinarySearch(_ends, (int)tick + 1);
        if (i < 0) i = ~i;
        int start = i == 0 ? 0 : _ends[i - 1];
        return _motion[i] + (_motion[i + 1] - _motion[i]) * ((tick - start) / (_ends[i] - start));
    }
    internal FrameSet? ElevatedLanding { get; private set; }
    internal FrameSet? Descending { get; private set; }
    internal FrameSet? CatchPose { get; private set; }

    private FrameSet? LandingTail()
    {
        if (_ends == null || ActionName != "Bouncing") return null;
        int start = 0;
        for (int i = 0; i < Frames.Count; i++)
        {
            string name = Frames[i].Name;
            if (name is "shime18" or "shime19" or "18" or "19" ||
                name.Contains("_18_") || name.Contains("_19_") || name.Contains("_shime18_") || name.Contains("_shime19_"))
                start = i + 1;
        }
        if (start == Frames.Count) return null;
        int prefix = start == 0 ? 0 : _ends[start - 1];
        int extra = Math.Max(0, 10 - (_ends[^1] - prefix));
        var tail = Frames.Skip(start).ToArray();
        return new FrameSet("ElevatedLanding", tail, tail.Select(p => p.Name).ToArray())
        {
            _ends = _ends.Skip(start).Select(t => t - prefix + extra).ToArray()
        };
    }

    // Integrate XML velocities across frame boundaries. Keeping
    // cumulative distances per pose also preserves pauses in a crawl or trip.
    internal double Travel(double seconds, double fallback)
    {
        if (_distance == null || _ends == null) return seconds * fallback;
        double time = Math.Max(0, seconds * 25);
        int period = _ends[^1];
        double tick = time % period;
        int i = Array.BinarySearch(_ends, (int)tick + 1);
        if (i < 0) i = ~i;
        int start = i == 0 ? 0 : _ends[i - 1];
        return Math.Floor(time / period) * _distance[^1] + _distance[i] +
            (_distance[i + 1] - _distance[i]) * (tick - start) / (_ends[i] - start);
    }
    private int BiteStart, BiteLength, BitesEaten, BiteSnap;
    internal double StartOfBite(int n) => (BiteStart + (n - BitesEaten) * BiteLength) / 25d;
    internal bool Chewing(double seconds)
    {
        int frame = (int)(seconds * 25) - BiteStart;
        return BiteSnap > 0 && frame >= 0 && frame % BiteLength >= BiteSnap;
    }
    public int BiteAt(double seconds) => BiteLength == 0 ? -1 :
        Math.Clamp(((int)(seconds * 25) - BiteStart) / BiteLength + BitesEaten, BitesEaten, 4);
    public double Seconds => _ends == null ? Frames.Count / 6d : _ends[^1] / 25d;

    public ImagePair At(double seconds)
    {
        if (_ends == null) return Frames[(int)(seconds * 6) % Frames.Count];
        // Adding 40 ms repeatedly can leave a tick fractionally below its
        // integer boundary, e.g. 10.999999999999998 instead of 11.
        int tick = (int)(seconds * 25 + 1e-8) % _ends[^1];
        int index = Array.BinarySearch(_ends, tick + 1);
        return Frames[index < 0 ? ~index : index];
    }

    // Classic folders supply their own shime sprites but no XML. Share the
    // matching character's original timing and behavior definitions only.
    internal static string Configuration(string directory, string file)
    {
        var local = Path.Combine(directory, "conf", file);
        if (File.Exists(local)) return local;
        var folder = new DirectoryInfo(directory);
        if (folder.Parent == null || folder.Name is not ("Eviling Classic" or "Neuron Classic" or "Weuron Classic"))
            return local;
        return Path.Combine(folder.Parent.FullName, folder.Name[..^" Classic".Length], "conf",
            file == "actions.xml" ? "actions_original.xml" : file);
    }

    private static readonly Dictionary<string, WeakReference<IReadOnlyDictionary<string, FrameSet>>> Catalogs = new(StringComparer.OrdinalIgnoreCase);
    private static int _catalogInsertions;

    public static IReadOnlyDictionary<string, FrameSet> LoadActions(string directory, params string[] names)
        => LoadActions(directory, FrameMode.Smooth, names);

    public static IReadOnlyDictionary<string, FrameSet> LoadActions(string directory, FrameMode mode, params string[] names)
    {
        bool original = mode is FrameMode.Original or FrameMode.WalkingOnly;
        var path = Configuration(directory, original ? "actions_original.xml" : "actions.xml");
        if (original && !File.Exists(path)) path = Configuration(directory, "actions.xml");
        if (!File.Exists(path)) return new Dictionary<string, FrameSet>();
        string? extra = original && File.Exists(Path.Combine(directory, "conf", "actions.xml")) &&
            path.EndsWith("actions_original.xml") ? Path.Combine(directory, "conf", "actions.xml") : null;
        string key = mode + "\0" + Path.GetFullPath(directory) + "\0" + path + "\0" + File.GetLastWriteTimeUtc(path).Ticks +
            "\0" + (extra == null ? 0 : File.GetLastWriteTimeUtc(extra).Ticks) + "\0" +
            string.Join("\0", names.Order(StringComparer.Ordinal));
        lock (Catalogs)
        {
            if (Catalogs.TryGetValue(key, out var weak) && weak.TryGetTarget(out var existing)) return existing;
            if (++_catalogInsertions >= 32)
            {
                _catalogInsertions = 0;
                foreach (var stale in Catalogs.Where(entry => !entry.Value.TryGetTarget(out _)).Select(entry => entry.Key).ToArray())
                    Catalogs.Remove(stale);
            }
            var result = LoadActionsUncached(directory, path, names);
            // Java keeps companion actions that only exist in the newer pack.
            if (extra != null)
            {
                var useNew = names.Where(name => !result.ContainsKey(name) || name is "PatHigh" or "StandingBlush" or "StandActionBlush" ||
                    mode == FrameMode.WalkingOnly && name is "Run" or "Walk" or "Dash").ToArray();
                if (useNew.Length != 0)
                    foreach (var clip in LoadActionsUncached(directory, extra, useNew)) result[clip.Key] = clip.Value;
            }
            if (result.Count > 0) Catalogs[key] = new(result);
            return result;
        }
    }

    private static Dictionary<string, FrameSet> LoadActionsUncached(string directory, string path, string[] names)
    {
        var result = new Dictionary<string, FrameSet>();
        try
        {
            var root = XDocument.Load(path).Root!;
            var ns = root.Name.Namespace;
            var images = new Dictionary<string, ImagePair>(StringComparer.OrdinalIgnoreCase);
            // Combined packs put the companion clips in a second ActionList.
            foreach (var action in root.Elements(ns + "ActionList").Elements(ns + "Action"))
            {
                var name = (string?)action.Attribute("Name");
                if (name == null || !names.Contains(name)) continue;
                var poses = action.Element(ns + "Animation")?.Elements(ns + "Pose");
                if (poses == null) continue;
                if (name == "SnackAction")
                {
                    int Count(string key) => int.TryParse((string?)action.Attribute(key), out int n) ? Math.Clamp(n, 0, 500) : 0;
                    int start = Count("Walk") + Count("Run");
                    int[] ways = [Count("In"), Count("Gets"), Count("Catch"), Count("Snatch")];
                    int sets = Math.Max(1, Count("Sets")), bites = Math.Max(1, Count("Bites"));
                    int first = start + ways.Sum() * sets, end = Count("Out");
                    int chew = Count("Chew"), times = Math.Clamp(Count("Times"), 1, 10);
                    var all = poses.ToArray();
                    int span = (all.Length - first - end) / bites;
                    if (span > chew && bites <= 8)
                    {
                        for (int way = 0; way < ways.Length; way++)
                        for (int eaten = 0; eaten < bites; eaten++)
                        {
                            int entry = ways[way] == 0 ? 0 : way;
                            int index = start + Math.Min(eaten, sets - 1) * ways.Sum() + ways.Take(entry).Sum();
                            var sequence = all.Skip(index).Take(ways[entry]).ToList();
                            for (int bite = eaten; bite < bites; bite++)
                            {
                                int pos = first + bite * span;
                                sequence.AddRange(all.Skip(pos).Take(chew));
                                for (int loop = 0; loop < times; loop++)
                                    sequence.AddRange(all.Skip(pos + chew).Take(span - chew));
                            }
                            sequence.AddRange(all.TakeLast(end));
                            string key = $"snack-{way}-{eaten}";
                            var paths = sequence.Select(p => Path.Combine(directory,
                                Path.GetFileName((string?)p.Attribute("Image") ?? ""))).ToArray();
                            if (paths.Any(path => !images.ContainsKey(path) && !File.Exists(path))) continue;
                            var art = paths.Select(path => images.TryGetValue(path, out var image)
                                ? image : images[path] = ImagePair.Shared(path, null)).ToArray();
                            result[key] = new FrameSet(key, art, paths)
                            {
                                _ends = Enumerable.Range(1, paths.Length).ToArray(),
                                BiteStart = ways[entry], BiteLength = chew + (span - chew) * times, BitesEaten = eaten, BiteSnap = chew
                            };
                        }
                        if (result.TryGetValue("snack-1-0", out var direct)) { result[name] = direct; continue; }
                    }
                }
                if (Build(name, poses, action) is not { } set) continue;
                result[name] = set;
                if (name is "PhotoAction" or "LonelyAction" or "RpsAction" &&
                    int.TryParse((string?)action.Attribute("Walk"), out int walk) && walk is > 0 and <= 500 &&
                    int.TryParse((string?)action.Attribute("Run"), out int run) && run is >= 0 and <= 500 &&
                    poses.Count() == set.Frames.Count && set.Frames.Count > walk + run)
                {
                    var speeds = poses.Take(walk + run).Select(p =>
                        int.TryParse(((string?)p.Attribute("Velocity"))?.Split(',')[0], out int v) &&
                        v is >= -100 and <= 100 ? Math.Abs((double)v) : 0).ToArray();
                    if (speeds.Take(walk).Any(v => v > 0) && (run == 0 || speeds.Skip(walk).Any(v => v > 0)))
                        set.Role = new(walk, run, speeds);
                }
                if (name is "RunToThrowTutel" or "RunToThrow" &&
                    action.Elements(ns + "Animation").Skip(1).LastOrDefault(a => a.Attribute("Condition") == null) is { } prep)
                    set.CatchPose = Build("CatchPose", prep.Elements(ns + "Pose"), action);
                if (name == "Bouncing") set.ElevatedLanding = set.LandingTail();
                if (name == "ClimbWall" && action.Elements(ns + "Animation").Skip(1).FirstOrDefault() is { } down)
                    set.Descending = Build(name, down.Elements(ns + "Pose"), action);
            }

            FrameSet? Build(string name, IEnumerable<XElement> poses, XElement action)
            {
                var files = new List<string>();
                var frames = new List<ImagePair>();
                var ends = new List<int>();
                Dictionary<ImagePair, Point>? anchors = name is "HugAction" or "HurlAction" or "TutelBeingThrownAction"
                    ? new() : null;
                List<Vector>? motion = name is "HurlKnockback" or "HurledKnockback" or "ThrownAndFly" or "PullUpShimeji2"
                    ? [new Vector()] : null;
                List<double>? distance = name is "Walk" or "Run" or "Dash" or "Creep" or "Tripping" or
                    "RunAffordance" or "RunAffordance2" or "RunToThrowTutel" or "RunToThrow" or
                    "ClimbWall" or "ClimbCeiling" ? [0] : null;
                int time = 0;
                foreach (var pose in poses)
                {
                    string file = Path.GetFileName((string?)pose.Attribute("Image") ?? "");
                    if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                    string full = Path.Combine(directory, file);
                    if (!images.TryGetValue(file, out var pair))
                    {
                        if (!File.Exists(full)) continue;
                        images[file] = pair = ImagePair.Shared(full, null);
                    }
                    if (anchors != null && ((string?)pose.Attribute("ImageAnchor"))?.Split(',') is [var ax, var ay] &&
                        int.TryParse(ax, out int x) && int.TryParse(ay, out int y))
                        anchors.TryAdd(pair, new Point(x, y));
                    int.TryParse((string?)pose.Attribute("Duration"), out int duration);
                    duration = Math.Clamp(duration, 1, 10000);
                    time += duration;
                    if (motion != null)
                    {
                        var vector = ((string?)pose.Attribute("Velocity"))?.Split(',');
                        if (vector is { Length: 2 } && int.TryParse(vector[0], out int vx) && vx is >= -100 and <= 100 &&
                            int.TryParse(vector[1], out int vy) && vy is >= -100 and <= 100)
                            motion.Add(motion[^1] + new Vector(vx, vy) * duration);
                        else motion = null;
                    }
                    if (distance != null)
                    {
                        var velocity = ((string?)pose.Attribute("Velocity"))?.Split(',');
                        if (velocity is { Length: 2 } && int.TryParse(velocity[name == "ClimbWall" ? 1 : 0], out int v)
                            && v is >= -100 and <= 100)
                            distance.Add(distance[^1] + Math.Abs(v) * duration);
                        else distance = null;
                    }
                    ends.Add(time);
                    frames.Add(pair);
                    files.Add(file);
                }
                if (time == 0) return null;
                return new FrameSet(name, frames, files)
                {
                    _sharedAnchors = anchors,
                    _ends = ends.ToArray(),
                    _motion = motion?.ToArray(),
                    Birth = Actions.CloneBirth.Read(action),
                    Effect = Actions.TransientBirth.Read(action),
                    Flight = name is "Falling" or "HurledKnockback2" or "ThrownAndFly2" ? ReadPhysics(action) : null,
                    _distance = distance is not null && distance[^1] > 0 ? distance.ToArray() : null,
                    Dance = name == "DanceAction" ? Actions.DanceTiming.Parse(action, time) : null
                };
            }
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            // Older packs can still use filename-based animations.
        }
        return result;
    }

    private static readonly Dictionary<string, WeakReference<FrameSet>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static int _cacheInsertions;

    public static FrameSet? Load(string characterDir, params string[] preferredActions)
    {
        if (!Directory.Exists(characterDir)) return null;
        foreach (var action in preferredActions)
        {
            // Some sets have no underscore separator (e.g. wink1.png).
            var files = Directory.GetFiles(characterDir, action.EndsWith(".png") ? action : $"{action}_*.png")
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
            if (files.Length == 0 && !action.EndsWith(".png"))
                files = Directory.GetFiles(characterDir, $"{action}*.png")
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
            if (files.Length == 0) continue;
            var key = action + "\0" + string.Join("\0", files);
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var reference) && reference.TryGetTarget(out var cached)) return cached;
                if (++_cacheInsertions >= 64) { _cacheInsertions = 0; foreach (var stale in Cache.Where(entry => !entry.Value.TryGetTarget(out _)).Select(entry => entry.Key).ToArray()) Cache.Remove(stale); }
                var pairs = files.Select(f => ImagePair.Shared(f, null)).ToList();
                var result = new FrameSet(action, pairs, files);
                Cache[key] = new WeakReference<FrameSet>(result);
                return result;
            }
        }
        return null;
    }
}
