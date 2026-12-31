using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NeuroPet.Core.Deployment;

public sealed record ReleaseInfo(string Repository, string Version, long Size, string Sha256);
public sealed record SignedRelease(string Payload, string Signature);
public sealed record UpdatePreferences(bool Automatic = true, DateTimeOffset? LastCheck = null, string? SkippedVersion = null)
{
    public bool IsSkipped(string version) => string.Equals(SkippedVersion, version, StringComparison.Ordinal);
    public UpdatePreferences Skip(string version)
    {
        _ = AppRelease.ParseVersion(version);
        return this with { SkippedVersion = version };
    }
}

public sealed class AppRelease
{
    public const string ManifestName = "EvilPet-update.json";
    public const string UpdateName = "EvilPet-update.zip";
    public const string AppName = "EvilPet-Windows.zip";
    public static readonly IReadOnlyList<string> Files = Array.AsReadOnly(new[] {
        "NeuroPet.App.exe", "NeuroPet.App.dll", "NeuroPet.Core.dll", "NeuroPet.App.pdb",
        "NeuroPet.Core.pdb", "NeuroPet.App.deps.json", "NeuroPet.App.runtimeconfig.json" });
    private const int MaxPackage = 64 * 1024 * 1024;
    private readonly string _repository;
    private readonly byte[] _publicKey;
    private readonly Version _current;
    private readonly HttpClient _client;
    private readonly string _pending;

    public static bool ValidRepository(string value) => value.Length <= 140 &&
        Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}\z");

    public static Version ParseVersion(string value)
    {
        if (value.Length > 17 || !Regex.IsMatch(value, @"\A(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z") ||
            !Version.TryParse(value, out var version) || Math.Max(version.Major, Math.Max(version.Minor, version.Build)) > 65534)
            throw new InvalidDataException("Expected a stable three-part version such as 1.2.0.");
        return version;
    }

    public AppRelease(string repository, string publicKey, string current, string app, HttpClient client)
    {
        if (!ValidRepository(repository)) throw new ArgumentException("Invalid GitHub repository.");
        _repository = repository;
        _publicKey = Convert.FromBase64String(publicKey);
        _current = ParseVersion(current);
        _client = client;
        _pending = Path.GetFullPath(Path.Combine(app, "..", ".native-update"));
    }

    private async Task<byte[]> Fetch(string route, int limit, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://github.com/{_repository}/releases/{route}");
        request.Headers.UserAgent.ParseAdd("EvilPet/" + _current);
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Unexpected download size.");
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var data = new MemoryStream();
        var buffer = new byte[32768];
        int read;
        while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            if (data.Length + read > limit) throw new InvalidDataException("Unexpected download size.");
            data.Write(buffer, 0, read);
        }
        return data.ToArray();
    }

    public ReleaseInfo Verify(byte[] manifest)
    {
        var envelope = JsonSerializer.Deserialize<SignedRelease>(manifest) ?? throw new InvalidDataException();
        var payload = Convert.FromBase64String(envelope.Payload);
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(_publicKey, out int length);
        if (length != _publicKey.Length || rsa.KeySize < 2048 ||
            !rsa.VerifyData(payload, Convert.FromBase64String(envelope.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new CryptographicException("The update signature is invalid.");
        var info = JsonSerializer.Deserialize<ReleaseInfo>(payload) ?? throw new InvalidDataException();
        if (!string.Equals(info.Repository, _repository, StringComparison.OrdinalIgnoreCase) ||
            info.Size is < 1 or > MaxPackage || info.Sha256?.Length != 64) throw new InvalidDataException("Wrong release target.");
        _ = ParseVersion(info.Version);
        return info;
    }

    // No remote URLs are used from the manifest. Only a signed, newer, stable version can select the tag.
    public async Task<ReleaseInfo?> FindLatest(CancellationToken token)
    {
        if (Pending) throw new IOException("An update is already waiting for restart.");
        var release = Verify(await Fetch("latest/download/" + ManifestName, 16384, token).ConfigureAwait(false));
        return ParseVersion(release.Version) > _current ? release : null;
    }

    public async Task<string?> CheckAndStage(CancellationToken token, string? expectedVersion = null)
    {
        var release = await FindLatest(token).ConfigureAwait(false);
        if (expectedVersion != null && release?.Version != expectedVersion)
            throw new InvalidDataException("The available version changed. Check again before downloading.");
        if (release == null) return null;
        var bytes = await Fetch($"download/v{release.Version}/{UpdateName}", (int)release.Size, token).ConfigureAwait(false);
        if (bytes.LongLength != release.Size || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The downloaded update failed verification.");
        Stage(bytes, release.Version, token);
        return release.Version;
    }

    public bool Pending => File.Exists(Path.Combine(_pending, "ready.txt"));

    private void Stage(byte[] bytes, string version, CancellationToken token)
    {
        Directory.CreateDirectory(_pending);
        using var gate = File.Open(Path.Combine(_pending, "update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (Pending || File.Exists(Path.Combine(_pending, "transaction.txt"))) throw new IOException("An update is already pending.");
        string temp = Path.Combine(_pending, "download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using var input = new MemoryStream(bytes, false);
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            if (zip.Entries.Count != Files.Count) throw new InvalidDataException("Unexpected app package.");
            var hashes = new Dictionary<string, string>();
            long remaining = MaxPackage * 2;
            foreach (string name in Files)
            {
                token.ThrowIfCancellationRequested();
                var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Missing " + name);
                if (entry.Length <= 0 || (remaining -= entry.Length) < 0) throw new InvalidDataException("Invalid file size.");
                string path = Path.Combine(temp, name);
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                using var stream = entry.Open();
                byte[] buffer = new byte[65536];
                int count;
                while ((count = stream.Read(buffer)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (file.Length + count > entry.Length) throw new InvalidDataException("Invalid app archive.");
                    file.Write(buffer, 0, count);
                }
                if (file.Length != entry.Length) throw new InvalidDataException("Truncated app archive.");
                file.Position = 0;
                hashes[name] = Convert.ToHexString(SHA256.HashData(file));
            }
            File.WriteAllText(Path.Combine(temp, "sha256.json"), JsonSerializer.Serialize(hashes));
            File.WriteAllText(Path.Combine(temp, "ready.txt"), version);
            token.ThrowIfCancellationRequested();
            foreach (var name in Files.Concat(["sha256.json", "ready.txt"]))
                File.Move(Path.Combine(temp, name), Path.Combine(_pending, name), overwrite: true);
        }
        finally { Directory.Delete(temp, true); }
    }
}
