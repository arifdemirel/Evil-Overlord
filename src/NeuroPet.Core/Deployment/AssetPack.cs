using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Xml;

namespace NeuroPet.Core.Deployment;

public static class AssetPack
{
    public const string FileName = "EvilPet-Assets.zip";
    private static readonly string[] Characters = ["Eviling", "Neuron", "Tuteling", "Weuron"];
    private static readonly string[] Groups = ["img", "ui", "voice/en", "LICENSES", "conf/neuro_lines.txt",
        "conf/events.txt", "source/resources/neuro_examples.txt", "source/resources/heads.tsv", "source/resources/parts.tsv", "source/resources/wear.tsv"];
    private static readonly string[] Prefixes = ["assets/NeuroPet/", "NeuroPet/", ""];
    private const long Limit = 1024L * 1024 * 1024;
    public static string Root(string app) => Path.Combine(app, "assets", "NeuroPet");
    private static string Area(string app) => Path.Combine(app, ".asset-import");
    public static bool Pending(string app) => File.Exists(Path.Combine(Area(app), "ready"));
    public static bool Ready(string app) => Complete(Root(app));
    private static bool Complete(string pack) =>
        File.Exists(Path.Combine(pack, "conf", "neuro_lines.txt")) &&
        Characters.All(name => File.Exists(Path.Combine(pack, "img", name, "shime1.png")) &&
            File.Exists(Path.Combine(pack, "img", name, "conf", "actions.xml")) &&
            File.Exists(Path.Combine(pack, "img", name, "conf", "behaviors.xml")));

    private static string SafePath(string raw)
    {
        string path = raw.Replace('\\', '/');
        if (path.Length is 0 or > 230 || path.StartsWith('/') || path.Contains("//")) throw Invalid();
        foreach (string part in path.TrimEnd('/').Split('/'))
        {
            string stem = part.Split('.')[0].Trim().ToUpperInvariant();
            if (part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0 || part.Any(char.IsControl) || stem is "CON" or "PRN" or "AUX" or "NUL" ||
                stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]))
                throw Invalid();
        }
        return path;
    }

    private static InvalidDataException Invalid() => new("This is not a valid Evil Pet English asset pack. Choose " + FileName + ".");
    private static bool Allowed(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (path.StartsWith("img/", StringComparison.Ordinal))
            return ext is ".png" or ".wav" or ".json" or ".txt" || Path.GetFileName(path) == "LICENSE" ||
                ext == ".xml" && Path.GetFileName(path) is "actions.xml" or "actions_original.xml" or "behaviors.xml";
        if (path.StartsWith("ui/", StringComparison.Ordinal)) return ext is ".png" or ".ico" or ".txt";
        if (path.StartsWith("voice/en/", StringComparison.Ordinal)) return ext is ".m4a" or ".wav" or ".tsv";
        if (path.StartsWith("LICENSES/", StringComparison.Ordinal)) return ext is "" or ".txt" or ".md";
        return Groups.Skip(4).Contains(path);
    }

    // Build an independent data archive. Never include programs, songs, profiles or service files.
    public static void Export(string pack, string destination, bool voices)
    {
        if (!Complete(pack)) throw Invalid();
        using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        foreach (string group in Groups)
        {
            if (!voices && group == "voice/en") continue;
            string item = Path.Combine(pack, group);
            IEnumerable<string> files = Directory.Exists(item)
                ? Directory.EnumerateFiles(item, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
                : File.Exists(item) ? [item] : [];
            foreach (var source in files)
            {
                string relative = SafePath(Path.GetRelativePath(pack, source));
                if (!Allowed(relative) || File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint)) continue;
                zip.CreateEntryFromFile(source, "assets/NeuroPet/" + relative, CompressionLevel.Fastest);
            }
        }
    }

    private static FileStream Lock(string app)
    {
        var area = Directory.CreateDirectory(Area(app));
        if (area.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw Invalid();
        return new(Path.Combine(area.FullName, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public static void Stage(string app, string source, IProgress<int>? progress, CancellationToken token)
    {
        using var gate = Lock(app);
        if (Pending(app)) throw new IOException("An asset update is already ready. Restart Evil Pet first.");
        string id = Guid.NewGuid().ToString("N");
        string transaction = Path.Combine(Area(app), id);
        string stage = Path.Combine(transaction, "new");
        Directory.CreateDirectory(stage);
        try
        {
            using var stream = File.OpenRead(source);
            if (stream.Length > Limit) throw Invalid();
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            if (zip.Entries.Count is 0 or > 30000) throw Invalid();
            string? prefix = Prefixes.FirstOrDefault(pre => zip.Entries.Any(e =>
                e.FullName.Replace('\\', '/') == pre + "img/Eviling/shime1.png"));
            if (prefix == null) throw Invalid();
            HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            int index = 0, last = -1;
            byte[] buffer = new byte[65536];
            foreach (var entry in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                int percent = index++ * 100 / zip.Entries.Count;
                if (percent != last) progress?.Report(last = percent);
                string name = SafePath(entry.FullName);
                if ((entry.ExternalAttributes & 0x400) != 0 || ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000) throw Invalid();
                if (name.EndsWith('/')) continue;
                if (!name.StartsWith(prefix, StringComparison.Ordinal)) throw Invalid();
                string relative = name[prefix.Length..];
                if (!Allowed(relative) || !paths.Add(relative) || entry.Length > 32L * 1024 * 1024 ||
                    (total += entry.Length) > Limit) throw Invalid();
                string target = Path.Combine(stage, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var input = entry.Open();
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                long remaining = entry.Length;
                int read;
                while ((read = input.Read(buffer)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    if ((remaining -= read) < 0) throw Invalid();
                    output.Write(buffer, 0, read);
                }
                if (remaining != 0) throw Invalid();
            }
            if (!Complete(stage)) throw Invalid();
            Validate(stage, token);
            token.ThrowIfCancellationRequested();
            string marker = Path.Combine(transaction, "id");
            File.WriteAllText(marker, id);
            File.Move(marker, Path.Combine(Area(app), "ready"));
            progress?.Report(100);
        }
        catch
        {
            if (!Pending(app)) Directory.Delete(transaction, true);
            throw;
        }
    }

    private static void Validate(string stage, CancellationToken token)
    {
        var header = new byte[24];
        foreach (string file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            if (Path.GetExtension(file).Equals(".png", StringComparison.OrdinalIgnoreCase))
            {
                using var stream = File.OpenRead(file);
                stream.ReadExactly(header);
                if (BinaryPrimitives.ReadUInt64BigEndian(header) != 0x89504E470D0A1A0A ||
                    BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(16)) is 0 or > 4096 ||
                    BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20)) is 0 or > 4096) throw Invalid();
            }
            if (file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null, MaxCharactersInDocument = 10000000 });
                while (reader.Read()) { }
            }
        }
        if (new FileInfo(Path.Combine(stage, "conf", "neuro_lines.txt")).Length == 0) throw Invalid();
    }

    // Before MainWindow constructs its cached resources, move only known data groups.
    // The ready marker remains until every swap completes, allowing a restart to resume.
    public static void Apply(string app)
    {
        if (!Pending(app)) return;
        using var gate = Lock(app);
        string marker = Path.Combine(Area(app), "ready");
        string id = File.ReadAllText(marker);
        if (!Guid.TryParseExact(id, "N", out _)) throw Invalid();
        string transaction = Path.Combine(Area(app), id);
        string stage = Path.Combine(transaction, "new");
        string pack = Root(app);
        if (!Directory.Exists(stage)) throw Invalid();
        foreach (string part in new[] { "assets", "assets/NeuroPet", "assets/NeuroPet/source", "assets/NeuroPet/source/resources",
            "assets/NeuroPet/conf", "assets/NeuroPet/voice", ".asset-import/" + id, ".asset-import/" + id + "/new" })
        {
            string path = Path.Combine(app, part);
            if (Directory.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw Invalid();
        }
        foreach (string group in Groups)
        {
            string incoming = Path.Combine(stage, group);
            if (!Path.Exists(incoming)) continue;
            string target = Path.Combine(pack, group);
            string backup = Path.Combine(transaction, "old", group);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (Path.Exists(target))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                Move(target, backup);
            }
            Move(incoming, target);
        }
        if (!Complete(pack)) throw Invalid();
        File.Delete(marker);
        // Previous assets can include user-added artwork. Leave them recoverable.
        if (!Directory.Exists(Path.Combine(transaction, "old"))) Directory.Delete(transaction, true);
    }

    private static void Move(string source, string target)
    {
        if (Directory.Exists(source)) Directory.Move(source, target);
        else File.Move(source, target);
    }
}
