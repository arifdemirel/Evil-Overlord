using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;

namespace NeuroPet.App;

public partial class MainWindow
{
    internal static bool ChooseStartupPets(NeuroPet.Core.PetSettings settings)
    {
        var names = AvailableCharacters().Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0) return true;
        var selected = new System.Collections.ObjectModel.ObservableCollection<string>(settings.StartupRoster(names));
        var view = new Window
        {
            Title = "Evil Pet", Width = 410, Height = 445, MinWidth = 350, MinHeight = 315,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        var panel = new DockPanel { Margin = new Thickness(18) };
        view.Content = panel;
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        header.Children.Add(new TextBlock { Text = "Choose your pets", FontSize = 22, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock { Text = "The first pet is your main pet. You can add duplicates.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) });
        var picker = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(picker);
        var source = new System.Windows.Controls.ComboBox { ItemsSource = names, SelectedIndex = 0, Padding = new Thickness(6) };
        var list = new ListBox { ItemsSource = selected, SelectedIndex = 0, FontSize = 15 };
        Button ActionButton(string label, Action handler)
        {
            var button = new Button { Content = label, Padding = new Thickness(10, 5, 10, 5) };
            button.Click += (_, _) => handler();
            return button;
        }
        var add = ActionButton("Add", () =>
        {
            selected.Add((string)source.SelectedItem);
            list.SelectedIndex = selected.Count - 1;
            list.ScrollIntoView(list.SelectedItem);
        });
        add.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(add, Dock.Right);
        picker.Children.Add(add);
        picker.Children.Add(source);
        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        var buttons = new WrapPanel();
        footer.Children.Add(buttons);
        var main = ActionButton("Make main", () =>
        {
            if (list.SelectedIndex > 0) selected.Move(list.SelectedIndex, 0);
            list.SelectedIndex = 0;
        });
        var remove = ActionButton("Remove", () =>
        {
            int index = list.SelectedIndex;
            if (selected.Count < 2 || index < 0) return;
            selected.RemoveAt(index);
            list.SelectedIndex = Math.Min(index, selected.Count - 1);
        });
        remove.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(main);
        buttons.Children.Add(remove);
        void Refresh()
        {
            main.IsEnabled = list.SelectedIndex > 0;
            remove.IsEnabled = selected.Count > 1 && list.SelectedIndex >= 0;
        }
        selected.CollectionChanged += (_, _) => Refresh();
        list.SelectionChanged += (_, _) => Refresh();
        Refresh();
        var again = new System.Windows.Controls.CheckBox { Content = "Ask at startup", IsChecked = true,
            Margin = new Thickness(0, 12, 0, 10) };
        footer.Children.Add(again);
        var start = ActionButton("Start Evil Pet", () => view.DialogResult = true);
        start.IsDefault = true;
        footer.Children.Add(start);
        panel.Children.Add(list);
        if (view.ShowDialog() != true) return false;
        settings.Character = selected[0];
        settings.AdditionalCharacters = selected.Skip(1).ToList();
        settings.ChoosePetsOnStartup = again.IsChecked == true;
        settings.Save();
        return true;
    }

    private static Window? _activeRoster;
    private static Action? _refreshRoster;

    private void OpenRoster()
    {
        if (_activeRoster != null)
        {
            _activeRoster.WindowState = WindowState.Normal;
            _activeRoster.Activate();
            return;
        }
        var view = _activeRoster = new Window
        {
            Owner = Primary, Title = "Manage pets", Width = 445, Height = 460,
            MinWidth = 350, MinHeight = 290, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        var panel = new DockPanel { Margin = new Thickness(16) };
        var heading = new TextBlock { Text = "Pets on your desktop", FontSize = 20, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 5) };
        DockPanel.SetDock(heading, Dock.Top); panel.Children.Add(heading);
        var hint = new TextBlock { Text = "Select extra pets to remove. The main pet stays; temporary clones are not saved.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(hint, Dock.Top); panel.Children.Add(hint);

        var actions = new WrapPanel();
        DockPanel.SetDock(actions, Dock.Bottom); panel.Children.Add(actions);
        var status = new TextBlock { Margin = new Thickness(0, 6, 0, 6), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(status, Dock.Bottom); panel.Children.Add(status);
        var list = new ListBox { SelectionMode = System.Windows.Controls.SelectionMode.Extended };
        panel.Children.Add(list);
        Button Add(string text)
        {
            var button = new Button { Content = text, Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 3, 5, 3) };
            actions.Children.Add(button); return button;
        }
        var remove = Add("Remove selected");
        var all = Add("Remove all extras");
        var clones = Add("Recall clones");
        var refresh = Add("Refresh");
        var close = Add("Close");
        void Enable()
        {
            remove.IsEnabled = list.SelectedItems.OfType<ListBoxItem>().Any(i => i.Tag is MainWindow { _isPrimary: false });
            all.IsEnabled = AdditionalPets.Count > 0;
            clones.IsEnabled = AdditionalPets.Any(p => p._cloneUntil.HasValue);
        }
        void Refresh()
        {
            list.Items.Clear();
            int index = 1;
            foreach (var pet in Pets.ToArray())
            {
                string note = pet._isPrimary ? "main pet (not removable)" :
                    pet.Leaving ? "leaving" : pet._cloneUntil.HasValue ? "temporary clone" : "saved pet";
                if (!pet.IsVisible) note += ", hidden";
                if (pet._paused) note += ", paused";
                list.Items.Add(new ListBoxItem
                {
                    Content = $"{index++}. {pet._mascot.CharacterName}  ({note})",
                    Tag = pet, IsEnabled = !pet._isPrimary, Padding = new Thickness(4, 5, 4, 5)
                });
            }
            status.Text = $"{AdditionalPets.Count} additional pet(s).";
            Enable();
        }
        void Remove(MainWindow[] targets, bool confirm)
        {
            targets = targets.Where(p => !p._isPrimary && AdditionalPets.Contains(p)).Distinct().ToArray();
            if (targets.Length == 0) { Refresh(); return; }
            if (confirm && System.Windows.MessageBox.Show(view,
                $"Remove {targets.Length} extra pet(s) from the desktop and saved roster? Their assets, memories, and settings files are kept.",
                "Remove pets", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            foreach (var pet in targets) pet.RemovePet();
            Refresh();
        }
        list.SelectionChanged += (_, _) => Enable();
        remove.Click += (_, _) =>
        {
            var selected = list.SelectedItems.OfType<ListBoxItem>().Select(i => i.Tag).OfType<MainWindow>().ToArray();
            Remove(selected, selected.Length > 1);
        };
        all.Click += (_, _) => Remove(AdditionalPets.ToArray(), true);
        clones.Click += (_, _) => { RecallClones(); Refresh(); };
        refresh.Click += (_, _) => Refresh();
        close.Click += (_, _) => view.Close();
        _refreshRoster = Refresh;
        view.Closed += (_, _) => { _activeRoster = null; _refreshRoster = null; };
        view.Content = panel;
        Refresh();
        view.Show();
    }
}
