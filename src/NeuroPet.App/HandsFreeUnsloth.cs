using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace NeuroPet.App;

// Dedicated local, audio-only conversation. No screen capture, hosted fallback,
// chat window, automatic commands or persistent transcript.
internal sealed class HandsFreeUnsloth
{
    private static readonly HttpClient Local = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 2_000_000 };
    private readonly HttpClient _client;
    private readonly List<Dictionary<string, string>> _history = new();
    private string _model = "";
    private long _generation;
    internal HandsFreeUnsloth(HttpClient? client = null) => _client = client ?? Local;

    internal void Clear() { _history.Clear(); _model = ""; _generation++; }

    internal async Task<string> Ask(string model, string token, string personality, string prompt, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(prompt))
            throw new ArgumentException("Select the saved local Unsloth model and token.");
        if (_model != model) { Clear(); _model = model; }
        long generation = _generation;
        var messages = new List<Dictionary<string, string>> { new() { ["role"] = "system", ["content"] = personality } };
        messages.AddRange(_history);
        messages.Add(new() { ["role"] = "user", ["content"] = prompt });
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:8888/v1/chat/completions")
        { Content = JsonContent.Create(new { model, messages, stream = false }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        string? reply = json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        ct.ThrowIfCancellationRequested();
        if (generation != _generation) throw new OperationCanceledException();
        if (string.IsNullOrWhiteSpace(reply)) throw new InvalidOperationException("Local model returned no response.");
        _history.Add(new() { ["role"] = "user", ["content"] = prompt });
        _history.Add(new() { ["role"] = "assistant", ["content"] = reply });
        if (_history.Count > 20) _history.RemoveRange(0, _history.Count - 20);
        return reply;
    }
}
