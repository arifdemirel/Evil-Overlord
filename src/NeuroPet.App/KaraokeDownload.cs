using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using NeuroPet.Core;

namespace NeuroPet.App;

// Only explicit actions in the song picker may start a transfer. No download queue or retries.
internal static class KaraokeDownload
{
    private const int Limit = 80_000_000;
    private static readonly SemaphoreSlim Slot = new(1, 1);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

    internal static Uri? Address(KaraokeEntry entry)
    {
        if (!KaraokeRequests.ValidId(entry.Id) || entry.RecordingPath is not { Length: > 0 and <= 1024 } path) return null;
        if (path.StartsWith('/')) path = path[1..];
        var parts = path.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            string part = Uri.UnescapeDataString(parts[i]);
            if (part is "" or "." or ".." || part.Any(char.IsControl) || part.IndexOfAny(['/', '\\', ':']) >= 0 ||
                Regex.IsMatch(part, "%[0-9a-fA-F]{2}")) return null;
            parts[i] = Uri.EscapeDataString(part);
        }
        if (Path.GetExtension(parts[^1]).ToLowerInvariant() is not (".mp3" or ".wav" or ".wma" or ".m4a")) return null;
        string origin = parts[0] == "uploads" ? "https://idk.neurokaraoke.com/" : "https://storage.neurokaraoke.com/";
        return new Uri(origin + string.Join('/', parts));
    }

    private static string FileName(KaraokeEntry entry, string extension)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(entry.Label.Take(100).Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        if (name.Length > 0 && char.IsHighSurrogate(name[^1])) name = name[..^1];
        if (name.Length == 0 || Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]) *(?:\.|$)", RegexOptions.IgnoreCase))
            name = "Recording " + entry.Id;
        return name + extension;
    }

    private static bool HasHeader(ReadOnlySpan<byte> data, string extension) => data.Length >= 12 && extension switch
    {
        ".mp3" => data.StartsWith("ID3"u8) || data[0] == 0xff && (data[1] & 0xe0) == 0xe0,
        ".wav" => data.StartsWith("RIFF"u8) && data[8..].StartsWith("WAVE"u8),
        ".m4a" => data[4..].StartsWith("ftyp"u8),
        ".wma" => data.StartsWith((ReadOnlySpan<byte>)[0x30, 0x26, 0xb2, 0x75, 0x8e, 0x66, 0xcf, 0x11]),
        _ => false
    };

    private static async Task<string?> GetCaptionsAsync(HttpClient client, string id, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await client.GetAsync($"https://api.neurokaraoke.com/api/songs/{id}/lyrics",
                HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK) return null;
            await response.Content.LoadIntoBufferAsync(1_000_000, timeout.Token).ConfigureAwait(false);
            return CatalogCaptions.ConvertToLrc(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
        }
        catch (Exception ex) when (KaraokeRequests.Recoverable(ex) && !token.IsCancellationRequested)
        {
            // The selected audio is usable even when the optional timing service fails.
            return null;
        }
    }

    internal static async Task<string?> SaveAsync(KaraokeEntry entry, string songs, IProgress<int> progress,
        CancellationToken token, HttpClient? client = null, bool captions = false)
    {
        var uri = Address(entry) ?? throw new InvalidDataException();
        if (!Slot.Wait(0, token)) return null;
        try
        {
            // Another pet may have saved the same result since this picker matched it.
            if (KaraokeCopies.FindSaved(songs, entry.Id, token) is { } saved) return saved;

            using var response = await (client ?? Client).GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            long? size = response.Content.Headers.ContentLength;
            if (response.StatusCode != HttpStatusCode.OK || size is 0 or > Limit) throw new InvalidDataException();
            string ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
            var staging = Directory.CreateTempSubdirectory("EvilPet-");
            string path = Path.Combine(staging.FullName, FileName(entry, ext));
            try
            {
                await using (var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
                await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    byte[] buffer = new byte[81920];
                    int total = 0, last = -1;
                    int count = await input.ReadAtLeastAsync(buffer, 12, false, token).ConfigureAwait(false);
                    if (!HasHeader(buffer.AsSpan(0, count), ext)) throw new InvalidDataException();
                    while (count > 0)
                    {
                        total += count;
                        if (total > Limit || total > size) throw new InvalidDataException();
                        await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                        if (size is > 0)
                        {
                            int percent = (int)(total * 100L / size.Value);
                            if (percent != last) progress.Report(last = percent);
                        }
                        count = await input.ReadAsync(buffer, token).ConfigureAwait(false);
                    }
                    if (size.HasValue && total != size.Value) throw new InvalidDataException();
                }
                token.ThrowIfCancellationRequested();
                progress.Report(100);
                if (captions && entry.HasLyrics && await GetCaptionsAsync(client ?? Client, entry.Id, token).ConfigureAwait(false) is { } lrc)
                    await File.WriteAllTextAsync(Path.ChangeExtension(path, ".lrc"), lrc, token).ConfigureAwait(false);
                RecordingScore.TryCreate(path, token);
                return KaraokeCopies.Import(songs, path, entry.Id, true, token);
            }
            finally
            {
                File.Delete(Path.ChangeExtension(path, ".sing"));
                File.Delete(Path.ChangeExtension(path, ".lrc"));
                File.Delete(path);
                staging.Delete();
            }
        }
        finally { Slot.Release(); }
    }
}
