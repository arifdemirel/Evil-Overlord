using System.IO;
using System.Security.Cryptography;

namespace NeuroPet.App;

internal static class CuratedAssets
{
    // Pinned independently of the release's mutable metadata. A future pack
    // needs a new app release with its reviewed digest and size.
    internal static readonly Addon.Part Part = new("ASSETS", "EvilPet-Assets.zip", 118374296,
        "B2512203320044EDD450ACEC8E6EA207B344C13BE7ACAA40480915E984C23696",
        "https://github.com/arifdemirel/Evil-Overlord/releases/download/v2027.1.5/EvilPet-Assets.zip");

    internal static async Task Verify(string file, Addon.Part part, CancellationToken token)
    {
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        if (stream.Length != part.Bytes || !Convert.ToHexString(await SHA256.HashDataAsync(stream, token))
            .Equals(part.Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The curated asset download failed its size or checksum check.");
    }
}
