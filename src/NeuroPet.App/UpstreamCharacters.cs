using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using NeuroPet.Core.Deployment;
using static System.Buffers.Binary.BinaryPrimitives;

namespace NeuroPet.App;

// Only local path names and checksums ship with the app. Ignore all other ZIP entries.
internal static class UpstreamCharacters
{
    internal const string Url = "https://github.com/Weiwei1129/NeuroPet/releases/latest/download/NeuroPet_lite.zip";
    private const string Prefix = "NeuroPet/";
    private static readonly HttpClient GitHub = new() { Timeout = TimeSpan.FromSeconds(45) };
    private sealed record Expected(string Path, int Size, string Digest);
    private static readonly Dictionary<string, Expected> Files = LoadManifest();

    private static Dictionary<string, Expected> LoadManifest()
    {
        using var reader = new StreamReader(typeof(UpstreamCharacters).Assembly
            .GetManifestResourceStream("EvilPet.OptionalCharacters.tsv")!);
        var files = new Dictionary<string, Expected>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            files.Add(Prefix + fields[2], new(fields[2], int.Parse(fields[1]), fields[0]));
        }
        return files;
    }

    private static InvalidDataException Mismatch() =>
        new("This version of NeuroPet_lite.zip does not match the reviewed character files. Try a compatible local ZIP.");

    internal static bool Installed(string app, CancellationToken token)
    {
        foreach (var file in Files.Values)
        {
            token.ThrowIfCancellationRequested();
            var path = Path.Combine(AssetPack.Root(app), file.Path);
            if (!File.Exists(path)) return false;
            using var input = File.OpenRead(path);
            if (input.Length != file.Size || Convert.ToHexString(SHA256.HashData(input)) != file.Digest) return false;
        }
        return true;
    }

    // Run off the dispatcher. Stage only after every expected file has been verified.
    internal static async Task<bool> Stage(string app, string? local, IProgress<int>? progress,
        CancellationToken token, HttpClient? client = null)
    {
        if (!AssetPack.Ready(app)) throw new InvalidOperationException("Install the English asset pack first.");
        if (AssetPack.Pending(app)) throw new InvalidOperationException("Restart to finish the pending installation first.");
        if (Installed(app, token)) return false;
        using Stream input = local == null ? await Download(client ?? GitHub, progress, token) : File.OpenRead(local);
        if (input.Length > 1024L * 1024 * 1024) throw Mismatch();
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        var verified = new Dictionary<string, byte[]>();
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (!Files.TryGetValue(entry.FullName, out var file)) continue;
            if (entry.Length != file.Size || entry.CompressedLength > file.Size + 1024 ||
                verified.ContainsKey(file.Path)) throw Mismatch();
            using var data = entry.Open();
            var bytes = new byte[file.Size];
            data.ReadExactly(bytes);
            if (data.ReadByte() != -1 || Convert.ToHexString(SHA256.HashData(bytes)) != file.Digest) throw Mismatch();
            verified.Add(file.Path, bytes);
        }
        if (verified.Count != Files.Count) throw Mismatch();
        progress?.Report(90);
        AssetPack.StageCharacters(app, verified, token);
        progress?.Report(100);
        return true;
    }

    // The upstream ZIP is hundreds of MB. Fetch its index and only contiguous runs of
    // approved entries. Build a small in-memory ZIP for the standard .NET reader.
    private static async Task<Stream> Download(HttpClient client, IProgress<int>? progress, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        Uri uri = new(Url);
        long length = 0;
        async Task<byte[]> Range(long start, int count)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Range = new(start, start + count - 1);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            var range = response.Content.Headers.ContentRange;
            if (response.StatusCode != HttpStatusCode.PartialContent || range?.Unit != "bytes" ||
                range.From != start || range.To != start + count - 1 || range.Length is not (> 22 and <= 1073741824) ||
                length != 0 && range.Length != length || response.Content.Headers.ContentLength != count)
                throw new InvalidDataException("GitHub did not return the requested ZIP section. Choose a local NeuroPet ZIP instead.");
            length = range.Length.Value;
            uri = response.RequestMessage?.RequestUri ?? uri;
            if (uri.Scheme != Uri.UriSchemeHttps) throw Mismatch();
            var bytes = new byte[count];
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            await stream.ReadExactlyAsync(bytes, ct);
            return bytes;
        }

        await Range(0, 1);
        byte[] end = await Range(length - 22, 22);
        int size = ReadInt32LittleEndian(end.AsSpan(12)), offset = ReadInt32LittleEndian(end.AsSpan(16));
        if (ReadInt32LittleEndian(end) != 0x06054b50 || ReadInt32LittleEndian(end.AsSpan(4)) != 0 ||
            ReadUInt16LittleEndian(end.AsSpan(20)) != 0 || size is <= 0 or > 4194304 ||
            offset < 0 || (long)offset + size != length - 22) throw Mismatch();
        byte[] index = await Range(offset, size);
        var entries = SelectEntries(index, offset);
        progress?.Report(15);
        var result = new MemoryStream();
        int requests = 0;
        for (int i = 0; i < entries.Count;)
        {
            int start = entries[i].Start, stop = start;
            do
            {
                var item = entries[i++];
                WriteInt32LittleEndian(index.AsSpan(item.Index + 42), checked((int)result.Position + stop - start));
                stop = item.End;
            } while (i < entries.Count && entries[i].Start == stop);
            if (++requests > 16) throw Mismatch();
            byte[] block = await Range(start, stop - start);
            result.Write(block);
            progress?.Report(15 + 70 * i / entries.Count);
        }
        int directory = (int)result.Position;
        foreach (var item in entries) result.Write(index, item.Index, item.RecordLength);
        WriteUInt16LittleEndian(end.AsSpan(8), (ushort)entries.Count);
        WriteUInt16LittleEndian(end.AsSpan(10), (ushort)entries.Count);
        WriteInt32LittleEndian(end.AsSpan(12), (int)result.Position - directory);
        WriteInt32LittleEndian(end.AsSpan(16), directory);
        result.Write(end);
        result.Position = 0;
        return result;
    }

    private record Entry(int Start, int End, int Index, int RecordLength);

    // Accept only the simple single-volume layout used by NeuroPet_lite. Reject
    // overlap, duplicate names, descriptors, ZIP64 and unexpected payload sizes.
    private static List<Entry> SelectEntries(byte[] index, int directory)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<Entry>();
        var offsets = new SortedSet<int> { directory };
        int pos = 0;
        while (pos < index.Length)
        {
            var record = index.AsSpan(pos);
            if (record.Length < 46 || ReadInt32LittleEndian(record) != 0x02014b50) throw Mismatch();
            int nameLength = ReadUInt16LittleEndian(record[28..]);
            int size = 46 + nameLength + ReadUInt16LittleEndian(record[30..]) + ReadUInt16LittleEndian(record[32..]);
            int start = ReadInt32LittleEndian(record[42..]);
            if (size > record.Length || start < 0 || start >= directory || !offsets.Add(start) || offsets.Count > 30000)
                throw Mismatch();
            var name = Encoding.UTF8.GetString(record.Slice(46, nameLength));
            if (Files.TryGetValue(name, out var file))
            {
                int compressed = ReadInt32LittleEndian(record[20..]);
                if (!found.Add(name) || ReadInt32LittleEndian(record[24..]) != file.Size ||
                    compressed <= 0 || compressed > file.Size + 1024 || ReadUInt16LittleEndian(record[10..]) is not (0 or 8) ||
                    (ReadUInt16LittleEndian(record[8..]) & 9) != 0) throw Mismatch();
                entries.Add(new(start, checked(start + 30 + nameLength + compressed), pos, size));
            }
            pos += size;
        }
        if (entries.Count != Files.Count) throw Mismatch();
        entries.Sort((a,b) => a.Start.CompareTo(b.Start));
        foreach (var item in entries)
            if (item.End > directory || offsets.GetViewBetween(item.Start + 1, directory).Min != item.End)
                throw Mismatch();
        return entries;
    }
}
