using System.IO;
using System.Xml.Linq;

namespace NeuroPet.Core;

/// <summary>Weights and successor lists for the behaviors implemented by the native engine.
/// Conditions are evaluated by the caller against the current surface. Never execute pack scripts.</summary>
public sealed class BehaviorWeights
{
    public ActivityLevel Level { get; set; } = ActivityLevel.Normal;
    public Func<string, bool>? Invited { get; set; }
    private readonly Dictionary<string, int> _base = new();
    private readonly Dictionary<string, (bool Add, Dictionary<string, int> Weights)> _next = new();

    public static BehaviorWeights Load(string characterDir)
    {
        var result = new BehaviorWeights();
        string path = Image.FrameSet.Configuration(characterDir, "behaviors.xml");
        if (!File.Exists(path)) return result;
        try
        {
            var doc = XDocument.Load(path);
            XNamespace ns = doc.Root!.Name.Namespace;
            foreach (var behavior in doc.Descendants(ns + "Behavior"))
            {
                string? name = (string?)behavior.Attribute("Name");
                if (name == null) continue;
                result._base[name] = Weight(behavior);
                if (behavior.Element(ns + "NextBehaviorList") is not { } next) continue;
                var weights = new Dictionary<string, int>();
                foreach (var entry in next.Elements(ns + "BehaviorReference"))
                    if ((string?)entry.Attribute("Name") is string reference) weights[reference] = Weight(entry);
                result._next[name] = ((string?)next.Attribute("Add") != "false", weights);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { }
        return result;
    }

    private static int Weight(XElement node) => int.TryParse((string?)node.Attribute("Frequency"), out int n)
        ? Math.Clamp(n, 0, 1000000) : 0;

    public static double Factor(string action, double mood, int affinity, double boredom, bool sulking,
        bool focus, bool elevated, bool ledge, bool lifeEnabled = true)
    {
        if (elevated && (action.StartsWith("Crawl") || action is "Gymbag" or "PullUpShimeji" or "Potion")) return 0;
        bool sit = action.StartsWith("Sit") || action == "LieDown";
        bool active = action.StartsWith("Run") || action.StartsWith("Climb") || action.StartsWith("Jump");
        bool hug = action.StartsWith("Hug") || action == "AskForHugs";
        if (focus)
        {
            if (sit) return 4;
            if (action == "StandUp") return .4;
            return action.StartsWith("Walk") ? .03 : 0;
        }
        double factor = 1;
        if (ledge)
        {
            if (sit) factor = 5;
            else if (action.EndsWith("AndJump") || action.StartsWith("JumpFrom")) factor = .3;
            else if (hug || action is "HurlEvil" or "ThrowTutel" or "AskToBeThrown" or "ChaseMouse") factor = .06;
        }
        if (!lifeEnabled) return factor;
        if (sulking && (hug || action is "ChaseMouse" or "SitAndFaceMouse")) return .05;
        if (action == "SitAndFaceMouse") factor *= .5 + affinity / 50d;
        if (action is "HeartHeartHeart" or "Wink" or "MagicTrick") factor *= mood > 70 ? 1.6 : mood < 35 ? .4 : 1;
        if (mood < 35 && (action is "LieDown" or "SitDown" or "SitWhileDanglingLegs")) factor *= 1.6;
        if (active) factor *= 1 + Math.Clamp(boredom, 0, 100) / 250;
        if (hug) factor *= .6 + mood / 100;
        return factor;
    }

    public string? Choose(string? previous, IEnumerable<string> available, Random random, Func<string, double>? adjust = null)
    {
        var pool = new List<(string Name, double Weight)>();
        double total = 0;
        var next = _next.GetValueOrDefault(previous ?? "");
        foreach (string name in available)
        {
            bool invited = name is "HugEvil" or "HugNeuro" or "HurlEvil" or "ThrowTutel" && Invited?.Invoke(name) == true;
            double weight = next.Weights == null || next.Add
                ? Level.Weight(name, _base.GetValueOrDefault(name), previous, invited) : 0;
            if (next.Weights != null)
                weight += Level.Weight(name, next.Weights.GetValueOrDefault(name), previous, invited);
            if (adjust != null) weight *= adjust(name);
            if (weight <= 0 || !double.IsFinite(weight)) continue;
            total += weight;
            pool.Add((name, total));
        }
        if (total == 0) return null;
        double roll = random.NextDouble() * total;
        return pool.First(entry => roll < entry.Weight).Name;
    }
}
