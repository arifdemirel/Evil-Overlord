using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using ListBox = System.Windows.Controls.ListBox;
using Color = System.Windows.Media.Color;

namespace NeuroPet.App;

public partial class MainWindow
{
    private Window? _reminderList, _reminderNotice;
    private ListBox? _scheduled;
    private readonly List<Reminder> _delivered = new();
    private readonly Dictionary<Reminder, DateTimeOffset> _received = new(ReferenceEqualityComparer.Instance);
    private static Button ReminderButton(string text, Action action)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 5, 6, 5) };
        button.Click += (_, _) => action();
        return button;
    }

    private void RefreshReminderList()
    {
        if (_scheduled == null) return;
        var old = (_scheduled.SelectedItem as ListBoxItem)?.Tag;
        _scheduled.Items.Clear();
        foreach (var item in Memory.Reminders)
        {
            var row = new ListBoxItem { Tag = item, Padding = new Thickness(7), Content =
                new TextBlock { Text = item.Label(), TextWrapping = TextWrapping.Wrap, MaxWidth = 452 } };
            _scheduled.Items.Add(row);
            if (ReferenceEquals(item, old)) _scheduled.SelectedItem = row;
        }
        if (_scheduled.Items.Count == 0)
            _scheduled.Items.Add(new ListBoxItem { Content = "No reminders scheduled.", IsEnabled = false });
    }

    private void OpenReminderList()
    {
        if (_reminderList != null) { _reminderList.Activate(); return; }
        var pane = new DockPanel { Margin = new Thickness(16) };
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = "Reminders and timers", FontWeight = FontWeights.SemiBold, FontSize = 20 });
        header.Children.Add(new TextBlock { Text = "Use local time. Try “every weekday at 3 pm to stretch” or “in 10 minutes to check the oven”.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 7) });
        var prompt = new TextBox { Padding = new Thickness(7), MaxLength = 260 };
        header.Children.Add(prompt);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 9) };
        var quick = new WrapPanel();
        void Schedule(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) { status.Text = "Enter a time and an optional task."; return; }
            string command = text.Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(command, @"^(remind me|wake me|set |start |timer |alarm )",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)) command = "remind me " + command;
            try { status.Text = ReminderSchedule.Handle(Memory, command, DateTimeOffset.Now, Account, enabled: Primary._settings.RemindersEnabled) ?? "Try another time."; }
            catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { status.Text = "Try a shorter reminder."; }
            if (status.Text.StartsWith("Scheduled")) { prompt.Clear(); SaveMemory(); RefreshReminderList(); }
        }
        quick.Children.Add(ReminderButton("Schedule", () => Schedule(prompt.Text)));
        foreach (int minutes in new[] { 5, 10, 15, 30, 60 })
            quick.Children.Add(ReminderButton($"{minutes} min", () => Schedule($"set a timer for {minutes} minutes")));
        prompt.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            Schedule(prompt.Text);
        };
        header.Children.Add(quick);
        header.Children.Add(status);
        DockPanel.SetDock(header, Dock.Top);
        pane.Children.Add(header);
        var footer = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        pane.Children.Add(footer);
        var list = _scheduled = new ListBox();
        pane.Children.Add(list);
        var view = _reminderList = new Window { Title = "Reminders and timers", Owner = this,
            Width = 556, Height = 450, MinHeight = 350, MinWidth = 410,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = pane };
        footer.Children.Add(ReminderButton("Cancel selected", () =>
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is not Reminder selected) { status.Text = "Select a reminder first."; return; }
            int index = Memory.Reminders.FindIndex(r => ReferenceEquals(r, selected));
            if (index >= 0) Memory.Reminders.RemoveAt(index);
            status.Text = "Reminder cancelled.";
            SaveMemory();
            RefreshReminderList();
        }));
        footer.Children.Add(ReminderButton("Close", view.Close));
        view.Closed += (_, _) => { _reminderList = null; _scheduled = null; };
        RefreshReminderList();
        view.Show();
        prompt.Focus();
    }

    private void DeliverReminder(Reminder item, DateTimeOffset now)
    {
        bool late = now - item.Due > TimeSpan.FromMinutes(2);
        var pet = Pets.FirstOrDefault(p => p.Account == item.Speaker && p.IsVisible) ?? this;
        string suffix = item.Text == "Time's up!" ? ".none" : "";
        string category = late ? "missed" + suffix : item.Text == "Wake up!" ? "wake" : "due" + suffix;
        string line = pet.EventLine("remind." + category, "Reminder: {x}").Replace("{x}", item.Text);
        if (pet.IsVisible && !_gameMode && !_busy && !pet.IsHiding && _delivered.Count == 0)
        {
            if (_settings.DialogueBubbles) pet.ShowBubble(line, dialogue: true);
            if (!Memory.Silent(now)) pet.SpeakDialogue(line);
        }
        // A repeating alarm replaces its own older card. Never create one window per overdue item.
        if (item.Repeat.Length > 0)
            foreach (var old in _delivered.Where(r => r.Text == item.Text && r.Repeat == item.Repeat && r.Speaker == item.Speaker &&
                r.IntervalSeconds == item.IntervalSeconds && r.LocalMinute == item.LocalMinute &&
                (r.Repeat != "weekly" || r.Due.DayOfWeek == item.Due.DayOfWeek)).ToArray())
                ForgetNotice(old);
        _delivered.Add(item);
        _received[item] = now;
    }

    private void ForgetNotice(Reminder item)
    {
        _delivered.RemoveAll(r => ReferenceEquals(r, item));
        _received.Remove(item);
        Memory.Dismiss(item);
    }

    private bool NoticeWaiting => _delivered.Count > 0 || Memory.FocusPrompt is "work" or "break";

    private void ShowReminderNotice()
    {
        if (Resting || _originalRunning || _gameMode || _locked)
        {
            _reminderNotice?.Hide();
            return;
        }
        if (!NoticeWaiting) { _reminderNotice?.Close(); return; }
        var area = _mascot.WorkArea;
        if (_reminderNotice == null)
        {
            var window = _reminderNotice = new Window { Owner = this, Title = "Evil Pet reminder", Topmost = true,
                ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize, Width = Math.Min(362, area.Width), SizeToContent = SizeToContent.Height,
                Background = new SolidColorBrush(Color.FromRgb(255, 249, 240)), WindowStartupLocation = WindowStartupLocation.Manual };
            window.SizeChanged += (_, _) =>
            {
                window.Left = Math.Max(area.Left, area.Right - window.ActualWidth - 14);
                window.Top = Math.Max(area.Top, area.Bottom - window.ActualHeight - 14);
            };
            window.Closed += (_, _) => _reminderNotice = null;
        }
        var panel = new StackPanel { Margin = new Thickness(17, 13, 12, 9) };
        if (_delivered.Count == 0)
        {
            var rest = Memory.FocusPrompt == "break";
            var duration = ReminderSchedule.SpanLabel(Memory.LastFocusSeconds);
            panel.Children.Add(new TextBlock { Text = rest ? "Break finished" : "Focus finished",
                FontSize = 18, FontWeight = FontWeights.SemiBold });
            panel.Children.Add(new TextBlock { Text = rest ? $"Ready for another {duration}?" : $"You focused for {duration}. Time to rest?",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) });
            var options = new WrapPanel();
            if (!rest) options.Children.Add(ReminderButton("Break 5 min", () => RunCommand("start break")));
            options.Children.Add(ReminderButton("Another round", () => RunCommand("repeat focus")));
            options.Children.Add(ReminderButton("Done", () => RunCommand("cancel focus")));
            panel.Children.Add(options);
            _reminderNotice.Content = panel;
            if (!_reminderNotice.IsVisible) _reminderNotice.Show();
            return;
        }
        var item = _delivered[0];
        bool late = _received[item] - item.Due > TimeSpan.FromMinutes(2);
        string title = (late ? "Missed reminder" : "Reminder") + (_delivered.Count > 1 ? $"   ·   {_delivered.Count} waiting" : "");
        panel.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(158, 51, 83)) });
        panel.Children.Add(new TextBlock { Text = item.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 4), FontSize = 18 });
        panel.Children.Add(new TextBlock { Text = item.Due.ToLocalTime().ToString("MMM d, h:mm tt",
            System.Globalization.CultureInfo.GetCultureInfo("en-US")) + (string.IsNullOrEmpty(item.Speaker) ? "" : "   ·   " + item.Speaker) });
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Finish(int minutes)
        {
            if (!_received.ContainsKey(item)) return;
            if (minutes > 0)
            {
                if (!Primary._settings.RemindersEnabled) { ShowBubble("Enable reminders in Settings first."); return; }
                string result = Memory.Snooze(DateTimeOffset.Now, minutes * 60, item);
                if (!result.StartsWith("Scheduled")) { ShowBubble(result); return; }
                SaveMemory();
                RefreshReminderList();
            }
            ForgetNotice(item);
            ShowReminderNotice();
        }
        buttons.Children.Add(ReminderButton("Snooze 5 min", () => Finish(5)));
        buttons.Children.Add(ReminderButton("10 min", () => Finish(10)));
        buttons.Children.Add(ReminderButton("Dismiss", () => Finish(0)));
        panel.Children.Add(buttons);
        _reminderNotice.Content = panel;
        if (!_reminderNotice.IsVisible) _reminderNotice.Show();
    }
}
