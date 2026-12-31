
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
namespace NeuroPet.App;

public sealed class UnslothChatWindow : Window
{
    private static readonly HttpClient Client = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(90) };
    private readonly System.Windows.Controls.ComboBox _model = new() { IsEditable = true };
    private readonly Button _models = new() { Content = "Find loaded models", Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
    private readonly PasswordBox _token = new() { MaxLength = 2048 };
    private readonly System.Windows.Controls.CheckBox _remember = new() { Content = "Remember token on this PC (Windows protected)", Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _credentialStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private string? _savedToken;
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
    private string _lastModel = "";
    private readonly Action<string> _onReply;
    private readonly Action<string> _onModelChanged;
    public UnslothChatWindow(string character, Action<string> onReply, string modelName, Action<string> onModelChanged, Func<string, string> personality, Func<string, LocalPetReply?>? command = null)
    {
        _character = character;
        _command = command;
        _personality = personality;
        _onReply = onReply;
        _onModelChanged = onModelChanged; _model.Text = modelName ?? "";
        Title = "Local chat (Unsloth)"; Width = 430; Height = 620; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = "Uses Unsloth Studio at 127.0.0.1:8888. Enter sends; Shift+Enter adds a line.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = "Installed model name", Margin = new Thickness(0, 8, 0, 2) });
        panel.Children.Add(_model);
        panel.Children.Add(new TextBlock { Text = "Unsloth API token", Margin = new Thickness(0, 8, 0, 2) });
        panel.Children.Add(_token);
        panel.Children.Add(_remember);
        panel.Children.Add(_credentialStatus);
        try
        {
            _savedToken = UnslothTokenStore.Load(UnslothTokenStore.DefaultPath);
            if (!string.IsNullOrWhiteSpace(_savedToken)) { _token.Password = _savedToken; _remember.IsChecked = true; }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        { _credentialStatus.Text = "Saved token could not be read. Enter it again to replace it."; }
        _remember.Checked += (_, _) => RememberToken();
        _remember.Unchecked += (_, _) => ForgetToken();
        panel.Children.Add(_models);
        _models.Click += async (_, _) => await FindModelsAsync();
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
        Closed += (_, _) => { _closing.Cancel(); _onModelChanged(_model.Text.Trim()); };
    }
    private void RememberToken()
    {
        if (_remember.IsChecked != true || string.IsNullOrWhiteSpace(_token.Password)) return;
        if (string.Equals(_savedToken, _token.Password, StringComparison.Ordinal)) return;
        try
        {
            UnslothTokenStore.Save(UnslothTokenStore.DefaultPath, _token.Password);
            _savedToken = _token.Password;
            _credentialStatus.Text = "Token remembered for this Windows user.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            _credentialStatus.Text = "Could not save the token securely. It remains session only.";
        }
    }

    private void ForgetToken()
    {
        try
        {
            UnslothTokenStore.Forget(UnslothTokenStore.DefaultPath);
            _savedToken = null;
            _credentialStatus.Text = "Saved token removed; current input is session only.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _credentialStatus.Text = "Could not remove the saved token. Try unchecking again.";
        }
    }

    private async Task FindModelsAsync()
    {
        if (_request != null || _closing.IsCancellationRequested) return;
        _remember.IsEnabled = _models.IsEnabled = _send.IsEnabled = _reset.IsEnabled = _model.IsEnabled = _token.IsEnabled = _prompt.IsEnabled = _screen.IsEnabled = false;
        _status.Text = "Finding models...";
        var request = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _request = request;
        _cancel.IsEnabled = true;
        try
        {
            using var apiRequest = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:8888/v1/models");
            if (!string.IsNullOrWhiteSpace(_token.Password)) apiRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token.Password);
            using var response = await Client.SendAsync(apiRequest, request.Token);
            response.EnsureSuccessStatusCode();
            RememberToken();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(request.Token));
            request.Token.ThrowIfCancellationRequested();
            var ids = new List<string>();
            foreach (var item in json.RootElement.GetProperty("data").EnumerateArray())
            {
                if (item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(id.GetString())) ids.Add(id.GetString()!);
            }
            var current = _model.Text;
            _model.Items.Clear();
            foreach (var id in ids) _model.Items.Add(id);
            _model.Text = ids.Count == 1 ? ids[0] : current;
            _status.Text = ids.Count == 0 ? "No models reported by Studio." : ids.Count == 1 ? "Loaded model selected." : "Choose a model from the list.";
        }
        catch (OperationCanceledException)
        {
            if (!_closing.IsCancellationRequested) _status.Text = request.IsCancellationRequested ? "Cancelled." : "Model lookup timed out.";
        }
        catch (Exception ex)
        {
            if (!_closing.IsCancellationRequested) _status.Text = $"Model lookup failed: {ex.Message}";
        }
        finally
        {
            _request = null;
            _cancel.IsEnabled = false;
            request.Dispose();
            _remember.IsEnabled = _models.IsEnabled = _send.IsEnabled = _reset.IsEnabled = _model.IsEnabled = _token.IsEnabled = _prompt.IsEnabled = _screen.IsEnabled = true;
        }
    }
    private async Task SendAsync()
    {
        if (_request != null || _closing.IsCancellationRequested) return;
        var model = _model.Text.Trim();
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
        if (model.Length == 0 || prompt.Length == 0) { _status.Text = "Enter a model name and message."; return; }
        if (model != _lastModel) { _messages.Clear(); _lastModel = model; }
        _remember.IsEnabled = _token.IsEnabled = _models.IsEnabled = false;
        var includeScreen = _screen.IsChecked == true; _screen.IsChecked = false; _screen.IsEnabled = false; _reset.IsEnabled = _send.IsEnabled = _prompt.IsEnabled = _model.IsEnabled = false;
        _status.Text = "Waiting for local model...";
        var request = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token); _request = request; _cancel.IsEnabled = true;
        try
        {
            string? image = null; if (includeScreen) { var bounds = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).Bounds; WindowState = System.Windows.WindowState.Minimized; try { await Task.Delay(300, request.Token); image = await Task.Run(() => CaptureScreen(bounds), request.Token); request.Token.ThrowIfCancellationRequested(); } finally { if (!_closing.IsCancellationRequested) { WindowState = System.Windows.WindowState.Normal; Activate(); } } }
            var messages = new List<object>(_messages);
            messages.Insert(0, new Dictionary<string, string> { ["role"] = "system", ["content"] = HandsFreeUnsloth.SpokenPersona(_personality(prompt)) });
            if (image == null) messages.Add(new { role = "user", content = (object)prompt }); else messages.Add(new { role = "user", content = (object)new object[] { new { type = "text", text = prompt }, new { type = "image_url", image_url = new { url = "data:image/jpeg;base64," + image } } } });
            using var apiRequest = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:8888/v1/chat/completions") { Content = JsonContent.Create(new { model, messages, stream = false }) };
            if (!string.IsNullOrWhiteSpace(_token.Password)) apiRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token.Password);
            using var response = await Client.SendAsync(apiRequest, request.Token);
            response.EnsureSuccessStatusCode();
            RememberToken();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(request.Token));
            request.Token.ThrowIfCancellationRequested();
            _onModelChanged(model);
            var reply = json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            if (reply != null) reply = HandsFreeUnsloth.SpokenReply(reply);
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
        catch (Exception ex)
        {
            _status.Text = $"Local chat failed: {ex.Message}";
        }
        finally
        {
            _screen.IsEnabled = true; _request = null; _cancel.IsEnabled = false; request.Dispose(); _reset.IsEnabled = _send.IsEnabled = _prompt.IsEnabled = _model.IsEnabled = true;
            _remember.IsEnabled = _token.IsEnabled = _models.IsEnabled = true;
        }
    }

    private static string CaptureScreen(System.Drawing.Rectangle bounds) { using var source = new System.Drawing.Bitmap(bounds.Width, bounds.Height); using (var graphics = System.Drawing.Graphics.FromImage(source)) graphics.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size); var scale = Math.Min(1.0, 1600.0 / Math.Max(bounds.Width, bounds.Height)); using var resized = new System.Drawing.Bitmap(source, new System.Drawing.Size(Math.Max(1, (int)(bounds.Width * scale)), Math.Max(1, (int)(bounds.Height * scale)))); using var stream = new System.IO.MemoryStream(); resized.Save(stream, System.Drawing.Imaging.ImageFormat.Jpeg); return Convert.ToBase64String(stream.ToArray()); }
}