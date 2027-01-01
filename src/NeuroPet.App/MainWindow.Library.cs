using System.IO;
using NeuroPet.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;
using TextBox = System.Windows.Controls.TextBox;

namespace NeuroPet.App;

public partial class MainWindow
{
    private Window? _library;
    private sealed record QueuedTrack(LinkedListNode<string> Node)
    {
        public string Snapshot { get; } = Node.Value;
        public string Title => Path.GetFileNameWithoutExtension(Snapshot);
    }
    private sealed record Track(string File)
    {
        public override string ToString() => Path.GetFileNameWithoutExtension(File);
    }

    private static CancellationTokenSource? _songLookup;
    private static void CancelSongLookup() => _songLookup?.Cancel();

    private string SelectTrack(string query, bool queue, bool group = false, bool localOnly = false)
    {
        if (_songPlayer == null || queue && string.IsNullOrWhiteSpace(query)) return "Name a local song.";
        if (_locked || _gameMode || _originalRunning) return "Music is paused.";
        CancelSongLookup();
        _ = ResolveTrack(query.Trim(), queue, group, localOnly);
        return string.IsNullOrWhiteSpace(query) ? "Choosing a song…" : "Looking for " + query.Trim() + "…";
    }

    private async Task ResolveTrack(string query, bool queue, bool group, bool localOnly)
    {
        using var pending = _songLookup = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        bool Current() => _songLookup == pending && IsLoaded && IsVisible && !_locked && !_gameMode && !_originalRunning;
        bool SearchAllowed() => !localOnly && Current() && Primary._settings is { Karaoke: true, KaraokeChat: true };
        try
        {
            var result = await KaraokeRequests.Resolve(Path.Combine(Pack, "songs"), _songPlayer!, KaraokeLibrary.Shared,
                query, group ? null : Account, SearchAllowed, pending.Token);
            if (!Current() || pending.IsCancellationRequested || result.Page != null && !SearchAllowed()) return;
            if (result.Path == null)
            {
                if (result.FolderOffline) { ShowBubble("Your connected music folder is unavailable."); return; }
                if (query.Length == 0)
                {
                    ShowBubble("No songs found. Choose a recording in Karaoke requests.");
                    _mascot.Sing(8);
                    return;
                }
                OpenKaraoke(query, result, group, queue);
                return;
            }
            if (queue)
            {
                ShowBubble(Enqueue(result.Path) ? "Queued " + Path.GetFileNameWithoutExtension(result.Path) :
                    "That recording is no longer available.");
                return;
            }
            _songLookup = null;
            if (!StartRequestedSong(result.Path, group)) ShowBubble("I can't start that song right now.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (KaraokeRequests.Recoverable(ex))
        {
            if (Current() && !pending.IsCancellationRequested) ShowBubble("I couldn't load that request. Check the folder or catalog.");
        }
        finally { if (_songLookup == pending) _songLookup = null; }
    }

    private bool StartRequestedSong(string file, bool group)
    {
        var singers = SongRequests.Describe(file).Singers;
        var lead = this;
        if (group || !SongRequests.By(singers, Account))
            lead = Pets.FirstOrDefault(p => p.IsVisible && p._mascot.CanSing && p.ReadyForPerformance &&
                SongRequests.By(singers, p.Account)) ?? this;
        int index = lead._songPlayer?.PositionOf(file) ?? -1;
        if (index < 0 || lead._paused || lead._dragging || _locked || _gameMode || _originalRunning ||
            Memory.Silent(DateTimeOffset.Now)) return false;
        lead.PlaySongAt(index);
        return lead._songPlayer?.ActiveFile == file;
    }

    private void OpenLibrary()
    {
        if (_songPlayer == null) return;
        if (_library != null) { _library.WindowState = WindowState.Normal; _library.Activate(); return; }
        var view = _library = new Window
        {
            Owner = this, Title = "Songs and queue", Width = 760, Height = 510, MinWidth = 640, MinHeight = 390,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, FontSize = 14
        };
        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new DockPanel();
        var right = new DockPanel();
        grid.Children.Add(left);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        var library = new ListBox();
        var queue = new ListBox { DisplayMemberPath = "Title" };
        System.Windows.Automation.AutomationProperties.SetName(queue, "Upcoming songs");
        var filter = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 8) };
        var playing = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold,
            FontSize = 16, Margin = new Thickness(0, 0, 0, 8) };
        var search = new TextBlock { Text = "Search local songs", FontWeight = FontWeights.SemiBold,
            FontSize = 16, Margin = new Thickness(0, 0, 0, 8) };
        var transport = new WrapPanel();
        var options = new WrapPanel();
        var actions = new WrapPanel();
        var manage = new WrapPanel();
        void DockItem(DockPanel parent, UIElement element, Dock side)
        {
            DockPanel.SetDock(element, side);
            parent.Children.Add(element);
        }
        DockItem(left, search, Dock.Top); DockItem(left, filter, Dock.Top);
        DockItem(left, actions, Dock.Bottom); left.Children.Add(library);
        DockItem(right, playing, Dock.Top); DockItem(right, transport, Dock.Top);
        DockItem(right, options, Dock.Top); DockItem(right, manage, Dock.Bottom);
        right.Children.Add(queue);
        view.Content = grid;

        bool favouritesOnly = false;
        IReadOnlyList<string>? displayed = null;
        void Filter()
        {
            var selection = (library.SelectedItem as Track)?.File;
            displayed = _songPlayer.Playlist;
            IEnumerable<string> files = displayed;
            if (favouritesOnly)
            {
                var available = files.ToLookup(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase);
                files = Journal.Favourites().SelectMany(title => available[title]).Take(20);
            }
            search.Text = favouritesOnly ? "Favourite songs" : "Search local songs";
            library.ItemsSource = files.Select(path => new Track(path))
                .Where(t => t.ToString().Contains(filter.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (selection != null) library.SelectedItem = library.Items.OfType<Track>().FirstOrDefault(t => t.File == selection);
            if (library.Items.Count != 0 && library.SelectedIndex < 0) library.SelectedIndex = 0;
        }
        async void Reload()
        {
            await _songPlayer.RefreshPlaylistAsync(Path.Combine(Pack, "songs"));
            if (_library == view && displayed != _songPlayer.Playlist) Filter();
        }
        void UpdateQueue(int selected = -1)
        {
            var rows = new List<QueuedTrack>(_upNext.Count);
            for (var node = _upNext.First; node != null; node = node.Next) rows.Add(new(node));
            queue.ItemsSource = rows;
            if (queue.Items.Count != 0) queue.SelectedIndex = Math.Clamp(selected, 0, queue.Items.Count - 1);
        }
        void MoveEntry(int delta)
        {
            int index = queue.SelectedIndex;
            if (queue.SelectedItem is not QueuedTrack row || row.Node.List != _upNext || row.Snapshot != row.Node.Value) { UpdateQueue(); return; }
            var node = row.Node;

            if (delta == 0) _upNext.Remove(node);
            else if (delta < 0 && node.Previous is { } before) { _upNext.Remove(node); _upNext.AddBefore(before, node); }
            else if (delta > 0 && node.Next is { } after) { _upNext.Remove(node); _upNext.AddAfter(after, node); }
            SavePlaylists();
            UpdateQueue(index + delta);
        }
        void StartEntry()
        {
            if (queue.SelectedItem is not QueuedTrack row || row.Snapshot != row.Node.Value || _locked || _gameMode || _originalRunning) return;
            int selected = queue.SelectedIndex;
            int index = SongLists.Take(_songPlayer, row.Node);
            if (index < 0) { ShowBubble("That queued song is no longer available."); UpdateQueue(); return; }
            SavePlaylists();
            UpdateQueue(selected);
            PlaySongAt(index, queued: true);
        }
        void PlaySelected()
        {
            if (library.SelectedItem is Track track) PlaySongAt(_songPlayer.PositionOf(track.File));
        }
        Button Add(WrapPanel panel, string caption, Action action)
        {
            var b = new Button { Content = caption, Margin = new Thickness(0, 4, 5, 4), Padding = new Thickness(9, 4, 9, 4) };
            b.Click += (_, _) => action();
            panel.Children.Add(b);
            return b;
        }
        Add(actions, "Sing", PlaySelected);
        Add(actions, "+ Queue", () =>
        {
            if (library.SelectedItem is not Track track) return;
            if (!Enqueue(track.File)) { Reload(); ShowBubble("That song is no longer available."); return; }
            UpdateQueue(_upNext.Count - 1);
            queue.ScrollIntoView(queue.SelectedItem);
        });
        Button? toggle = null;
        toggle = Add(actions, "Favourites", () =>
        {
            favouritesOnly = !favouritesOnly;
            toggle!.Content = favouritesOnly ? "All songs" : "Favourites";
            Filter();
        });
        Add(actions, "Clear rankings", () =>
        {
            if (Journal.Songs.Count == 0 || System.Windows.MessageBox.Show(view,
                "Clear all favourite rankings? Your song files and diary totals will stay in place.",
                "Clear rankings", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            foreach (var pet in Pets)
            {
                pet._chosenSong = false;
                if (pet._offeredPath != null) pet.CancelSongPrompt();
            }
            Journal.ForgetSongs();
            SaveMemory();
            Filter();
        });
        Add(actions, "Refresh", Reload);
        Add(actions, "Import…", () => { PlaylistFile(false); UpdateQueue(); });
        Add(actions, "Playlists…", () =>
        {
            EditSongLists(view, (library.SelectedItem as Track)?.File);
            UpdateQueue();
        });
        Add(manage, "Play selected", StartEntry);
        Add(manage, "↑", () => MoveEntry(-1)); Add(manage, "↓", () => MoveEntry(1));
        Add(manage, "Remove", () => MoveEntry(0));
        Add(manage, "Clear", () => { ClearQueue(); UpdateQueue(); });
        Add(manage, "Mix", () => { SongLists.Mix(Random.Shared); SavePlaylists(); UpdateQueue(); });
        Add(manage, "Save…", () => PlaylistFile(true));
        Add(transport, "Previous", PlayPreviousSong);
        Add(transport, "Play queue", () => { if (!PlayQueuedSong()) ShowBubble("Queue a song first."); UpdateQueue(); });
        Add(transport, "Next", PlayNextSong);
        Add(transport, "Stop", StopSong);
        var shuffle = Add(options, ShuffleLabel, () => ToggleShuffle());
        var repeat = Add(options, RepeatLabel, CycleRepeat);
        filter.TextChanged += (_, _) => Filter();
        library.MouseDoubleClick += (_, _) => PlaySelected();
        queue.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(queue, source) is ListBoxItem) StartEntry();
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        void Refresh()
        {
            if (displayed != _songPlayer.Playlist) Filter();
            playing.Text = _songPlayer.CurrentTitle ?? $"Up next  ·  {_upNext.Count}";
            shuffle.Content = ShuffleLabel; repeat.Content = RepeatLabel;
            var current = _upNext.First;
            foreach (QueuedTrack row in queue.Items)
            {
                if (current == null || row.Node != current || current.Value != row.Snapshot) { UpdateQueue(queue.SelectedIndex); return; }
                current = current.Next;
            }
            if (current != null) UpdateQueue(queue.SelectedIndex);
        }
        timer.Tick += (_, _) => Refresh();
        view.Closed += (_, _) => { timer.Stop(); _library = null; };
        Filter(); UpdateQueue(); Refresh(); view.Show(); timer.Start(); Reload();
    }
}
