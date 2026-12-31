using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace NeuroPet.App;

internal sealed class HostedChatWindow : Window
{
    public HostedChatWindow(string character, string personality, Action<string> respond, Func<string,LocalPetReply?> command)
    {
        Title = character + " · Online chat";
        Width = 490; Height = 655; MinWidth = 385; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new DockPanel { Margin = new Thickness(18) };
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);
        var provider = new ComboBox { ItemsSource = HostedChat.Providers.Keys };
        var url = new TextBox { Margin = new Thickness(0, 5, 0, 6) };
        var key = new PasswordBox { Padding = new Thickness(4), MaxLength = 2048 };
        var model = new ComboBox { IsEditable = true };
        var history = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(10) };
        var prompt = new TextBox { MaxLength = 4000, Padding = new Thickness(8), TextWrapping = TextWrapping.Wrap,
            MaxHeight = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) };
        var models = new Button { Content = "List models", Padding = new Thickness(8, 4, 8, 4) };
        var send = new Button { Content = "Send", IsDefault = true, Padding = new Thickness(16, 5, 16, 5) };
        var cancel = new Button { Content = "Cancel", IsEnabled = false };
        var clear = new Button { Content = "Clear conversation" };
        void Label(string text) => top.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) });
        Label("Send shares your message, pet personality and up to ten prior turns with the selected provider. Slash commands stay local.");
        top.Children.Add(provider);
        top.Children.Add(url);
        Label("API key · session only unless saved below");
        top.Children.Add(key);
        Label("Model ID");
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(models, Dock.Right);
        row.Children.Add(models); row.Children.Add(model);
        top.Children.Add(row);
        var profile = new WrapPanel { Margin = new Thickness(0,0,0,8) };
        var save = new Button { Content = "Save for this Windows user", Padding = new Thickness(6,3,6,3) };
        var forget = new Button { Content = "Forget saved key", Padding = new Thickness(6,3,6,3), Margin = new Thickness(6,0,0,0) };
        profile.Children.Add(save); profile.Children.Add(forget);
        top.Children.Add(profile);
        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(bottom);
        bottom.Children.Add(status);
        bottom.Children.Add(prompt);
        var buttons = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(clear); buttons.Children.Add(cancel); buttons.Children.Add(send);
        bottom.Children.Add(buttons);
        panel.Children.Add(history);
        Content = panel;
        var turns = new List<ChatTurn>();
        CancellationTokenSource? current = null;
        string lastModel = "";
        void Reset() { turns.Clear(); history.Clear(); status.Text = ""; }
        clear.Click += (_, _) => Reset();
        url.TextChanged += (_, _) => { key.Clear(); model.ItemsSource = null; model.Text = ""; Reset(); };
        provider.SelectionChanged += (_, _) =>
        {
            url.IsReadOnly = (string)provider.SelectedItem != "Custom HTTPS";
            url.Text = HostedChat.Providers[(string)provider.SelectedItem];
        };
        provider.SelectedIndex = 0;
        try
        {
            if (ProviderProfile.Load(ProviderProfile.DefaultPath) is { } stored)
            {
                provider.SelectedItem = stored.Provider;
                url.Text = stored.Endpoint;
                model.Text = stored.Model;
                key.Password = stored.Token;
                status.Text = "Loaded your saved provider and key.";
            }
        }
        catch { status.Text = "Could not read the saved profile for this Windows account."; }
        save.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(key.Password)) { status.Text = "Enter the API key first."; return; }
            try
            {
                new ProviderProfile((string)provider.SelectedItem, url.Text.Trim(), model.Text.Trim(), key.Password.Trim())
                    .Save(ProviderProfile.DefaultPath);
                status.Text = "Saved this provider, model and key with Windows protection.";
            }
            catch { status.Text = "Check the provider address and write access to the app folder."; }
        };
        forget.Click += (_, _) =>
        {
            try
            {
                System.IO.File.Delete(ProviderProfile.DefaultPath);
                System.IO.File.Delete(ProviderProfile.DefaultPath + ".tmp");
                key.Clear(); Reset();
                status.Text = "Saved profile cleared.";
            }
            catch { status.Text = "Could not remove the saved profile."; }
        };
        cancel.Click += (_, _) => current?.Cancel();
        Closed += (_, _) => { current?.Cancel(); key.Clear(); Reset(); };
        void Append(string input, string answer)
        {
            history.AppendText($"You: {input}\n{character}: {answer}\n\n");
            history.ScrollToEnd(); prompt.Clear(); respond(answer);
        }
        async Task Run(bool list)
        {
            if (current != null) return;
            string input = prompt.Text.Trim(), id = model.Text.Trim();
            if (!list && command(input) is { } local)
            {
                history.AppendText($"You: {input}\n{local.Speaker}: {local.Text}\n\n");
                history.ScrollToEnd(); prompt.Clear(); local.Speak();
                return;
            }
            if (key.Password.Length == 0 || (!list && (id.Length == 0 || input.Length == 0)))
            { status.Text = list ? "Enter an API key." : "Enter an API key, model ID and message."; return; }
            using var request = current = new CancellationTokenSource();
            profile.IsEnabled = provider.IsEnabled = url.IsEnabled = model.IsEnabled = key.IsEnabled = models.IsEnabled =
                clear.IsEnabled = send.IsEnabled = prompt.IsEnabled = false;
            cancel.IsEnabled = true;
            status.Text = "Waiting for provider…";
            try
            {
                var api = new HostedChat((string)provider.SelectedItem, url.Text);
                if (list)
                {
                    var ids = await api.Models(key.Password.Trim(), request.Token);
                    request.Token.ThrowIfCancellationRequested();
                    model.ItemsSource = ids;
                    model.Text = ids.Contains(id) ? id : ids.FirstOrDefault() ?? "";
                    status.Text = $"{ids.Length} models";
                    return;
                }
                if (lastModel != id) { turns.Clear(); lastModel = id; }
                var user = new ChatTurn("user", input);
                string reply = await api.Reply(key.Password.Trim(), id, $"You are {character}, a desktop pet. Keep replies short. {personality}",
                    turns.Append(user).ToArray(), request.Token);
                request.Token.ThrowIfCancellationRequested();
                turns.Add(user); turns.Add(new("assistant", reply));
                if (turns.Count > 20) turns.RemoveRange(0, 2);
                status.Text = ""; Append(input, reply);
            }
            catch (OperationCanceledException) { status.Text = "Cancelled or timed out."; }
            catch (HttpRequestException e) { status.Text = $"Provider unavailable or request rejected. {e.StatusCode}"; }
            catch (Exception) { status.Text = "Check the provider address, model and API format."; }
            finally
            {
                current = null; cancel.IsEnabled = false;
                profile.IsEnabled = provider.IsEnabled = url.IsEnabled = model.IsEnabled = key.IsEnabled = models.IsEnabled =
                    clear.IsEnabled = send.IsEnabled = prompt.IsEnabled = true;
            }
        }
        send.Click += async (_, _) => await Run(false);
        ChatInput.Bind(prompt, send);
        models.Click += async (_, _) => await Run(true);
    }
}
