using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using NeuroPet.Core.Deployment;

if (args is ["test"])
{
    await ReleaseTests.Run();
    return;
}
if (args is ["verify-update", var folder, var targetVersion, var repo])
{
    await CandidateCheck.Verify(folder, targetVersion, repo);
    return;
}
if (args is ["verify-installer", var binary, var expectedVersion, var expectedRepo, var keyFile])
{
    // Read metadata without loading or running the staged WPF application.
    using var image = new PEReader(File.OpenRead(binary));
    var metadata = image.GetMetadataReader();
    var assembly = metadata.GetAssemblyDefinition();
    var channel = new Dictionary<string, string?>();
    foreach (var handle in assembly.GetCustomAttributes())
    {
        var attribute = metadata.GetCustomAttribute(handle);
        if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
        var parent = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
        if (parent.Kind != HandleKind.TypeReference) continue;
        var type = metadata.GetTypeReference((TypeReferenceHandle)parent);
        if (metadata.GetString(type.Namespace) != "System.Reflection" ||
            metadata.GetString(type.Name) != "AssemblyMetadataAttribute") continue;
        var blob = metadata.GetBlobReader(attribute.Value);
        if (blob.ReadUInt16() != 1) throw new InvalidDataException("Invalid installer metadata.");
        channel.Add(blob.ReadSerializedString()!, blob.ReadSerializedString());
    }
    string expectedKey = File.ReadAllText(keyFile).Trim();
    using var verifier = RSA.Create();
    var encoded = Convert.FromBase64String(expectedKey);
    verifier.ImportSubjectPublicKeyInfo(encoded, out int consumed);
    if (consumed != encoded.Length || verifier.KeySize < 2048 || !AppRelease.ValidRepository(expectedRepo) ||
        assembly.Version.ToString(3) != expectedVersion || channel.GetValueOrDefault("UpdateRepository") != expectedRepo ||
        channel.GetValueOrDefault("UpdatePublicKey") != expectedKey)
        throw new InvalidDataException("Staged version or GitHub update channel mismatch. Rebuild the app.");
    Console.WriteLine($"Verified installer update channel for {expectedRepo} v{expectedVersion}.");
    return;
}
if (args is ["local-characters", var baseline, var artwork, var outputDir])
{
    LocalCharacterPack.Build(baseline, artwork, outputDir);
    return;
}
if (args is ["assets", _, _] or ["assets", _, _, "--voices"])
{
    string dir = Path.GetFullPath(args[2]);
    Directory.CreateDirectory(dir);
    string output = Path.Combine(dir, AssetPack.FileName);
    string temp = output + "." + Guid.NewGuid().ToString("N");
    try
    {
        AssetPack.Export(Path.GetFullPath(args[1]), temp, args.Length == 4);
        AssetPack.Stage(temp + ".check", temp, null, default);
        File.Move(temp, output, false);
        Console.WriteLine("Validated local pack: " + output);
    }
    finally
    {
        if (File.Exists(temp)) File.Delete(temp);
        if (Directory.Exists(temp + ".check")) Directory.Delete(temp + ".check", true);
    }
    return;
}
if (args.Length != 4 || (args[0] != "build" && args[0] != "preview"))
    throw new ArgumentException("Use test, assets <pack> <output> [--voices], or build|preview <owner/repo> <version> <output>.");
bool preview = args[0] == "preview";
string repository = args[1], version = args[2];
if (!AppRelease.ValidRepository(repository)) throw new ArgumentException("Use owner/repository.");
_ = AppRelease.ParseVersion(version);
string root = Environment.CurrentDirectory;
string project = Path.Combine(root, "src/NeuroPet.App/NeuroPet.App.csproj");
if (!File.Exists(project)) throw new IOException("Run from the Evil Pet project root.");
string outDir = Path.GetFullPath(args[3]);
if (Directory.Exists(outDir)) throw new IOException("Choose a new output folder.");
string work = Path.Combine(Path.GetDirectoryName(outDir)!, ".build-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
try
{
    using var key = RSA.Create(3072);
    if (!preview)
    {
        string pem = Environment.GetEnvironmentVariable("EVILPET_SIGNING_KEY") ??
            throw new InvalidOperationException("Set EVILPET_SIGNING_KEY to your private PEM key for signed builds.");
        Environment.SetEnvironmentVariable("EVILPET_SIGNING_KEY", null);
        key.ImportFromPem(pem);
        if (key.KeySize < 2048) throw new CryptographicException("Use RSA with at least 2048 bits.");
    }
    string publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    string compiled = Path.Combine(work, "compiled");
    string dist = Directory.CreateDirectory(Path.Combine(work, "dist")).FullName;
    var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
    start.Environment.Remove("EVILPET_SIGNING_KEY");
    foreach (string option in new[] { "publish", project, "-c", "Release", "-r", "win-x64", "--self-contained", "false",
        "-o", compiled, "-p:EnableWindowsTargeting=true", "-p:NativeOnly=true", "-p:AppOnly=true",
        "-p:UseSharedCompilation=false", "-p:Version=" + version, "-p:UpdateRepository=" + (preview ? "" : repository),
        "-p:UpdatePublicKey=" + (preview ? "" : publicKey), "-m:1" })
        start.ArgumentList.Add(option);
    using var process = Process.Start(start)!;
    await process.WaitForExitAsync();
    if (process.ExitCode != 0) throw new IOException("Windows build failed.");
    string update = Path.Combine(dist, AppRelease.UpdateName);
    using (var zip = ZipFile.Open(update, ZipArchiveMode.Create))
    using (var app = ZipFile.Open(Path.Combine(dist, AppRelease.AppName), ZipArchiveMode.Create))
    {
        foreach (string file in AppRelease.Files)
        {
            zip.CreateEntryFromFile(Path.Combine(compiled, file), file);
            app.CreateEntryFromFile(Path.Combine(compiled, file), "native/" + file);
        }
        foreach (var notice in new[] { "LICENSE", "DISTRIBUTION.md", "src/NeuroPet.App/LICENSE.txt", "notices/NeuroPet-Credits.md", "notices/HQX-LGPL-3.0.txt" })
            app.CreateEntryFromFile(notice, notice);
        foreach (string script in Directory.EnumerateFiles("src/VoiceServer", "*.py"))
            app.CreateEntryFromFile(script, "native/voice-server/" + Path.GetFileName(script));
        app.CreateEntryFromFile("quick_start.bat", "quick_start.bat");
        app.CreateEntryFromFile("tools/native_update.ps1", "tools/native_update.ps1");
        app.CreateEntryFromFile("tools/Install-VoiceGpu.ps1", "tools/Install-VoiceGpu.ps1");
        using var instructions = new StreamWriter(app.CreateEntry("START HERE.txt").Open());
        instructions.WriteLine("Evil Pet " + version + (preview ? " (offline preview)" : ""));
        instructions.WriteLine("Extract this entire folder to a writable location. Run quick_start.bat.");
        instructions.WriteLine("Requires the .NET 10 Desktop Runtime for Windows x64. Setup can download the curated assets or use a separate EvilPet-Assets.zip, and offers an optional Live Voice download.");
    }
    using (var source = ZipFile.Open(Path.Combine(dist, "EvilPet-Source.zip"), ZipArchiveMode.Create))
    {
        foreach (string item in new[] { "src", "tools/Release", "notices" })
            foreach (var file in Directory.EnumerateFiles(item, "*", SearchOption.AllDirectories))
            {
                string relative = file.Replace('\\', '/');
                if (relative.Split('/').Any(x => x is "obj" or "bin")) continue;
                if (Path.GetExtension(file) is ".cs" or ".csproj" or ".xaml" or ".txt" or ".tsv" or ".md" or ".py" or ".manifest")
                    source.CreateEntryFromFile(file, relative);
            }
        foreach (string file in new[] { "LICENSE", "DISTRIBUTION.md", "RELEASES.md", "quick_start.bat", "global.json",
            "tools/native_update.ps1", "tools/Install-VoiceGpu.ps1", "tools/ubuntu-runner.sh",
            "tools/Build-Installer.ps1", "tools/prepare_release_assets.py", "tools/assemble_candidate.py",
            "installer/EvilPet.iss", "installer/update-public-key.txt", "installer/content-sha256.txt",
            "tools/generate_voice_pack.py", "tools/encode_voice_pack.py", "tools/package_voice_pack.py",
            ".github/actionlint.yaml", ".github/workflows/windows-release.yml" })
            source.CreateEntryFromFile(file, file);
    }
    var bytes = File.ReadAllBytes(update);
    var info = new ReleaseInfo(repository, version, bytes.LongLength, Convert.ToHexString(SHA256.HashData(bytes)));
    var payload = JsonSerializer.SerializeToUtf8Bytes(info);
    var envelope = new SignedRelease(Convert.ToBase64String(payload),
        Convert.ToBase64String(key.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)));
    byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(envelope);
    using var http = new HttpClient();
    if (new AppRelease(repository, publicKey, version, compiled, http).Verify(manifest) != info)
        throw new CryptographicException("Release self-check failed.");
    if (!preview) File.WriteAllBytes(Path.Combine(dist, AppRelease.ManifestName), manifest);
    else File.Delete(update);
    Directory.Move(dist, outDir);
    Console.WriteLine("Created local files in " + outDir + ". Nothing was uploaded.");
}
finally { Directory.Delete(work, true); }
