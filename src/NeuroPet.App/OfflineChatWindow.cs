using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using Orientation = System.Windows.Controls.Orientation;
using Brushes = System.Windows.Media.Brushes;

namespace NeuroPet.App;

public sealed record LocalPetReply(string Speaker, string Text, Action Speak);

public sealed class OfflineChatWindow : Window
{
    private readonly TextBox _transcript = new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(12),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0)
    };
    private readonly TextBox _prompt = new()
    {
        TextWrapping = TextWrapping.Wrap, Padding = new Thickness(9), MaxLength = 2000, MaxHeight = 80,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    private readonly Action _listReminders;
    private readonly Action _refreshMic;
    internal Action? BeginDesktopDictation { get; private set; }
    internal Action? CancelDictation { get; private set; }
    public void ListReminders() => _listReminders();
    internal void RefreshMicrophoneAccess() => _refreshMic();

    public OfflineChatWindow(string character, Func<string, LocalPetReply> command,
        Func<MicrophoneConsent> getConsent, Action<MicrophoneConsent> setConsent, Func<string>? getDictationKey = null,
        Func<string, CancellationToken, Task<LocalPetReply>>? ask = null, ModelSource source = ModelSource.Scripted, Action? clearHistory = null)
    {
        var mode = source switch { ModelSource.Local => "Ollama server", ModelSource.Hosted => "Online provider", _ => "Offline chat" };
        Title = $"{character} · {mode}";
        Width = 465; Height = 475; MinWidth = 380; MinHeight = 360; FontSize = 14;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(247, 245, 250));
        var panel = new DockPanel { Margin = new Thickness(17) };
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Text = character, FontSize = 22, FontWeight = FontWeights.SemiBold });
        title.Children.Add(new TextBlock { Text = ask == null ? "Offline commands and scripted replies  ·  Memories saved locally" :
            mode + " receives free-form messages and recent turns. Commands stay local.", FontSize = 12,
            Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 12) });
        var microphone = new TextBlock { Text = "Dictate with local Whisper (port 18633).", FontSize = 12,
            Foreground = Brushes.Indigo, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        title.Children.Add(microphone);
        var micControls = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };
        var micAccess = new Button { Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(0, 0, 6, 0) };
        var windowsSettings = new Button { Content = "Windows mic settings", Padding = new Thickness(7, 4, 7, 4) };
        windowsSettings.Click += (_, _) => SpeechServices.OpenMicrophoneSettings(this);
        micControls.Children.Add(micAccess);
        micControls.Children.Add(windowsSettings);
        title.Children.Add(micControls);
        _refreshMic = SpeechServices.BindInput(this, _prompt, microphone, micAccess, getConsent, setConsent,
            bindShortcut: (start, stop) => { BeginDesktopDictation = start; CancelDictation = stop; },
            held: () => MainWindow.DictationKeyDown(getDictationKey?.Invoke() ?? "F8"), getKey: getDictationKey);
        DockPanel.SetDock(title, Dock.Top);
        panel.Children.Add(title);

        var input = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var send = new Button { Content = "Send", IsDefault = true, Padding = new Thickness(18, 6, 18, 6),
            Margin = new Thickness(8, 0, 0, 0), Background = Brushes.Indigo, Foreground = Brushes.White };
        DockPanel.SetDock(send, Dock.Right);
        input.Children.Add(send);
        input.Children.Add(_prompt);
        DockPanel.SetDock(input, Dock.Bottom);
        panel.Children.Add(input);
        var shortcuts = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(string text, Action action)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 8, 6, 0), Padding = new Thickness(7, 4, 7, 4) };
            button.Click += (_, _) => action();
            shortcuts.Children.Add(button);
        }
        CancellationTokenSource? pending = null;
        Closed += (_, _) => pending?.Cancel();
        async void Send(string text)
        {
            if (text.Length == 0) return;
            LocalPetReply reply;
            if (ask == null) reply = command(text);
            else
            {
                if (pending != null) return;
                using var current = pending = new CancellationTokenSource();
                send.IsEnabled = shortcuts.IsEnabled = false;
                send.Content = "Waiting…";
                try { reply = await ask(text, current.Token); }
                catch (Exception) { reply = new(character, "I couldn't complete that request.", () => { }); }
                finally { pending = null; send.Content = "Send"; send.IsEnabled = shortcuts.IsEnabled = true; }
                if (current.IsCancellationRequested) return;
            }
            _transcript.AppendText($"You: {text}\n{reply.Speaker}: {reply.Text}\n\n");
            _transcript.ScrollToEnd();
            _prompt.Focus();
            reply.Speak();
        }
        Add("Help", () => Send("help"));
        Add("Dance", () => Send("dance together"));
        Add("Photo", () => Send("group photo"));
        _listReminders = () => Send("reminders");
        Add("Reminders", ListReminders);
        Add("Clear chat", () => { _transcript.Clear(); clearHistory?.Invoke(); });
        DockPanel.SetDock(shortcuts, Dock.Bottom);
        panel.Children.Add(shortcuts);
        _transcript.Text = "Try “call me Alex”, “remind me in 10 minutes to stretch” or “focus for 25 minutes”. Type “forget me” to clear your name and preferences.\n\n";
        panel.Children.Add(_transcript);
        Content = panel;
        send.Click += (_, _) => { Send(_prompt.Text.Trim()); _prompt.Clear(); };
        ChatInput.Bind(_prompt, send);
        Loaded += (_, _) => Keyboard.Focus(_prompt);
    }
}
