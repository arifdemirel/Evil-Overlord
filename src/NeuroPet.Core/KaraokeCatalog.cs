using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NeuroPet.Core;

public sealed record KaraokeEntry(string Id, string Title, string Singers, string Artists, string Date, int Seconds)
{
    public string? RecordingPath { get; init; }
    public bool HasLyrics { get; init; }
    public string Label => string.IsNullOrEmpty(Singers) ? Title : Singers + " - " + Title;
    public string Details => string.Join("   ·   ", new[] { Artists, Date, Seconds > 0 ? $"{Seconds / 60}:{Seconds % 60:00}" : "" }
        .Where(s => s.Length > 0));

    public string? Match(IEnumerable<string> files) => SongRequests.Match(this, files);
}

public sealed record KaraokePage(IReadOnlyList<KaraokeEntry> Items, int Total, bool HasMore);

public static class KaraokeCatalog
{
    private const int PageSize = 25;
    // Metadata only. Never follow a redirect, media locator or lyrics link from a result.
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 1024 * 1024 };

    public static async Task<KaraokePage> Search(string query, int page, CancellationToken token, HttpClient? client = null)
    {
        query = query.Trim();
        if (query.Length > 160 || page is < 0 or > 10000) throw new ArgumentOutOfRangeException();
        using var result = await (client ?? Client).PostAsJsonAsync("https://api.neurokaraoke.com/api/songs",
            new { search = query.Length > 0 ? query : null, page, pageSize = PageSize, sortBy = "KaraokeDate", sortDesc = true }, token)
            .ConfigureAwait(false);
        result.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("items", out var rows) ||
            rows.ValueKind != JsonValueKind.Array) throw new JsonException();
        static int Number(JsonElement row, string key) =>
            row.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? Math.Max(0, n) : 0;
        static string Clean(JsonElement v) => v.ValueKind == JsonValueKind.String &&
            v.GetString() is { Length: <= 200 } s && !s.Any(char.IsControl) ? s.Trim() : "";
        static string Text(JsonElement row, string key) => row.TryGetProperty(key, out var v) ? Clean(v) : "";
        static string Names(JsonElement row, string key) =>
            row.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Array
                ? string.Join(" & ", a.EnumerateArray().Take(8).Select(Clean).Where(x => x.Length > 0)) : "";
        var entries = new List<KaraokeEntry>();
        var seen = new HashSet<string>();
        foreach (var row in rows.EnumerateArray().Take(PageSize))
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            string id = Text(row, "id"), title = Text(row, "title"), date = Text(row, "streamDate");
            if (title.Length == 0 || !Regex.IsMatch(id, "^[A-Za-z0-9-]{8,64}$") || !seen.Add(id)) continue;
            entries.Add(new(id, title, Names(row, "coverArtists"), Names(row, "originalArtists"),
                date.Length >= 10 ? date[..10] : "", Number(row, "duration"))
            {
                HasLyrics = row.TryGetProperty("hasLyrics", out var lyrics) && lyrics.ValueKind == JsonValueKind.True,
                RecordingPath = row.TryGetProperty("absolutePath", out var path) && path.ValueKind == JsonValueKind.String &&
                    path.GetString() is { Length: > 0 and <= 1024 } value && !value.Contains("://") ? value : null
            });
        }
        int total = Number(root, "totalCount");
        return new(entries, total, page < 10000 && rows.GetArrayLength() > 0 && (page + 1) * PageSize < total);
    }
}
