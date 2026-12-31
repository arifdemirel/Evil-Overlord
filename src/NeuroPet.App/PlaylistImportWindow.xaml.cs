using System.Windows;

namespace NeuroPet.App;

internal partial class PlaylistImportWindow : Window
{
    internal PlaylistImportWindow(JavaSongLists draft)
    {
        InitializeComponent();
        int tracks = draft.Lists.Sum(list => list.Tracks.Count) + draft.Queue.Count;
        Summary.Text = $"{tracks - draft.Missing} of {tracks} tracks available locally. " +
            $"{draft.Missing} missing. {draft.Skipped} unsupported rows skipped.";
        var names = draft.Lists.Select(list => $"{list.Name}  ·  {list.Tracks.Count}").ToList();
        if (draft.Queue.Count > 0) names.Add($"Imported queue  ·  {draft.Queue.Count}");
        Names.ItemsSource = names;
        AppendQueue.Visibility = draft.AvailableQueue.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        AppendQueue.Content = $"Append {draft.AvailableQueue.Count} available tracks to the current queue";
        ApplyModes.Visibility = draft.HasQueue ? Visibility.Visible : Visibility.Collapsed;
        ApplyModes.Content = $"Use Java playback settings  ·  Repeat {(draft.Loop ? "all" : "off")}  ·  Shuffle {(draft.Shuffle ? "on" : "off")}";
    }

    private void Confirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
