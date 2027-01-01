using System.IO;
using System.Security.Cryptography;
using NeuroPet.Core.Deployment;

namespace NeuroPet.App;

internal static class CuratedAssets
{
    // Pinned independently of the release's mutable metadata. A future pack
    // needs a new app release with its reviewed digest and size.
    internal static readonly Addon.Part Part = new("ASSETS", "EvilPet-Assets.zip", 119809729,
        "500A6691047D0341E7C6F56A642736CB74BC6B96ADD7E9FCDB984929EFF1943F",
        "https://github.com/arifdemirel/Evil-Overlord/releases/download/v2027.1.13/EvilPet-Assets.zip");

    // Compare the installed files, rather than an installation marker, so this
    // also recognizes packs installed by earlier versions or by ZIP import.
    internal static bool IsCurrent(string app, CancellationToken token)
    {
        if (!AssetPack.Ready(app)) return false;
        using var resource = typeof(CuratedAssets).Assembly.GetManifestResourceStream("EvilPet.CuratedAssets.tsv")
            ?? throw new InvalidDataException("Curated asset manifest is missing.");
        using var reader = new StreamReader(resource);
        return Matches(AssetPack.Root(app), reader, token);
    }

    internal static bool Matches(string root, TextReader manifest, CancellationToken token)
    {
        int count = 0;
        string? line;
        while ((line = manifest.ReadLine()) != null)
        {
            token.ThrowIfCancellationRequested();
            string[] fields = line.Split('\t');
            if (fields.Length != 3 || !long.TryParse(fields[1], out long size))
                throw new InvalidDataException("Invalid curated asset manifest.");
            string file = Path.Combine(root, fields[2].Replace('/', Path.DirectorySeparatorChar));
            try
            {
                using var input = File.OpenRead(file);
                if (input.Length != size || !Convert.ToHexString(SHA256.HashData(input)).Equals(fields[0], StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            count++;
        }
        return count > 0;
    }

    internal static async Task Verify(string file, Addon.Part part, CancellationToken token)
    {
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        if (stream.Length != part.Bytes || !Convert.ToHexString(await SHA256.HashDataAsync(stream, token))
            .Equals(part.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The curated asset download failed its size or checksum check.");
    }
}
