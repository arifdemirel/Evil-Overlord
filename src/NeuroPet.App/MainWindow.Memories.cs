using System.Windows;
using System.Windows.Controls;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;
using MessageBox = System.Windows.MessageBox;

namespace NeuroPet.App;

public partial class MainWindow
{
    private Window? _memories;
    private Action? _refreshMemories;
    private void RefreshMemories() => _refreshMemories?.Invoke();

    private void SaveBirthday()
    {
        _settings.Save();
        foreach (var pet in Pets) pet._nextHolidayCheck = default;
    }

    private void OpenMemories()
    {
        if (_memories != null) { _memories.WindowState = WindowState.Normal; _memories.Activate(); return; }
        var panel = new DockPanel { Margin = new Thickness(18) };
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = "Personal memories", FontWeight = FontWeights.SemiBold, FontSize = 21 });
        header.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8),
            Text = "These facts are stored as plain text on this PC. Avoid saving secrets. Pausing stops learning and personal replies. Your birthday setting still controls celebrations." });
        var toggle = new Button { Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(12, 5, 12, 5),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        header.Children.Add(toggle);
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        var footer = new WrapPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        var list = new ListBox { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(list);
        var window = _memories = new Window { Title = "Manage memories", Owner = this, Content = panel,
            Width = 540, Height = 464, MinWidth = 390, MinHeight = 350, WindowStartupLocation = WindowStartupLocation.CenterScreen };

        void Refresh()
        {
            toggle.Content = Memory.RememberFacts ? "Pause personal memory" : "Resume personal memory";
            list.Items.Clear();
            void Row(string category, string text, Action remove)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                var label = new TextBlock { Text = category + "   ·   " + text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 };
                list.Items.Add(new ListBoxItem { Content = label, Padding = new Thickness(6), Tag = remove });
            }
            Row("Name", Memory.Nickname, () => Memory.Nickname = "");
            Row("Birthday", Companion.BirthdayLabel(_settings.Birthday), () => { _settings.Birthday = ""; SaveBirthday(); });
            foreach (var like in Memory.Likes) Row("Like", like, () => Memory.Likes.Remove(like));
            foreach (var dislike in Memory.Dislikes) Row("Dislike", dislike, () => Memory.Dislikes.Remove(dislike));
            foreach (var note in Memory.Notes) Row("Note", note, () => Memory.Notes.Remove(note));
            if (list.Items.Count == 0)
                list.Items.Add(new ListBoxItem { Content = "No memories saved. Try “I like tea” in offline chat.", IsEnabled = false });
        }

        toggle.Click += (_, _) => { Memory.RememberFacts = !Memory.RememberFacts; SaveMemory(); Refresh(); };
        footer.Children.Add(ReminderButton("Forget selected", () =>
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is not Action forget) return;
            forget();
            SaveMemory();
            Refresh();
        }));
        footer.Children.Add(ReminderButton("Clear all...", () =>
        {
            if (MessageBox.Show(window, "Clear your name, birthday, preferences and notes? Your timers, diary and cookies will stay.",
                "Clear personal memories", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Memory.ClearFacts();
            _settings.Birthday = "";
            SaveBirthday();
            SaveMemory();
            Refresh();
        }));
        footer.Children.Add(ReminderButton("Close", window.Close));
        _refreshMemories = Refresh;
        window.Closed += (_, _) => { _refreshMemories = null; _memories = null; };
        Refresh();
        window.Show();
    }
}
