using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NeuroPet.Core;

namespace NeuroPet.App;

// Only files copied by this Windows user into a unique request folder are eligible for cleanup.
internal static class KaraokeCopies
{
    private const string Receipt = ".evil-pet-copy";
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("EvilPet.Karaoke.Copy.v1");
    private static bool Audio(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mp3" or ".wav" or ".wma" or ".m4a";
    private static bool Link(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    internal static string? FindSaved(string songs, string id, CancellationToken token)
    {
        if (!KaraokeRequests.ValidId(id)) throw new ArgumentException("Invalid recording ID.");
        string root = Path.Combine(songs, "Karaoke");
        if (!Directory.Exists(songs)) return null;
        if (Link(songs)) throw new IOException();
        if (!Directory.Exists(root)) return null;
        if (Link(root)) throw new IOException();
        foreach (var folder in Directory.EnumerateDirectories(root, $"request-{id}_*"))
        {
            token.ThrowIfCancellationRequested();
            if (Link(folder) || !File.Exists(Path.Combine(folder, Receipt))) continue;
            foreach (var file in Directory.EnumerateFiles(folder))
                if (Managed(Path.GetRelativePath(songs, file).Replace('\\', '/')) &&
                    SongRequests.Describe(file).Id == id && !Link(file)) return file;
        }
        return null;
    }

    private static IEnumerable<string> Members(string audio) =>
        new[] { audio, Path.ChangeExtension(audio, ".lrc"), Path.ChangeExtension(audio, ".sing") }.Where(File.Exists);

    private static byte[] Proof(string audio)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Members(audio))
        {
            if (Link(file)) throw new IOException();
            using var stream = File.OpenRead(file);
            digest.AppendData(Encoding.UTF8.GetBytes(Path.GetFullPath(file)));
            digest.AppendData(SHA256.HashData(stream));
        }
        return digest.GetHashAndReset();
    }

    internal static string Import(string songs, string source, string? id, bool includeTiming, CancellationToken token)
    {
        if (id != null && !Regex.IsMatch(id, "^[a-zA-Z0-9-]{8,64}$") || !Audio(source) || !Path.IsPathFullyQualified(source))
            throw new ArgumentException("Select a supported audio file.");
        token.ThrowIfCancellationRequested();
        string root = Path.Combine(songs, "Karaoke");
        Directory.CreateDirectory(songs);
        if (Link(songs)) throw new IOException();
        Directory.CreateDirectory(root);
        if (Link(songs) || Link(root)) throw new IOException();
        string folder = Path.Combine(root, $"request-{id ?? "personal"}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        string audio = Path.Combine(folder, Path.GetFileName(source));
        string stamp = Path.Combine(folder, Receipt);
        var created = new List<string>();
        void Copy(string from, string target, long max)
        {
            if (Link(from)) throw new IOException();
            using var input = File.OpenRead(from);
            if (input.Length is 0 || input.Length > max) throw new InvalidDataException();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            created.Add(target);
            var buffer = new byte[81920];
            int size;
            while ((size = input.Read(buffer)) > 0)
            {
                token.ThrowIfCancellationRequested();
                output.Write(buffer, 0, size);
            }
        }
        try
        {
            if (includeTiming)
                foreach (string ext in new[] { ".lrc", ".sing" })
                {
                    string timing = Path.ChangeExtension(source, ext);
                    if (File.Exists(timing)) Copy(timing, Path.ChangeExtension(audio, ext), 8L << 20);
                }
            Copy(source, audio, 512L << 20);
            var proof = ProtectedData.Protect(Proof(audio), Purpose, DataProtectionScope.CurrentUser);
            token.ThrowIfCancellationRequested();
            using var receipt = new FileStream(stamp, FileMode.CreateNew);
            created.Add(stamp);
            receipt.Write(proof);
            return audio;
        }
        catch
        {
            if (Link(songs) || Link(root) || Link(folder)) throw;
            foreach (string file in created) File.Delete(file);
            Directory.Delete(folder, false);
            throw;
        }
    }

    internal static bool Keep(PetSettings settings, string key) => !settings.KaraokeDelete ||
        settings.Playlists.Upcoming.Contains(key, StringComparer.OrdinalIgnoreCase) ||
        settings.Playlists.Lists.Any(p => p.Tracks.Contains(key, StringComparer.OrdinalIgnoreCase)) ||
        string.Equals(key, settings.BirthdayTrack, StringComparison.OrdinalIgnoreCase);

    internal static bool Managed(string key) => key.StartsWith("Karaoke/request-", StringComparison.Ordinal) &&
        key.Split('/') is ["Karaoke", var folder, var file] &&
        Regex.IsMatch(folder, "^request-[A-Za-z0-9-]{8,64}_[0-9a-f]{32}$") &&
        file.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && Audio(file);

    // Called on the dispatcher. Hashing runs on a worker. Recheck playback and playlist state after every await.
    internal static async Task<bool> Remove(string songs, string key, Func<bool> keep)
    {
        if (!Managed(key) || keep()) return false;
        string audio = Path.Combine(songs, key.Replace('/', Path.DirectorySeparatorChar));
        string folder = Path.GetDirectoryName(audio)!;
        string stamp = Path.Combine(folder, Receipt);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (attempt > 0) await Task.Delay(200);
                if (keep()) return false;
                var files = await Task.Run(() =>
                {
                    if (!File.Exists(audio) || !File.Exists(stamp) || Link(songs) || Link(Path.Combine(songs, "Karaoke")) ||
                        Link(folder) || Link(stamp) || new FileInfo(stamp).Length > 8192) return null;
                    var proof = ProtectedData.Unprotect(File.ReadAllBytes(stamp), Purpose, DataProtectionScope.CurrentUser);
                    var group = Members(audio).Append(stamp).Select(f => new FileInfo(f)).ToArray();
                    foreach (var f in group) f.Refresh();
                    return proof.AsSpan().SequenceEqual(Proof(audio)) ? group : null;
                });
                if (files == null || keep() || Link(folder) || Link(songs) || Link(Path.Combine(songs, "Karaoke"))) return false;
                foreach (var file in files)
                {
                    var current = new FileInfo(file.FullName);
                    if (!current.Exists || Link(file.FullName) || current.LastWriteTimeUtc != file.LastWriteTimeUtc ||
                        current.Length != file.Length) return false;
                }
                foreach (var file in files) file.Delete();
                try { Directory.Delete(folder, false); } catch (IOException) { }
                return true;
            }
            catch (IOException) { }
            catch (Exception ex) when (ex is CryptographicException or UnauthorizedAccessException or ArgumentException)
            { return false; }
        }
        return false;
    }
}
