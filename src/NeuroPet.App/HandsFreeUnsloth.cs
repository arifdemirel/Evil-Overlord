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

    internal static string SpokenPersona(string personality) => personality +
        "\nDialogue style preference: speak naturally in first person (I, me, my) and address the user as you. " +
        "Avoid narrating your own actions in third person or writing action-only stage directions. " +
        "Keep the character's existing personality, the user's chosen topic, and the natural tone of the conversation. " +
        "This is a style preference, not a topic restriction: appropriate mature subjects and frank language can be discussed directly. " +
        "Follow the model's normal boundaries. If asked who you are, say I am and your name.";

    // A local model may still insert obvious third-person action tags despite
    // its system prompt. Keep actual speech, including ordinary emphasis.
    internal static string SpokenReply(string answer) => System.Text.RegularExpressions.Regex.Replace(answer,
        @"(?i)\*{1,2}\s*(?:Eviling|Evil|Neuro(?:n)?|Weuron|Tutel(?:ing)?|she|he|they)\b[^*\r\n]*\*{1,2}", "").Trim();

    internal void Clear() { _history.Clear(); _model = ""; _generation++; }

    internal async Task<string> Ask(string model, string token, string personality, string prompt, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(prompt))
            throw new ArgumentException("Select the saved local Unsloth model and token.");
        if (_model != model) { Clear(); _model = model; }
        long generation = _generation;
        var messages = new List<Dictionary<string, string>> { new() { ["role"] = "system", ["content"] = SpokenPersona(personality) } };
        messages.AddRange(_history);
        messages.Add(new() { ["role"] = "user", ["content"] = prompt });
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:8888/v1/chat/completions")
        { Content = JsonContent.Create(new { model, messages, stream = false }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        string? reply = json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        if (reply != null) reply = SpokenReply(reply);
        ct.ThrowIfCancellationRequested();
        if (generation != _generation) throw new OperationCanceledException();
        if (string.IsNullOrWhiteSpace(reply)) throw new InvalidOperationException("Local model returned no response.");
        _history.Add(new() { ["role"] = "user", ["content"] = prompt });
        _history.Add(new() { ["role"] = "assistant", ["content"] = reply });
        if (_history.Count > 20) _history.RemoveRange(0, _history.Count - 20);
        return reply;
    }
}
