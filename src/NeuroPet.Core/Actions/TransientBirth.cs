using System.IO;
using System.Windows;
using System.Xml.Linq;
using NeuroPet.Core.Image;

namespace NeuroPet.Core.Actions;

// A pack effect has a finite animation and no save slot, interactions or further births.
public sealed record TransientBirth(string Character, string Behavior, int X, int Y)
{
    internal static TransientBirth? Read(XElement action)
    {
        if ((string?)action.Attribute("Class") is not ("com.group_finity.mascot.action.Breed" or
            "com.group_finity.mascot.action.BreedMove" or "com.group_finity.mascot.action.BreedJump") ||
            (string?)action.Attribute("BornTransient") != "true") return null;
        string name = (string?)action.Attribute("BornBehavior") ?? "";
        string child = (string?)action.Attribute("BornMascot") ?? "";
        if (name.Length is 0 or > 128 || child is "." or ".." || child.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        int Offset(string key) => int.TryParse((string?)action.Attribute(key), out var n) ? Math.Clamp(n, -512, 512) : 0;
        return new(child, name, Offset("BornX"), Offset("BornY"));
    }

    public Point Position(Point origin, bool right, double scale) =>
        new(origin.X + (right ? -1 : 1) * Math.Floor(X * scale + .5), origin.Y + Math.Floor(Y * scale + .5));

    public TransientClip? Resolve(string parent, FrameMode mode, bool right = false, EffectScene scene = default)
    {
        var root = Directory.GetParent(parent);
        if (Character is "." or ".." || Character.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        string folder = root != null && Character.Length > 0 ? Path.Combine(root.FullName, Character) : parent;
        if (!Directory.Exists(folder)) folder = parent;
        return TransientClip.Load(folder, mode, Behavior, right, scene);
    }
}
