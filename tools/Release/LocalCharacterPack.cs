using NeuroPet.Core.Deployment;

// Local-only expansion of the reviewed base pack. Keep this out of the
// signed app release and the independently pinned download channel.
internal static class LocalCharacterPack
{
    private static readonly string[] Extra = AssetPack.OptionalCharacters;

    internal static void Build(string baseline, string artwork, string outputDir)
    {
        string destination = Path.Combine(Directory.CreateDirectory(outputDir).FullName, AssetPack.FileName);
        if (File.Exists(destination)) throw new IOException("Use a new output directory to preserve the existing pack.");
        string work = Directory.CreateTempSubdirectory("EvilPet-local-").FullName;
        string temp = destination + "." + Guid.NewGuid().ToString("N");
        try
        {
            AssetPack.Stage(work, baseline, null, default);
            AssetPack.Apply(work);
            string pack = AssetPack.Root(work);
            int count = 0;
            foreach (string name in Extra)
            {
                string source = Path.Combine(artwork, "img", name);
                if (!File.Exists(Path.Combine(source, "shime1.png"))) throw new InvalidDataException($"Missing {name} sprites");
                string target = Directory.CreateDirectory(Path.Combine(pack, "img", name)).FullName;
                // Take only sprite PNGs. No audio, dialogue, profiles or scripts.
                foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.TopDirectoryOnly))
                {
                    if (!Path.GetExtension(file).Equals(".png", StringComparison.OrdinalIgnoreCase)) continue;
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
                    count++;
                }
            }
            string licenses = Directory.CreateDirectory(Path.Combine(pack, "LICENSES", "Neurolings")).FullName;
            foreach (string file in new[] { "licence.txt", "readme2.txt" })
                File.Copy(Path.Combine(artwork, "LICENSES", "Neurolings", file), Path.Combine(licenses, file));
            File.WriteAllText(Path.Combine(pack, "LICENSES", "Local-characters.md"), """
                # Local character expansion

                The curated pack notice describes the original four-character base. This local copy also contains six sprite sets from the supplied NeuroPet artwork. The original files are unchanged.

                - Eviling Classic, Neuron Classic and Weuron Classic use Paccha's characters (https://linktr.ee/paccha_).
                - Neuroling and Evil Neuroling are by APG (https://ko-fi.com/apg43).
                - Broken Neuron comes from the local NeuroPet pack.

                Keep this expansion for local use. Redistribution terms have not been confirmed for every added set. See the accompanying credits and license files. No audio is added.
                """);
            AssetPack.Export(pack, temp, false, localCharacters: true);
            string check = Path.Combine(work, "verify");
            AssetPack.Stage(check, temp, null, default);
            AssetPack.Apply(check);
            foreach (string name in Extra)
                if (!File.Exists(Path.Combine(AssetPack.Root(check), "img", name, "shime1.png")))
                    throw new InvalidDataException($"Missing {name} after import");
            File.Move(temp, destination);
            Console.WriteLine($"Imported and verified {Extra.Length} extra characters with {count} sprites. {destination}");
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
            Directory.Delete(work, recursive: true);
        }
    }
}
