using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NeuroPet.Core;

public record ChatTurn([property: JsonPropertyName("role")] string Role, [property: JsonPropertyName("content")] string Content);

public sealed class HostedChat
{
    public static readonly IReadOnlyDictionary<string,string> Providers = new Dictionary<string,string>
    {
        ["DeepSeek"] = "https://api.deepseek.com",
        ["Qwen"] = "https://dashscope.aliyuncs.com/compatible-mode/v1",
        ["SiliconFlow"] = "https://api.siliconflow.cn/v1",
        ["Kimi"] = "https://api.moonshot.cn/v1",
        ["GLM"] = "https://open.bigmodel.cn/api/paas/v4",
        ["OpenAI"] = "https://api.openai.com/v1",
        ["Gemini"] = "https://generativelanguage.googleapis.com/v1beta/openai",
        ["Claude"] = "https://api.anthropic.com/v1",
        ["Groq"] = "https://api.groq.com/openai/v1",
        ["OpenRouter"] = "https://openrouter.ai/api/v1",
        ["Custom HTTPS"] = ""
    };

    private static readonly HttpClient DefaultClient = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 4_194_304 };
    private readonly HttpClient _http;
    private readonly Uri _base;
    private readonly bool _claude;

    public HostedChat(string provider, string customUrl = "", HttpClient? client = null)
    {
        _http = client ?? DefaultClient;
        _claude = provider == "Claude";
        string address = provider == "Custom HTTPS" ? customUrl.Trim() : Providers[provider];
        if (!Uri.TryCreate(address.TrimEnd('/') + "/", UriKind.Absolute, out var uri) || uri.Scheme != "https"
            || uri.UserInfo.Length + uri.Query.Length + uri.Fragment.Length != 0 || uri.IsLoopback)
            throw new ArgumentException("Enter the provider's HTTPS API base address.");
        _base = uri;
    }

    private async Task<JsonDocument> Request(string path, string token, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, new Uri(_base, path));
        if (_claude)
        {
            request.Headers.Add("x-api-key", token);
            request.Headers.Add("anthropic-version", "2023-06-01");
        }
        else request.Headers.Authorization = new("Bearer", token);
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
    }

    public async Task<string[]> Models(string token, CancellationToken ct)
    {
        using var result = await Request("models", token, null, ct).ConfigureAwait(false);
        return result.RootElement.GetProperty("data").EnumerateArray().Select(m => m.GetProperty("id").GetString()!)
            .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().Order().ToArray();
    }

    public async Task<string> Reply(string token, string model, string system, IReadOnlyList<ChatTurn> turns, CancellationToken ct)
    {
        object body = _claude
            ? new { model, system, messages = turns, max_tokens = 512 }
            : new { model, messages = turns.Prepend(new ChatTurn("system", system)), stream = false };
        using var result = await Request(_claude ? "messages" : "chat/completions", token, body, ct).ConfigureAwait(false);
        var root = result.RootElement;
        var answer = _claude
            ? string.Concat(root.GetProperty("content").EnumerateArray().Where(b => b.GetProperty("type").GetString() == "text")
                .Select(b => b.GetProperty("text").GetString()))
            : root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        return !string.IsNullOrWhiteSpace(answer) ? answer.Trim() : throw new JsonException("No text in reply.");
    }
}
