using System.Windows;
using System.Windows.Input;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;

namespace NeuroPet.App;

internal static class ChatInput
{
    internal sealed record Target(Window Owner, TextBox Prompt, Button Send);
    private static readonly List<Target> Targets = new();
    private static Target? _last;
    internal static Target? Current
    {
        get
        {
            bool Visible(Target t) => t.Owner.IsVisible && t.Owner.WindowState != WindowState.Minimized;
            return Targets.LastOrDefault(t => Visible(t) && t.Owner.IsActive)
                ?? (_last is { } last && Visible(last) ? last : Targets.LastOrDefault(Visible));
        }
    }

    internal static bool MayAutoSend(bool selected, bool focused, bool empty, bool enabled) =>
        selected && focused && empty && enabled;

    internal static void InsertTranscript(Target target, string text, bool autoSend)
    {
        if (!target.Owner.IsVisible || !target.Prompt.IsEnabled || string.IsNullOrWhiteSpace(text)) return;
        bool empty = string.IsNullOrWhiteSpace(target.Prompt.Text);
        string draft = empty ? text.Trim() : target.Prompt.Text + " " + text.Trim();
        bool complete = target.Prompt.MaxLength == 0 || draft.Length <= target.Prompt.MaxLength;
        if (!complete) draft = draft[..target.Prompt.MaxLength];
        target.Prompt.Text = draft;
        target.Prompt.CaretIndex = draft.Length;
        if (complete && MayAutoSend(autoSend, target.Owner.IsActive, empty, target.Send.IsEnabled))
            target.Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal static bool IsSendKey(Key key, ModifierKeys modifiers) =>
        key == Key.Enter && modifiers == ModifierKeys.None;

    internal static void Bind(TextBox prompt, Button send)
    {
        prompt.AcceptsReturn = true;
        prompt.ToolTip = "Enter sends; Shift+Enter inserts a new line.";
        Target? target = null;
        prompt.Loaded += (_, _) =>
        {
            if (target != null || Window.GetWindow(prompt) is not Window window) return;
            target = new(window, prompt, send);
            Targets.Add(target);
            _last = target;
            window.Activated += (_, _) => _last = target;
            window.Closed += (_, _) =>
            {
                Targets.Remove(target);
                if (ReferenceEquals(_last, target)) _last = Targets.LastOrDefault();
                target = null;
            };
        };
        prompt.PreviewKeyDown += (_, e) =>
        {
            if (!IsSendKey(e.Key, Keyboard.Modifiers)) return;
            e.Handled = true;
            if (!e.IsRepeat && send.IsEnabled && !string.IsNullOrWhiteSpace(prompt.Text))
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
    }
}
