using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NeuroPet.Core;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;

namespace NeuroPet.App;

public partial class MainWindow
{
    private Window? _diaryCard;
    private string DiarySpeaker => Account is "Neuron" or "Eviling" ? Account :
        Pets.FirstOrDefault(p => p.Account is "Neuron" or "Eviling")?.Account ?? Account;

    private string DiaryLine(DateOnly day, bool anniversary)
    {
        string key = anniversary ? "days." + PetJournal.Anniversary(Journal.DayNumber(day)) : "diary." + Journal.Topic(day);
        return AddressText(Dialogue.Next(DiarySpeaker + "." + key) ??
            (anniversary ? "Another day together!" : "I'm glad we spent time together."));
    }

    private async void ShowJournalCard(DateOnly date, bool anniversary, bool automatic = false)
    {
        if (automatic && _diaryCard != null) return;
        _diaryCard?.Close();
        string quote = DiaryLine(date, anniversary), speaker = DiarySpeaker;
        var group = Pets.Where(p => p.IsVisible && !p.IsHiding && p._cloneUntil == null)
            .OrderByDescending(p => p.Account == speaker).DistinctBy(p => p.Account).Take(2)
            .Select(p => (p._mascot.CharacterName, (char)('a' + Random.Shared.Next(3)))).ToArray();
        if (group.Length == 0) group = [(_mascot.CharacterName, 'a')];
        var snapshot = new PetJournal { FirstDay = Journal.FirstDay };
        if (Journal.Days.TryGetValue(date, out var stats)) snapshot.Days[date] = new(stats);
        var status = new TextBlock { Text = "Drawing…", Margin = new Thickness(12, 4, 12, 8), TextWrapping = TextWrapping.Wrap };
        var picture = new Image { Stretch = Stretch.Uniform, MaxWidth = 376, Margin = new Thickness(6) };
        var panel = new DockPanel();
        var tools = new WrapPanel { Margin = new Thickness(10, 4, 8, 3) };
        var card = _diaryCard = new Window
        {
            Title = anniversary ? "Days together" : "Diary card", Owner = this, ShowActivated = !automatic,
            ShowInTaskbar = false, Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(252,241,232)),
            Content = panel, Width = 410, Height = Math.Min(675, _mascot.WorkArea.Height),
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        var area = _mascot.WorkArea;
        card.Left = Math.Clamp(_mascot.Anchor.X - card.Width / 2, area.Left, Math.Max(area.Left, area.Right - card.Width));
        card.Top = Math.Clamp(_mascot.Anchor.Y - card.Height - 75 * _scale, area.Top, area.Bottom - card.Height);
        DockPanel.SetDock(status, Dock.Bottom);
        panel.Children.Add(status);
        DockPanel.SetDock(tools, Dock.Bottom);
        panel.Children.Add(tools);
        panel.Children.Add(picture);
        Button ActionButton(string name, Action click)
        {
            var button = new Button { Content = name, Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(3) };
            button.Click += (_, _) => click();
            tools.Children.Add(button);
            return button;
        }

        string? saved = null;
        string? Save()
        {
            if (picture.Source is not BitmapSource image) return null;
            try
            {
                if (saved == null || !File.Exists(saved)) saved = DiaryCard.Save(Photos, date, image, anniversary);
                status.Text = "Saved " + Path.GetFileName(saved);
                return saved;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                status.Text = "Unable to save the card. " + error.Message;
                return null;
            }
        }

        var save = ActionButton("Save PNG", () => Save());
        save.IsEnabled = false;
        ActionButton("Open photos", OpenPhotos);
        ActionButton("Close", card.Close);
        Point? pressed = null;
        picture.MouseLeftButtonDown += (_, e) => pressed = e.GetPosition(picture);
        picture.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || pressed is not { } start ||
                (e.GetPosition(picture) - start).Length < 6) return;
            pressed = null;
            if (Save() is { } path)
                System.Windows.DragDrop.DoDragDrop(picture,
                    new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, new[] { path }), System.Windows.DragDropEffects.Copy);
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timer.Tick += (_, _) => { if (!card.IsMouseOver && !card.IsActive) card.Close(); };
        card.Closed += (_, _) => { timer.Stop(); if (_diaryCard == card) _diaryCard = null; };
        card.Show();
        if (automatic) timer.Start();
        try
        {
            // Capture only frozen art and a copy of this date's counters on the worker.
            var bitmap = await Task.Run(() => DiaryCard.Draw(snapshot, date, quote, speaker, PetPhoto.Render(Pack, group), anniversary));
            if (_diaryCard != card) return;
            picture.Source = bitmap;
            save.IsEnabled = true;
            status.Text = "Drag the card to copy it as a PNG.";
            if (automatic && !Resting && !_gameMode && !_busy && !Memory.Silent(DateTimeOffset.Now))
            {
                foreach (var pet in Pets.Where(p => p.AvailableForPair && p._mascot.IsFree && !p._mascot.IsFollowing))
                {
                    pet.Heart();
                    if (_settings.AutoPlay) pet._mascot.Dance(6);
                }
            }
        }
        catch (Exception e)
        {
            status.Text = "Could not draw the card. " + e.Message;
        }
    }
}
