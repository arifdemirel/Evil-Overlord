using System.IO;
using System.Net.Http;
using System.Windows;
using NeuroPet.Core;

namespace NeuroPet.App;

public partial class KaraokeWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SongPlayer _player;
    private readonly string _songs;
    private readonly Func<PetSettings> _settings;
    private readonly Func<string, bool, bool> _request;
    private readonly KaraokeLibrary _library;
    private readonly Action<Window, string?>? _editLists;
    private readonly Action? _openQueue;
    private CancellationTokenSource? _pending;
    private readonly HttpClient? _downloadClient;
    private bool _downloading, _matching;
    private enum AfterCopy { Choose, Sing, Queue, Lists }
    private AfterCopy _afterDownload;
    internal bool GroupRequest { get; private set; }
    private readonly string? _account;
    private string[] _connected = [];
    private string? _file;
    private bool _external;
    private int _page, _selection, _view;
    private string _query = "";
    private bool _hasMore;

    internal KaraokeWindow(string songs, SongPlayer player, Func<PetSettings> settings, Func<string, bool, bool> request,
        string? account = null, KaraokeLibrary? library = null, Action<Window, string?>? editLists = null, Action? openQueue = null,
        HttpClient? downloadClient = null)
    {
        InitializeComponent();
        _songs = songs;
        _player = player;
        _settings = settings;
        _request = request;
        _downloadClient = downloadClient;
        _editLists = editLists;
        _openQueue = openQueue;
        OpenQueue.IsEnabled = openQueue != null;
        ManageLists.IsEnabled = editLists != null;
        _account = account;
        _library = library ?? KaraokeLibrary.Shared;
        _library.Changed += ConnectionChanged;
        Closed += (_, _) =>
        {
            _selection++;
            _view++;
            _library.Changed -= ConnectionChanged;
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    internal void Prepare(string title, KaraokePage? result = null, string[]? connected = null, bool group = false,
        bool? queue = null)
    {
        if (_pending != null) return;
        GroupRequest = group;
        Heading.Text = queue switch
        {
            true => "Queue a song",
            false when group => "Group song request",
            false => "Sing a song",
            null => "Karaoke requests"
        };
        // Highlight the requested action without binding Enter to a download.
        Queue.FontWeight = queue == true ? FontWeights.SemiBold : FontWeights.Normal;
        Play.FontWeight = queue == true ? FontWeights.Normal : FontWeights.SemiBold;
        Query.Text = title.Length <= 160 ? title : title[..160];
        ConnectionChanged();
        SyncConsent();
        _connected = connected ?? [];
        if (result != null && _settings().Karaoke) DisplayPage(result, title, 0);
        else if (connected != null) _ = DisplayFiles(title);
        Query.Focus();
    }

    private void ConnectionChanged()
    {
        _view++;
        _selection++;
        _connected = [];
        _matching = false;
        Folder.Text = _library.Folder ?? "No folder connected";
        Folder.ToolTip = _library.Folder;
        Disconnect.IsEnabled = _library.Folder != null;
        Results.ItemsSource = null;
        Previous.IsEnabled = Next.IsEnabled = false;
        Status.Text = "Choose My recordings to search your files.";
        SelectFile(null);
    }

    internal void SyncConsent()
    {
        bool online = _settings().Karaoke;
        Lookup.IsEnabled = online;
        Notice.Text = (online ? "Search catalog sends your query to neurokaraoke.com for titles and artists."
            : "Enable online catalog search in Settings → Music.") +
            (DownloadsAllowed ? " Download song saves only the selected recording." : " Playback uses your recordings.") +
            (_settings().KaraokeDelete ? " Eligible copies are removed after playback." : " Copies stay in the songs folder.");
        if (!DownloadsAllowed)
        {
            if (_downloading) _pending?.Cancel();
            DownloadRights.IsChecked = Captions.IsChecked = false;
        }
        if (!online)
        {
            if (Results.ItemsSource is IReadOnlyList<KaraokeEntry>) Results.ItemsSource = null;
            Previous.IsEnabled = Next.IsEnabled = false;
        }
        UpdateDownload();
    }

    private bool DownloadsAllowed => _settings() is { Karaoke: true, KaraokeManualDownload: true };

    private void RightsChanged(object sender, RoutedEventArgs e)
    {
        if (IsInitialized && Download != null) UpdateDownload();
    }

    private void UpdateDownload()
    {
        var entry = Results.SelectedItem as KaraokeEntry;
        Download.Visibility = DownloadsAllowed && entry != null ? Visibility.Visible : Visibility.Collapsed;
        bool eligible = entry != null && Download.Visibility == Visibility.Visible && KaraokeDownload.Address(entry) != null &&
            (_file == null || SongRequests.Describe(_file).Id != entry.Id);
        DownloadRights.Visibility = eligible ? Visibility.Visible : Visibility.Collapsed;
        Download.IsEnabled = eligible && !_matching && _pending == null && DownloadRights.IsChecked == true;
        bool remote = _file == null && eligible;
        Play.Content = remote ? "Download and sing" : "Sing";
        Queue.Content = remote ? "Download and queue" : "Queue";
        Play.IsEnabled = Queue.IsEnabled = remote && Download.IsEnabled || _file != null;
        Captions.Visibility = entry?.HasLyrics == true && eligible
            ? Visibility.Visible : Visibility.Collapsed;
        if (entry != null && !_matching && _file == null && _pending == null)
            Selected.Text = eligible ? (DownloadRights.IsChecked == true ? "Download this song or choose your own file." :
                "Confirm permission to download this recording, or choose your own file.")
                : "Choose your recording of “" + entry.Title + "”.";
    }

    private void Connect(object sender, RoutedEventArgs e)
    {
        var pick = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Connect your music folder for karaoke and song requests"
        };
        if (pick.ShowDialog(this) != true) return;
        if (System.Windows.MessageBox.Show(this, $"Connect this folder for song requests?\n\n{pick.FolderName}\n\n" +
            "Evil Pet can find recordings in this folder and its subfolders. Singing, queueing and opening playlists can copy matching audio and timing files into the app. Your originals stay in place. Disconnect here at any time.",
            "Connect your recordings", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (ChangeFolder(pick.FolderName)) Browse(sender, e);
    }

    private void Forget(object sender, RoutedEventArgs e) => ChangeFolder(null);

    private bool ChangeFolder(string? folder)
    {
        try { _library.Connect(folder, _songs); return true; }
        catch (Exception ex) when (KaraokeRequests.Recoverable(ex))
        { Status.Text = "Cannot save this folder. Choose a dedicated music folder outside the app."; return false; }
    }

    private void SelectFile(string? path)
    {
        _file = path;
        _external = path != null && _player.PositionOf(path) < 0;
        Lists.IsEnabled = path != null && _editLists != null;
        Selected.Text = path == null ? "Choose your own file to copy it into the songs folder."
            : (_external ? "Will copy on request · " : "Ready to play · ") + Path.GetFileName(path);
        Selected.ToolTip = path;
        UpdateDownload();
    }

    private async void SelectRow(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        int update = ++_selection;
        Captions.IsChecked = false;
        DownloadRights.IsChecked = false;
        _matching = Results.SelectedItem is KaraokeEntry;
        if (Results.SelectedItem is SongRequests.Recording recording) { SelectFile(recording.Path); return; }
        var row = Results.SelectedItem as KaraokeEntry;
        SelectFile(null);
        if (row == null) return;
        Selected.Text = "Matching recordings…";
        string? path;
        try
        {
            path = await KaraokeRequests.MatchAsync(row, _songs, _player.Playlist, _library.Folder, _connected, _lifetime.Token);
        }
        catch (OperationCanceledException) { return; }
        if (update != _selection) return;
        _matching = false;
        SelectFile(path);
    }

    private void Search(object sender, RoutedEventArgs e) => Find(Query.Text, 0);
    private void Browse(object sender, RoutedEventArgs e) => Find(Query.Text, -1);
    private void Back(object sender, RoutedEventArgs e) => Find(_query, _page - 1);
    private void Forward(object sender, RoutedEventArgs e) => Find(_query, _page + 1);

    internal void DisplayPage(KaraokePage result, string words, int page)
    {
        _query = words;
        _page = page;
        Query.Text = words;
        // Clear the old selection before changing between differently typed result lists.
        Results.SelectedIndex = -1;
        Results.ItemsSource = result.Items;
        Previous.IsEnabled = page > 0;
        Next.IsEnabled = _hasMore = result.HasMore;
        Status.Text = result.Items.Count == 0 ? "No matches." : $"Page {page + 1}  ·  {result.Total:N0} results";
        Results.SelectedItem = SongRequests.Best(result.Items, words, GroupRequest ? null : _account);
    }

    private async Task DisplayFiles(string words)
    {
        int update = ++_view;
        var local = _player.Playlist;
        var connected = _connected;
        var rows = await Task.Run(() => SongRequests.Rank(local.Concat(connected), words, GroupRequest ? null : _account));
        if (update != _view) return;
        Results.SelectedIndex = -1;
        Results.ItemsSource = rows;
        Status.Text = rows.Count switch { 0 => "No matching recordings.", 100 => "First 100 matches. Narrow your search to see more.", _ => $"{rows.Count} recording(s)" };
        if (rows.Count > 0) Results.SelectedIndex = 0;
    }

    private void CancelRequest(object sender, RoutedEventArgs e)
    {
        _view++;
        _pending?.Cancel();
    }

    private void SetPending(CancellationTokenSource? request)
    {
        _pending = request;
        CancelWork.Visibility = request == null ? Visibility.Collapsed : Visibility.Visible;
        Actions.IsEnabled = ConnectionBar.IsEnabled = SearchBar.IsEnabled = Results.IsEnabled =
            Timing.IsEnabled = Captions.IsEnabled = DownloadRights.IsEnabled = request == null;
        UpdateDownload();
    }

    private void DownloadSong(object sender, RoutedEventArgs e) => DownloadSelected(AfterCopy.Choose);

    internal void CancelPerformanceRequest()
    {
        if (_downloading && _afterDownload == AfterCopy.Sing) _pending?.Cancel();
    }

    private async void DownloadSelected(AfterCopy next)
    {
        if (_pending != null || !DownloadsAllowed || DownloadRights.IsChecked != true || !Download.IsEnabled || Results.SelectedItem is not KaraokeEntry entry) return;
        bool captions = entry.HasLyrics && Captions.IsChecked == true;
        _afterDownload = next;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        request.CancelAfter(TimeSpan.FromMinutes(3));
        var token = request.Token;
        _downloading = true;
        SetPending(request);
        Previous.IsEnabled = Next.IsEnabled = false;
        Status.Text = "Downloading song…";
        var progress = new Progress<int>(percent =>
        {
            if (_pending == request && !token.IsCancellationRequested)
                Status.Text = percent < 100 ? $"Downloading song… {percent}%" : "Preparing song timing…";
        });
        try
        {
            var file = await Task.Run(() => KaraokeDownload.SaveAsync(entry, _songs, progress, token, _downloadClient, captions), token);
            if (file == null) { Status.Text = "Another song is downloading. Try again when it finishes."; return; }
            await _player.RefreshPlaylistAsync(_songs, changed: true);
            if (_lifetime.IsCancellationRequested) return;
            Status.Text = "Saved " + Path.GetFileName(file) + " to your songs folder.";
            if (captions && !File.Exists(Path.ChangeExtension(file, ".lrc"))) Status.Text += " Timed lyrics unavailable.";
            if (!ReferenceEquals(Results.SelectedItem, entry)) return;
            SelectFile(_player.PositionOf(file) >= 0 ? file : null);
            if (next != AfterCopy.Choose && _file != null && !token.IsCancellationRequested && DownloadsAllowed)
            {
                _downloading = false;
                Submit(next);
            }
        }
        catch (Exception ex) when (KaraokeRequests.Recoverable(ex))
        {
            Status.Text = token.IsCancellationRequested ? "Download stopped." :
                ex is InvalidDataException ? "Recording unavailable, incomplete or over 80 MB." :
                "Download failed. Check your connection and songs folder.";
        }
        finally
        {
            _downloading = false;
            FinishTransfer();
        }
    }

    private void FinishTransfer()
    {
        SetPending(null);
        if (Results.ItemsSource is IReadOnlyList<KaraokeEntry> && _settings().Karaoke)
        {
            Previous.IsEnabled = _page > 0;
            Next.IsEnabled = _hasMore;
        }
    }

    private async void Find(string words, int page)
    {
        if (!Actions.IsEnabled || page >= 0 && !_settings().Karaoke) return;
        _view++;
        Previous.IsEnabled = Next.IsEnabled = false;
        Results.ItemsSource = null;
        SelectFile(null);
        Status.Text = page >= 0 ? "Searching the catalog…" : "Searching recordings…";
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, _library.Connection);
        SetPending(request);
        request.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            var result = page < 0 ? null : await KaraokeCatalog.Search(words, page, request.Token);
            request.Token.ThrowIfCancellationRequested();
            await _player.RefreshPlaylistAsync(_songs).WaitAsync(request.Token);
            bool unavailable = false;
            try { _connected = await _library.ListAsync(request.Token); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _connected = []; unavailable = true; }
            request.Token.ThrowIfCancellationRequested();
            if (result == null) await DisplayFiles(words);
            else if (_settings().Karaoke) DisplayPage(result, words, page);
            else Status.Text = "Catalog search disabled.";
            request.Token.ThrowIfCancellationRequested();
            if (unavailable) Status.Text += " Connected folder unavailable.";
        }
        catch (Exception ex) when (KaraokeRequests.Recoverable(ex))
        { Status.Text = request.IsCancellationRequested ? "Search stopped." : "Search unavailable. You can still choose a file."; }
        finally
        {
            SetPending(null);
            Lookup.IsEnabled = _settings().Karaoke;
        }
    }

    private void Choose(object sender, RoutedEventArgs e)
    {
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose your karaoke recording to copy", Filter = "Audio files|*.mp3;*.wav;*.wma;*.m4a"
        };
        if (pick.ShowDialog(this) != true) return;
        _selection++;
        _matching = false;
        SelectFile(pick.FileName);
        if (_external) Copy(pick.FileName, AfterCopy.Choose);
        else Status.Text = "Already in your library. Using the existing file.";
    }

    private async void Copy(string path, AfterCopy next)
    {
        var id = (Results.SelectedItem as KaraokeEntry)?.Id;
        bool timing = Timing.IsChecked == true;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, _library.Connection);
        var token = request.Token;
        SetPending(request);
        Previous.IsEnabled = Next.IsEnabled = false;
        Status.Text = "Copying your file…";
        try
        {
            var copy = next != AfterCopy.Choose ? await _library.CopyAsync(_songs, path, id, timing, token)
                : await Task.Run(() => KaraokeCopies.Import(_songs, path, id, timing, token), token);
            await _player.RefreshPlaylistAsync(_songs, changed: true);
            if (!IsLoaded) return;
            token.ThrowIfCancellationRequested();
            SelectFile(_player.PositionOf(copy) >= 0 ? copy : null);
            Status.Text = _file != null ? "Copy ready. The original is unchanged." : "Reopen the library to refresh your songs.";
            if (next != AfterCopy.Choose && _file != null) Submit(next);
        }
        catch (Exception ex) when (KaraokeRequests.Recoverable(ex))
        {
            SelectFile(null);
            Status.Text = token.IsCancellationRequested ? "Request stopped." : "Could not copy that file. Check folder access and the 512 MB size limit.";
        }
        finally { FinishTransfer(); }
    }

    private void Submit(AfterCopy next)
    {
        if (_external && _file != null) { Copy(_file, next); return; }
        if (_file != null && next == AfterCopy.Lists) { _editLists?.Invoke(this, _file); return; }
        if (_file != null && _request(_file, next == AfterCopy.Queue))
        {
            if (next == AfterCopy.Queue) Status.Text = $"Queued {Path.GetFileNameWithoutExtension(_file)}.";
            else Close();
        }
        else if (_file != null && File.Exists(_file)) Status.Text = "Song saved. Please try again when playback is available.";
        else { SelectFile(null); Status.Text = "File unavailable. Please choose a file."; }
    }
    private void ShowQueue(object sender, RoutedEventArgs e) => _openQueue?.Invoke();
    private void ManagePlaylists(object sender, RoutedEventArgs e) => _editLists?.Invoke(this, null);
    private void RequestSelected(AfterCopy next)
    {
        if (_pending != null) return;
        if (_file == null) DownloadSelected(next);
        else Submit(next);
    }
    private void Sing(object sender, RoutedEventArgs e) => RequestSelected(AfterCopy.Sing);
    private void AddQueue(object sender, RoutedEventArgs e) => RequestSelected(AfterCopy.Queue);
    private void ShowLists(object sender, RoutedEventArgs e) => Submit(AfterCopy.Lists);
}
