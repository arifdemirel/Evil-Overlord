using System.IO;
using System.Windows;
using System.Windows.Controls;
using NeuroPet.Core;
using MessageBox = System.Windows.MessageBox;

namespace NeuroPet.App;

internal partial class PlaylistWindow : Window
{
    private readonly PetSettings _settings;
    private readonly LocalPlaylists _book;
    private readonly SongPlayer _player;
    private string[] _libraryPaths;
    private readonly Action _save;
    private readonly Action _play;
    private readonly string? _songs;
    private readonly Action<bool, bool>? _applyModes;
    private readonly CancellationTokenSource _lifetime = new();

    internal PlaylistWindow(PetSettings settings, SongPlayer player, string? selected, Action save, Action play,
        string? songs = null, Action<bool, bool>? applyModes = null)
    {
        InitializeComponent();
        _settings = settings;
        _book = settings.Playlists;
        _player = player;
        _save = save;
        _play = play;
        _songs = songs;
        _applyModes = applyModes;
        Closed += (_, _) => { _lifetime.Cancel(); _lifetime.Dispose(); };
        _libraryPaths = player.Playlist.ToArray();
        Library.ItemsSource = _libraryPaths.Select(path => Path.ChangeExtension(player.Key(path), null)).ToArray();
        Library.SelectedIndex = selected == null ? 0 : player.PositionOf(selected);
        Reload(_book.Lists.FirstOrDefault());
    }

    private SongList? Selected => Lists.SelectedItem as SongList;

    private void Reload(SongList? list)
    {
        Lists.ItemsSource = _book.Lists.ToArray();
        Lists.SelectedItem = list;
        ListName.Text = list?.Name ?? "";
        RefreshSongs();
    }

    private void SelectList(object sender, SelectionChangedEventArgs e)
    {
        ListName.Text = Selected?.Name ?? "";
        RefreshSongs();
    }

    private void RefreshSongs(int index = 0)
    {
        var tracks = Selected?.Tracks ?? [];
        Heading.Text = Selected == null ? "Songs" : $"{Selected.Name}  ·  {tracks.Count}";
        Songs.ItemsSource = tracks.Select(key => (_player.IndexedPath(key) == null ? "Missing  ·  " : "") +
            JavaSongLists.Label(key)).ToArray();
        if (tracks.Count > 0) Songs.SelectedIndex = Math.Clamp(index, 0, tracks.Count - 1);
    }

    private void Create(bool copy)
    {
        if (copy && _book.Upcoming.Count == 0) { Status.Text = "Add songs to the queue first."; return; }
        var list = _book.Create(ListName.Text, copy ? _book.Upcoming : Array.Empty<string>());
        if (list == null) { Status.Text = "Enter a playlist name first."; ListName.Focus(); return; }
        Reload(list);
        _save();
        Status.Text = $"Created {list.Name}.";
    }

    private async void ImportJava(object sender, RoutedEventArgs e)
    {
        if (_songs == null) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose conf/songlists.tsv from your Java app",
            Filter = "Java playlists (songlists.tsv)|songlists.tsv|Tab-separated files|*.tsv"
        };
        if (dialog.ShowDialog(this) != true) return;
        string file = dialog.FileName;
        var token = _lifetime.Token;
        IsEnabled = false;
        Status.Text = "Checking playlists against your local library…";
        JavaSongLists draft;
        try
        {
            draft = await Task.Run(() => JavaSongLists.Read(file, _songs, _libraryPaths, token), token);
        }
        catch (Exception ex) when (KaraokeRequests.Recoverable(ex))
        {
            if (!token.IsCancellationRequested) Status.Text = "Cannot read these playlists. Select a valid songlists.tsv up to 2 MB.";
            return;
        }
        finally { if (!token.IsCancellationRequested) IsEnabled = true; }
        if (token.IsCancellationRequested) return;
        var preview = new PlaylistImportWindow(draft) { Owner = this };
        if (preview.ShowDialog() != true) { Status.Text = "Nothing imported."; return; }
        ApplyImport(draft, preview.AppendQueue.IsChecked == true, preview.ApplyModes.IsChecked == true);
    }

    internal void ApplyImport(JavaSongLists draft, bool append, bool modes)
    {
        var first = draft.Apply(_book, append);
        if (modes && draft.HasQueue) _applyModes?.Invoke(draft.Shuffle, draft.Loop);
        Reload(first);
        _save();
        Status.Text = $"Imported {draft.Lists.Count + (draft.Queue.Count > 0 ? 1 : 0)} playlists. " +
            (draft.Missing == 0 ? "All tracks matched." : "Choose a missing track and its local replacement, then click Relink.");
    }

    private void NewList(object sender, RoutedEventArgs e) => Create(false);
    private void FromQueue(object sender, RoutedEventArgs e) => Create(true);

    private void RenameList(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } list || !_book.Rename(list, ListName.Text))
        { Status.Text = "Select a playlist and type an unused name."; return; }
        Reload(list);
        _save();
        Status.Text = $"Renamed to {list.Name}.";
    }

    private void DeleteList(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } list) return;
        bool source = _book.Find(_book.Source) == list;
        if (MessageBox.Show(this, $"Delete “{list.Name}”? The audio files and queue will stay in place." +
            (source ? " Occasional singing will turn off." : ""), "Delete playlist", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (source) _settings.SingAlone = false;
        _book.Delete(list);
        Reload(_book.Lists.FirstOrDefault());
        _save();
        Status.Text = "Playlist deleted.";
    }

    private void AddSong(object sender, RoutedEventArgs e)
    {
        int i = Library.SelectedIndex;
        if (Selected is not { } list || i < 0 || i >= _libraryPaths.Length)
        { Status.Text = "Select a list and a local song first."; return; }
        if (_player.AvailableKey(_libraryPaths[i]) is not { } key)
        { Status.Text = "That song is no longer available."; return; }
        if (!list.Add(key)) { Status.Text = "That song is already in this list."; return; }
        RefreshSongs(list.Tracks.Count - 1);
        Songs.ScrollIntoView(Songs.SelectedItem);
        _save();
        Status.Text = "Song added.";
    }

    private void QueueSelected(object sender, RoutedEventArgs e)
    {
        int i = Songs.SelectedIndex;
        if (Selected is not { } list || (uint)i >= list.Tracks.Count) return;
        if (_player.IndexedPath(list.Tracks[i]) is not { } path || !File.Exists(path))
        { Status.Text = "Relink this missing track first."; return; }
        _book.Upcoming.AddLast(list.Tracks[i]);
        _save();
        Status.Text = $"Queued {JavaSongLists.Label(list.Tracks[i])}.";
    }

    private async void ChooseRecording(object sender, RoutedEventArgs e)
    {
        int i = Songs.SelectedIndex;
        if (_songs == null || Selected is not { } list || (uint)i >= list.Tracks.Count)
        { Status.Text = "Select a missing track first."; return; }
        string previous = list.Tracks[i];
        if (_player.IndexedPath(previous) is { } old && File.Exists(old))
        { Status.Text = "Only missing tracks need relinking."; return; }
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose your recording to copy with matching .sing and .lrc files",
            Filter = "Audio files|*.mp3;*.wav;*.wma;*.m4a"
        };
        if (pick.ShowDialog(this) != true) return;
        var token = _lifetime.Token;
        IsEnabled = false;
        Status.Text = "Checking your recording…";
        try
        {
            string path = await JavaSongLists.Attach(_player, _songs, previous, pick.FileName, token);
            if (token.IsCancellationRequested || Selected != list || (uint)i >= list.Tracks.Count ||
                list.Tracks[i] != previous) return;
            _libraryPaths = _player.Playlist.ToArray();
            Library.ItemsSource = _libraryPaths.Select(file => Path.ChangeExtension(_player.Key(file), null)).ToArray();
            Library.SelectedIndex = _player.PositionOf(path);
            Relink(sender, e);
        }
        catch (Exception ex) when (KaraokeRequests.Recoverable(ex))
        {
            if (!token.IsCancellationRequested) Status.Text = "Could not attach that recording. Check access and the 512 MB limit.";
        }
        finally { if (!token.IsCancellationRequested) IsEnabled = true; }
    }

    private void Relink(object sender, RoutedEventArgs e)
    {
        int i = Songs.SelectedIndex, j = Library.SelectedIndex;
        if (Selected is not { } list || (uint)i >= list.Tracks.Count || (uint)j >= _libraryPaths.Length)
        { Status.Text = "Select a missing track and a replacement in the local library."; return; }
        if (_player.IndexedPath(list.Tracks[i]) is { } old && File.Exists(old))
        { Status.Text = "Only missing tracks need relinking."; return; }
        if (_player.AvailableKey(_libraryPaths[j]) is not { } key)
        { Status.Text = "Choose an available local song."; return; }
        list.Tracks[i] = key;
        RefreshSongs(i);
        _save();
        Status.Text = "Relinked this track in the selected playlist.";
    }

    private void Move(int delta)
    {
        int i = Songs.SelectedIndex;
        if (Selected is not { } list || !list.Move(i, delta)) return;
        RefreshSongs(i + delta);
        Songs.ScrollIntoView(Songs.SelectedItem);
        _save();
    }

    private void MoveUp(object sender, RoutedEventArgs e) => Move(-1);
    private void MoveDown(object sender, RoutedEventArgs e) => Move(1);
    private void RemoveSong(object sender, RoutedEventArgs e)
    {
        int i = Songs.SelectedIndex;
        if (Selected is not { } list || i < 0 || i >= list.Tracks.Count) return;
        list.Tracks.RemoveAt(i);
        RefreshSongs(i);
        _save();
        Status.Text = "Removed from this playlist.";
    }

    private void Queue(bool play)
    {
        if (Selected is not { } list) return;
        var found = _player.AvailableTracks(list);
        if (found.Length == 0) { Status.Text = "No songs from this list are available locally."; return; }
        if (play && _book.Upcoming.Count != 0 && MessageBox.Show(this, "Replace the upcoming queue with this playlist?",
            "Play now", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (play) _book.Clear();
        foreach (var track in found) _book.Upcoming.AddLast(track);
        _save();
        Status.Text = $"Queued {found.Length} of {list.Tracks.Count} songs.";
        if (play) { Close(); _play(); }
    }

    private void QueueAll(object sender, RoutedEventArgs e) => Queue(false);
    private void PlayList(object sender, RoutedEventArgs e) => Queue(true);
}

public partial class MainWindow
{
    private string UsePlaylist(string name, string command)
    {
        if (_songPlayer == null || SongLists.Find(name) is not { } list)
            return "I couldn't find that playlist. Try “show my playlists”.";
        var tracks = _songPlayer.AvailableTracks(list);
        if (tracks.Length == 0) return "None of those songs are in the local library.";
        bool play = command != "queueList";
        if (play && _upNext.Count > 0 && MessageBox.Show(this, "Replace the upcoming queue with this playlist?",
            "Play now", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return "Kept the current queue.";
        if (play) SongLists.Clear();
        if (command == "shuffleList") Random.Shared.Shuffle(tracks);
        foreach (var key in tracks) _upNext.AddLast(key);
        SavePlaylists();
        if (!play) return $"Queued {tracks.Length} from {list.Name}.";
        return PlayQueuedSong() ? $"Playing {list.Name}." : "No local tracks are available.";
    }

    private void EditSongLists(Window owner, string? selected)
    {
        if (_songPlayer == null) return;
        var editor = new PlaylistWindow(Primary._settings, _songPlayer, selected, SavePlaylists, () => PlayQueuedSong(),
            Path.Combine(Pack, "songs"), (shuffle, loop) => { SetShuffle(shuffle); SetRepeat(loop ? 2 : 0); })
            { Owner = owner };
        editor.ShowDialog();
    }
}
