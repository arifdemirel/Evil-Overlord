using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace NeuroPet.App;

internal partial record Addon
{
    private sealed record SourceRate(Uri Url, double Rate);
    private sealed class SlowTransfer(double rate) : IOException { public double Rate => rate; }

    internal static bool ShouldSwitch(double speed, double alternative) => speed * 3 < alternative;

    private static string[] Addresses(string urls) => urls.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    internal static bool ValidSources(string urls) => Addresses(urls) is { Length: > 0 and <= 8 } addresses &&
        addresses.All(s => Uri.TryCreate(s, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
            uri.UserInfo.Length == 0 && uri.Host.Length > 0);
    private static Uri[] Sources(string urls) => Addresses(urls).Distinct().Select(s => new Uri(s)).ToArray();

    private static async Task<List<SourceRate>> RankSources(HttpClient client, Uri[] urls, long length, long offset,
        IProgress<string> progress, CancellationToken ct)
    {
        if (urls.Length == 1 || length < 8_000_000) return urls.Select(u => new SourceRate(u, 0)).ToList();
        progress.Report("Comparing download sources…");
        var scores = await Task.WhenAll(urls.Select(Probe));
        ct.ThrowIfCancellationRequested();
        return scores.OrderByDescending(s => s.Rate).ToList();

        async Task<SourceRate> Probe(Uri url)
        {
            // Sample without touching the partial file. A failed probe stays available as a fallback.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            int limit = (int)Math.Min(length - offset, 12_000_000);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(offset, offset + limit - 1);
            int read = 0;
            var timer = Stopwatch.StartNew();
            try
            {
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase) ||
                    response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent) ||
                    response.StatusCode == HttpStatusCode.PartialContent &&
                    (response.Content.Headers.ContentRange?.From != offset || response.Content.Headers.ContentRange?.Length != length))
                    return new(url, 0);
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                var buffer = new byte[32768];
                while (read < limit && timer.Elapsed.TotalSeconds < 3)
                {
                    int count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, limit - read)), timeout.Token);
                    if (count == 0) break;
                    read += count;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or HttpRequestException or OperationCanceledException)
            { return new(url, 0); }
            return new(url, read / Math.Max(.05, timer.Elapsed.TotalSeconds));
        }
    }
}
