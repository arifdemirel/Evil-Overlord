using System.IO;
using System.Windows;

namespace NeuroPet.Core;

public sealed class PetResources
{
    private readonly Dictionary<(string, string), string> _clips = new();
    private readonly Dictionary<(string, string), (Rect Bounds, char Pose)> _heads = new();
    private readonly Dictionary<string, Rect> _shells = new();
    public Rect ShellBounds(string frame) => _shells.GetValueOrDefault(frame, Rect.Empty);

    public PetResources(string root)
    {
        string dir = Path.Combine(root, "voice", "en");
        if (File.Exists(Path.Combine(dir, "manifest.tsv")))
        {
            string file = Path.Combine(dir, "manifest.tsv");
            foreach (string line in File.ReadLines(file))
            {
                var p = line.Split('\t');
                if (p.Length != 3 || p[0] is not ("Neuron" or "Eviling")) continue;
                string stem = Path.GetFileNameWithoutExtension(p[2]);
                if (stem.Length == 0 || !stem.All(char.IsAsciiHexDigit)) continue;
                _clips[(p[0], p[1])] = Path.Combine(dir, p[0], stem);
            }
        }
        var heads = Path.Combine(root, "source", "resources", "heads.tsv");
        if (!File.Exists(heads)) return;
        foreach (var line in File.ReadLines(heads))
        {
            var p = line.Split('\t');
            if (p.Length < 4 || line.StartsWith('#')) continue;
            var bounds = p[2].Split(',');
            if (bounds.Length != 4 || !int.TryParse(bounds[0], out int x) || !int.TryParse(bounds[1], out int y)
                || !int.TryParse(bounds[2], out int right) || !int.TryParse(bounds[3], out int bottom)
                || right <= x || bottom <= y) continue;
            char pose = p[3].Length == 1 ? p[3][0] : 'K';
            foreach (var name in p[1].Split(' ')) _heads[(p[0], name)] = (new Rect(x, y, right - x, bottom - y), pose);
            if (p.Length < 5 || p[0] != "Tuteling" || p[3] != "S") continue;
            var body = p[4].Split(',');
            if (body.Length == 4 && int.TryParse(body[0], out x) && int.TryParse(body[1], out y) &&
                int.TryParse(body[2], out right) && int.TryParse(body[3], out bottom) && right > x && bottom > y)
                foreach (var name in p[1].Split(' ')) _shells[name] = new Rect(x, y, right - x, bottom - y);
        }
    }

    public (Rect Bounds, char Pose) Head(string character, string frame) =>
        _heads.GetValueOrDefault((character.Replace(" Classic", "", StringComparison.Ordinal), frame), (Rect.Empty, 'K'));

    public bool IsHead(string character, string frame, Point p) => Head(character, frame).Bounds.Contains(p);

    public string? Recording(string character, string line)
    {
        if (!_clips.TryGetValue((character, line), out string? stem)) return null;
        return File.Exists(stem + ".m4a") ? stem + ".m4a" : File.Exists(stem + ".wav") ? stem + ".wav" : null;
    }

    public static string? SocialRole(string name) => name switch
    {
        "Eviling" or "Eviling Classic" => "Eviling",
        "Neuron" or "Neuron Classic" or "Weuron" or "Weuron Classic" => "Neuron",
        _ => null
    };

    public static string Speaker(string name) => name switch
    {
        "Tuteling" or "Vedaling" => "Tuteling",
        _ when name.StartsWith("Evil") => "Eviling",
        _ => "Neuron"
    };
}
