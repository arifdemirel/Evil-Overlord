using TextBox = System.Windows.Controls.TextBox;
using Button = System.Windows.Controls.Button;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NeuroPet.Core;
namespace NeuroPet.App;
public sealed class LocalChatWindow : Window
{
    private static readonly HttpClient Client = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(90) };
    private readonly TextBox _model = new();
    private readonly TextBox _visionModel = new();
    private readonly TextBox _prompt = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 70, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox _transcript = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _send = new() { Content = "Send", Padding = new Thickness(18, 4, 18, 4), HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
    private readonly Button _reset = new() { Content = "Clear conversation", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 8, 0) };
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _request;
    private readonly Button _cancel = new() { Content = "Cancel", IsEnabled = false, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 8, 0) };
    private readonly System.Windows.Controls.CheckBox _screen = new() { Content = "Include this screen once (local vision model)", Margin = new Thickness(0, 6, 0, 0) };
    private readonly List<Dictionary<string, string>> _messages = new();
    private readonly string _character;
    private readonly Func<string, string> _personality;
    private readonly Func<string, LocalPetReply?>? _command;
    private readonly string _endpoint;
    private readonly OllamaOptions _options;
    private string _lastModel = "";
    private readonly Action<string> _onReply;
    private readonly Action<string> _onModelChanged;
    public LocalChatWindow(string character, Action<string> onReply, string modelName, Action<string> onModelChanged, Func<string, string> personality, Func<string, LocalPetReply?>? command = null, string? visionModelName = null, Action<string>? onVisionModelChanged = null, OllamaOptions? options = null)
    {
        _character = character;
        _command = command;
        _personality = personality;
        _onReply = onReply;
        _onModelChanged = onModelChanged;
        _model.Text = string.IsNullOrWhiteSpace(modelName) && Addon.Chat.Running ? "qwen2.5:1.5b" : modelName ?? "";
        _visionModel.Text = visionModelName ?? "";
        _options = (options ?? new()).Normalize();
        _endpoint = _options.Endpoint(Addon.OllamaUrl);
        _screen.IsEnabled = _options.OnDevice();
        if (!_screen.IsEnabled) _screen.Content = "Screen context is disabled for remote servers.";
        Title = "Chat (Ollama)"; Width = 450; Height = 680; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = $"Uses Ollama at {_endpoint}. Start Ollama first. Model downloads are optional.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = "Ollama model name (e.g. llama3.2)", Margin = new Thickness(0, 8, 0, 2) });
        panel.Children.Add(_model);
        var download = new Button { Content = "Download model...", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = System.Windows.HorizontalAlignment.Left }; download.Click += async (_, _) => await DownloadModelAsync(_model.Text.Trim()); panel.Children.Add(download);
        panel.Children.Add(new TextBlock { Text = "Optional separate vision model (blank uses text model)", Margin = new Thickness(0, 8, 0, 2), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_visionModel);
        var downloadVision = new Button { Content = "Download vision model...", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        downloadVision.Click += async (_, _) => await DownloadModelAsync(PetSettings.SelectLocalRequestModel(_model.Text, _visionModel.Text, true)); panel.Children.Add(downloadVision);
        panel.Children.Add(new TextBlock { Text = "Conversation (last 10 turns; model change resets context)", Margin = new Thickness(0, 8, 0, 2) });
        panel.Children.Add(_transcript);
        panel.Children.Add(new TextBlock { Text = "Message", Margin = new Thickness(0, 8, 0, 2) });
        panel.Children.Add(_prompt);
        panel.Children.Add(_screen); panel.Children.Add(_status);
        var actions = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right }; actions.Children.Add(_reset); actions.Children.Add(_cancel); actions.Children.Add(_send); panel.Children.Add(actions);
        _reset.Click += (_, _) => { _messages.Clear(); _transcript.Clear(); _status.Text = ""; };
        _cancel.Click += (_, _) => _request?.Cancel();
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _send.Click += async (_, _) => await SendAsync();
        ChatInput.Bind(_prompt, _send);
        Closed += (_, _) =>
        {
            _closing.Cancel();
            var text = _model.Text.Trim(); var vision = _visionModel.Text.Trim();
            if (text != (modelName ?? "").Trim()) _onModelChanged(text);
            if (vision != (visionModelName ?? "").Trim()) onVisionModelChanged?.Invoke(vision);
        };
    }
    private async Task SendAsync()
    {
        var includeScreen = _options.OnDevice() && _screen.IsChecked == true;
        var model = PetSettings.SelectLocalRequestModel(_model.Text, _visionModel.Text, includeScreen);
        var prompt = _prompt.Text.Trim();
        if (_command?.Invoke(prompt) is { } local)
        {
            _screen.IsChecked = false;
            _transcript.AppendText($"You: {prompt}\n{local.Speaker}: {local.Text}\n\n");
            _transcript.ScrollToEnd();
            _prompt.Clear();
            _status.Text = "Pet command handled locally.";
            local.Speak();
            return;
        }
        if (!ServerApproval.Allowed("Ollama", _endpoint)) { _status.Text = "Approve the Ollama server in Settings."; return; }
        if (model.Length == 0 || prompt.Length == 0) { _status.Text = "Enter a model name and message."; return; }
        if (model != _lastModel) { _messages.Clear(); _lastModel = model; }
        _screen.IsChecked = false; _screen.IsEnabled = false; _reset.IsEnabled = _send.IsEnabled = _prompt.IsEnabled = _model.IsEnabled = _visionModel.IsEnabled = false;
        _status.Text = "Waiting for local model...";
        var request = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token); _request = request; _cancel.IsEnabled = true;
        bool offerDownload = false;
        try
        {
            string? image = null; if (includeScreen) { var bounds = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).Bounds; WindowState = System.Windows.WindowState.Minimized; try { await Task.Delay  (300, request.Token); image = await Task.Run(() => CaptureScreen(bounds), request.Token); request.Token.ThrowIfCancellationRequested(); } finally { if (!_closing.IsCancellationRequested) { WindowState = System.Windows.WindowState.Normal; Activate(); } } } var messages = new List<object>(_messages);
            messages.Insert(0, new Dictionary<string, string> { ["role"] = "system", ["content"] = _personality(prompt) });
            if (image == null) messages.Add(new Dictionary<string, string> { ["role"] = "user", ["content"] = prompt }); else messages.Add(new { role = "user", content = prompt, images = new[] { image } });
            using var response = await Client.PostAsJsonAsync(_endpoint + "/api/chat",
                _options.ChatBody(model, messages, includeScreen), request.Token);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(request.Token));
            request.Token.ThrowIfCancellationRequested();
            var reply = json.RootElement.GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(reply)) throw new InvalidOperationException("The model returned an empty response.");
            _messages.Add(new Dictionary<string, string> { ["role"] = "user", ["content"] = prompt });
            _messages.Add(new Dictionary<string, string> { ["role"] = "assistant", ["content"] = reply });
            _transcript.AppendText($"You: {prompt}\n{_character}: {reply}\n\n");
            _transcript.ScrollToEnd();
            if (_messages.Count > 20) _messages.RemoveRange(0, 2);
            _onReply(reply);
            _prompt.Clear();
            _status.Text = "";
        }
        catch (OperationCanceledException)
        {
            if (!_closing.IsCancellationRequested) _status.Text = request.IsCancellationRequested ? "Cancelled." : "Local chat timed out.";
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { if (!_closing.IsCancellationRequested) { offerDownload = true; _status.Text = "Ollama could not find the model or endpoint."; } }        
        catch (Exception ex)
        {
            _status.Text = $"Local chat failed: {ex.Message}";
        }
        finally
        {
            _screen.IsEnabled = _options.OnDevice(); _request = null; _cancel.IsEnabled = false; request.Dispose(); _reset.IsEnabled = _send.IsEnabled = _prompt.IsEnabled = _model.IsEnabled = _visionModel.IsEnabled = true;
        }
        if (offerDownload && !_closing.IsCancellationRequested) await DownloadModelAsync(model);
    }
        
    private async Task DownloadModelAsync(string model)
    {
        if (_request != null) { _status.Text = "Wait for the current request or cancel it first."; return; }
        if (!ServerApproval.Allowed("Ollama", _endpoint)) { _status.Text = "Approve the Ollama server in Settings."; return; }
        if (model.Length == 0) { _status.Text = "Enter a model name first."; return; }
        if (System.Windows.MessageBox.Show(this, $"Download '{model}' through Ollama? This uses internet bandwidth and disk space.", "Download model", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var request = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token); _request = request;
        _send.IsEnabled = _reset.IsEnabled = _screen.IsEnabled = _prompt.IsEnabled = _model.IsEnabled = _visionModel.IsEnabled = false; _cancel.IsEnabled = true;
        _status.Text = "Starting model download...";
        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
            using var message = new HttpRequestMessage(HttpMethod.Post, _endpoint + "/api/pull") { Content = JsonContent.Create(new { model, stream = true }) };
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, request.Token);
            response.EnsureSuccessStatusCode();
            using var reader = new System.IO.StreamReader(await response.Content.ReadAsStreamAsync(request.Token));
            bool success = false; string? line;
            while ((line = await reader.ReadLineAsync(request.Token)) != null) { if (line.Length == 0) continue; using var json = JsonDocument.Parse(line); var root = json.RootElement; if (root.TryGetProperty("error", out var error)) throw new InvalidOperationException(error.GetString()); if (root.TryGetProperty("status", out var status)) { var state = status.GetString() ?? ""; if (state == "success") success = true; _status.Text = "Download: " + state; if (root.TryGetProperty("completed", out var done) && root.TryGetProperty("total", out var total) && total.TryGetInt64(out var size) && size > 0 && done.TryGetInt64(out var count)) _status.Text += $" ({100.0 * count / size:F0}% of current layer)"; } }
            request.Token.ThrowIfCancellationRequested();
            if (!success) throw new InvalidOperationException("Download ended without a success response.");
            _status.Text = "Model downloaded. You can now send a message.";
        }
        catch (OperationCanceledException) { if (!_closing.IsCancellationRequested) _status.Text = "Download cancelled. Ollama may retain partial data."; }
        catch (Exception ex) { if (!_closing.IsCancellationRequested) _status.Text = $"Download failed: {ex.Message}"; }
        finally { _request = null; _cancel.IsEnabled = false; request.Dispose(); _screen.IsEnabled = _options.OnDevice(); _send.IsEnabled = _reset.IsEnabled = _prompt.IsEnabled = _model.IsEnabled = _visionModel.IsEnabled = true; }
    }    
    internal static string CaptureScreen(System.Drawing.Rectangle bounds) { using var source = new System.Drawing.Bitmap(bounds.Width, bounds.Height); using (var graphics = System.Drawing.Graphics.FromImage(source)) graphics.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size); var scale = Math.Min(1.0, 1600.0 / Math.Max(bounds.Width, bounds.Height)); using var resized = new System.Drawing.Bitmap(source, new System.Drawing.Size(Math.Max(1, (int)(bounds.Width * scale)), Math.Max(1, (int)(bounds.Height * scale)))); using var stream = new System.IO.MemoryStream(); resized.Save(stream, System.Drawing.Imaging.ImageFormat.Jpeg); return Convert.ToBase64String(stream.ToArray()); }
}
