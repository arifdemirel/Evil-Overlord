using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using NeuroPet.Core.Deployment;

internal static class ReleaseTests
{
    private sealed class Fixture : HttpMessageHandler
    {
        public byte[] Manifest = [], Archive = [];
        public int Downloads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string url = request.RequestUri!.AbsoluteUri;
            const string prefix = "https://github.com/test/evil-pet/releases/";
            if (url == prefix + "download/v1.10.0/" + AppRelease.UpdateName) Downloads++;
            else if (url != prefix + "latest/download/" + AppRelease.ManifestName) throw new Exception("Unexpected URL");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(url.EndsWith(".json") ? Manifest : Archive) });
        }
    }

    private static void Assert(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    private static async Task Reject(Func<Task> action, string name)
    {
        try { await action(); }
        catch (Exception e) when (e is IOException or InvalidDataException or CryptographicException or OperationCanceledException)
        { Assert(true, name); return; }
        throw new InvalidOperationException("Accepted " + name);
    }

    private static byte[] Zip(IEnumerable<string> files, string? target = null)
    {
        using var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create, true))
        {
            foreach (string path in files)
            {
                using var stream = zip.CreateEntry(path).Open();
                if (path == "NeuroPet.App.deps.json" && target != null)
                    JsonSerializer.Serialize(stream, new { runtimeTarget = new { name = target },
                        libraries = new Dictionary<string, object> { ["NeuroPet.App/1.10.0"] = new(), ["NeuroPet.Core/1.10.0"] = new() } });
                else if (path.EndsWith(".png")) stream.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2ZkAAAAASUVORK5CYII="));
                else stream.Write("<fixture/>"u8);
            }
        }
        return result.ToArray();
    }

    private static byte[] VoiceZip(string manifest, bool clip = true, string? extra = null, bool aac = false)
    {
        using var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create, true))
        {
            void Text(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
            Text("voice/en/manifest.tsv", manifest);
            Text("voice/en/NOTICE.txt", "generated notice");
            if (extra != null) Text(extra, "bad");
            if (clip)
            {
                using var stream = zip.CreateEntry("voice/en/Neuron/abc." + (aac ? "m4a" : "wav")).Open();
                var wave = new byte[44];
                if (aac) "ftyp"u8.CopyTo(wave.AsSpan(4));
                else { "RIFF"u8.CopyTo(wave); "WAVE"u8.CopyTo(wave.AsSpan(8)); }
                stream.Write(wave);
            }
        }
        return result.ToArray();
    }
    internal static async Task Run()
    {
        string root = Directory.CreateTempSubdirectory("evilpet-release-").FullName;
        try
        {
            string app = Directory.CreateDirectory(Path.Combine(root, "native")).FullName;
            string pending = Path.Combine(root, ".native-update");
            var fixture = new Fixture();
            using var http = new HttpClient(fixture);
            using var key = RSA.Create(2048);
            var updates = new AppRelease("test/evil-pet", Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), "1.9.9", app, http);
            void Offer(byte[] bytes, string version = "1.10.0", string repo = "test/evil-pet", bool corrupt = false)
            {
                fixture.Archive = bytes;
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new ReleaseInfo(repo, version, bytes.Length,
                    Convert.ToHexString(SHA256.HashData(bytes))));
                byte[] signature = key.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
                if (corrupt) signature[0] ^= 1;
                fixture.Manifest = JsonSerializer.SerializeToUtf8Bytes(new SignedRelease(Convert.ToBase64String(payload), Convert.ToBase64String(signature)));
            }
            byte[] valid = Zip(AppRelease.Files);
            Task<string?> Check() => updates.CheckAndStage(default);
            Offer(valid, "1.9.9");
            Assert(await Check() == null && fixture.Downloads == 0, "no download for current version");
            Offer(valid, "1.8.0");
            Assert(await Check() == null && fixture.Downloads == 0, "no downgrade");
            Offer(valid, corrupt: true);
            await Reject(Check, "invalid signature rejected before download");
            Offer(valid, repo: "other/evil-pet");
            await Reject(Check, "wrong channel rejected");
            Offer(valid, "1.10.0-rc1");
            await Reject(Check, "nonstable version rejected");
            Offer(valid);
            fixture.Archive = (byte[])valid.Clone();
            fixture.Archive[0] ^= 1;
            await Reject(Check, "tampered app rejected");
            Offer(Zip(AppRelease.Files.Skip(1).Append("assets/NeuroPet/img/evil.png")));
            await Reject(Check, "assets cannot enter app update");
            Assert(!updates.Pending, "rejected updates never become installable");
            Offer(valid);
            int before = fixture.Downloads;
            Assert((await updates.FindLatest(default))?.Version == "1.10.0" && fixture.Downloads == before && !updates.Pending,
                "signed release discovery does not download or stage");
            var preferences = new UpdatePreferences().Skip("1.10.0");
            var restored = JsonSerializer.Deserialize<UpdatePreferences>(JsonSerializer.Serialize(preferences))!;
            Assert(restored.IsSkipped("1.10.0") && !restored.IsSkipped("1.10.1"), "skip persists for exactly one release");
            Assert(!(restored with { SkippedVersion = null }).IsSkipped("1.10.0"), "clearing skip permits the release again");
            Assert((await updates.FindLatest(default)) is { } info && restored.IsSkipped(info.Version) && fixture.Downloads == before,
                "skipped release requires no package download");
            Offer(valid, "1.10.1");
            Assert((await updates.FindLatest(default)) is { } newer && !restored.IsSkipped(newer.Version), "newer release remains available");
            await Reject(() => updates.CheckAndStage(default, "1.10.0"), "changed offer rejected before package download");
            Assert(fixture.Downloads == before && !updates.Pending, "changed offer cannot stage another version");
            Offer(valid);
            Assert(await updates.CheckAndStage(default, "1.10.0") == "1.10.0" && updates.Pending, "explicitly selected newer numeric version staged");
            var hashes = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(Path.Combine(pending, "sha256.json")))!;
            Assert(hashes.Count == 7 && AppRelease.Files.All(f => hashes[f] == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(pending, f))))),
                "all staged hashes match the launcher format");
            await Reject(Check, "existing stage protected");

            string installed = Directory.CreateDirectory(Path.Combine(root, "installed")).FullName;
            string area = Path.Combine(installed, ".native-update");
            var standalone = new AppRelease("test/evil-pet", Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),
                "1.9.9", installed, http, standalone: true);
            Assert(!standalone.Pending, "standalone never sees a portable update in the parent directory");
            Offer(valid, corrupt: true);
            await Reject(() => standalone.CheckAndStage(default), "standalone rejects an unsigned offer");
            Offer(Zip(AppRelease.Files, ".NETCoreApp,Version=v11.0/win-x64"));
            await Reject(() => standalone.CheckAndStage(default), "runtime change requires a standalone installer");
            Offer(Zip(AppRelease.Files, ".NETCoreApp,Version=v10.0/win-x64"));
            int prior = fixture.Downloads;
            Assert(await standalone.FindLatest(default) != null && fixture.Downloads == prior && !standalone.Pending,
                "standalone check waits for explicit download");
            Assert(await standalone.CheckAndStage(default, "1.10.0") == "1.10.0" && standalone.Pending,
                "verified standalone offer stages under the install folder");
            var staged = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllBytes(Path.Combine(area, "sha256.json")))!;
            string[] managed = ["NeuroPet.App.dll", "NeuroPet.Core.dll"];
            Assert(staged.Count == 2 && managed.All(f => staged[f] == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(area, f))))) &&
                AppRelease.Files.Except(managed).All(f => !File.Exists(Path.Combine(area, f))),
                "standalone leaves the installed launcher, runtime, symbols and dependency files alone");
            Assert(File.Exists(Path.Combine(pending, "NeuroPet.App.exe")), "portable staging remains independent");

            string pack = AssetPack.Root(app);
            Directory.CreateDirectory(Path.Combine(pack, "songs"));
            File.WriteAllText(Path.Combine(pack, "songs", "keep.txt"), "private");
            var sounds = Directory.CreateDirectory(Path.Combine(pack, "voice", "Tuteling"));
            string personal = Path.Combine(sounds.FullName, "my-clip.wav");
            File.WriteAllText(personal, "private");
            File.WriteAllText(Path.Combine(app, "settings.json"), "settings");
            string archive = Path.Combine(root, "pack.zip");
            string[] files = new[] { "Eviling", "Neuron", "Weuron", "Tuteling" }.SelectMany(name =>
                new[] { "shime1.png", "conf/actions.xml", "conf/behaviors.xml" }.Select(f => "img/" + name + "/" + f))
                .Append("conf/neuro_lines.txt").ToArray();
            Task Stage(string[] entries, CancellationToken ct = default)
            {
                File.WriteAllBytes(archive, Zip(entries));
                AssetPack.Stage(app, archive, null, ct);
                return Task.CompletedTask;
            }
            foreach (var bad in new[] { "../escape.txt", "img/../../escape.png", "img/Eviling/evil.exe", "img/CON.png", "img/test:name.png", "C:/app.exe",
                "voice/ja/recording.wav", "voice/Tuteling/my-clip.wav", "songs/custom.wav", "settings.json", "tts/server.py", "img/Eviling/shime1.png" })
                await Reject(() => Stage(files.Append(bad).ToArray()), "rejected " + bad);
            await Reject(() => Stage(files.Skip(1).ToArray()), "incomplete asset pack");
            await Reject(() => Stage(files, new CancellationToken(true)), "cancelled asset import");
            Assert(!AssetPack.Pending(app) && !AssetPack.Ready(app), "failed asset import leaves no pending setup");
            File.WriteAllBytes(archive, VoiceZip("Neuron\tHello.\tabc.wav\n"));
            await Reject(() => { AssetPack.Stage(app, archive, null, default); return Task.CompletedTask; }, "voice pack requires existing characters");
            await Stage(files.Select(x => "assets/NeuroPet/" + x).ToArray());
            AssetPack.Apply(app);
            Assert(AssetPack.Ready(app) && !AssetPack.Pending(app), "first-run ZIP setup");
            string localSprite = Path.Combine(pack, "img", "Neuron Classic", "shime1.png");
            Directory.CreateDirectory(Path.GetDirectoryName(localSprite)!);
            File.WriteAllText(localSprite, "local");
            string exported = Path.Combine(root, "exported.zip");
            AssetPack.Export(pack, exported, false);
            using (var output = System.IO.Compression.ZipFile.OpenRead(exported))
                Assert(output.Entries.Any(e => e.FullName.EndsWith("img/Eviling/shime1.png")) &&
                    !output.Entries.Any(e => e.FullName.Contains("Neuron Classic")), "normal export excludes imported characters");
            await Stage(files.Append("voice/en/recording.wav").ToArray());
            Assert(AssetPack.Ready(app) && AssetPack.Pending(app), "staged replacement leaves existing pack live");
            AssetPack.Apply(app);
            Assert(File.ReadAllText(personal) == "private", "English voice updates preserve personal Tutel sounds");
            Assert(File.ReadAllText(Path.Combine(pack, "songs", "keep.txt")) == "private" &&
                File.ReadAllText(Path.Combine(app, "settings.json")) == "settings" && updates.Pending,
                "asset swap preserves local music, settings and app update");
            string english = Path.Combine(pack, "voice", "en");
            Directory.CreateDirectory(Path.Combine(english, "Neuron"));
            File.WriteAllText(Path.Combine(english, "Neuron", "123.wav"), "personal voice");
            File.WriteAllText(Path.Combine(english, "manifest.tsv"), "Neuron\tHello.\t123.wav\n");
            File.WriteAllText(Path.Combine(english, "NOTICE.txt"), "prior notice");
            File.WriteAllBytes(archive, VoiceZip("Neuron\tHello.\tabc.wav\n", clip: false));
            await Reject(() => { AssetPack.Stage(app, archive, null, default); return Task.CompletedTask; }, "voice manifest missing a clip");
            File.WriteAllBytes(archive, VoiceZip("Neuron\tHello.\tabc.wav\n", extra: "img/other.png"));
            await Reject(() => { AssetPack.Stage(app, archive, null, default); return Task.CompletedTask; }, "voice pack cannot replace character assets");
            File.WriteAllBytes(archive, VoiceZip("Neuron\tHello.\tabc.wav\n"));
            AssetPack.Stage(app, archive, null, default);
            Assert(File.ReadAllText(Path.Combine(english, "manifest.tsv")) == "Neuron\tHello.\t123.wav\n", "staged voice import leaves the live voice pack unchanged");
            AssetPack.Apply(app);
            string merged = File.ReadAllText(Path.Combine(english, "manifest.tsv"));
            Assert(merged.Contains("Neuron\tHello.\tabc.wav") && merged.TrimEnd().EndsWith("Neuron\tHello.\t123.wav") &&
                File.ReadAllText(Path.Combine(english, "Neuron", "123.wav")) == "personal voice" &&
                File.Exists(Path.Combine(english, "Neuron", "abc.wav")), "voice pack adds clips and preserves existing recording priority");
            Assert(File.ReadAllText(Path.Combine(english, "NOTICE.txt")) == "prior notice" &&
                Directory.GetFiles(english, "generated-*-NOTICE.txt").Length == 1 &&
                File.ReadAllText(Path.Combine(pack, "songs", "keep.txt")) == "private" &&
                File.ReadAllText(Path.Combine(app, "settings.json")) == "settings", "voice import preserves notices, songs and settings");
            AssetPack.Stage(app, archive, null, default);
            AssetPack.Apply(app);
            Assert(File.ReadAllLines(Path.Combine(english, "manifest.tsv")).Length == 2,
                "reimporting a voice pack does not duplicate its manifest entries");
            File.WriteAllBytes(archive, VoiceZip("Neuron\tNew line.\tabc.m4a\n", aac: true));
            AssetPack.Stage(app, archive, null, default);
            AssetPack.Apply(app);
            Assert(File.Exists(Path.Combine(english, "Neuron", "abc.m4a")) &&
                File.ReadAllText(Path.Combine(english, "manifest.tsv")).Contains("Neuron\tNew line.\tabc.m4a"),
                "voice import accepts verified AAC clips");
            var oldRow = File.ReadAllLines(Path.Combine(english, "manifest.tsv"))
                .Select(line => line.Split('\t')).First(row => row.Length == 3 && row[1] == "Hello." && row[2] != "123.wav");
            Assert(oldRow[2] != "abc.wav" && File.ReadAllBytes(Path.Combine(english, "Neuron", oldRow[2])).AsSpan(0, 4).SequenceEqual("RIFF"u8),
                "an existing WAV retains priority when a new AAC clip uses the same stem");
        }
        finally { Directory.Delete(root, true); }
    }
}
