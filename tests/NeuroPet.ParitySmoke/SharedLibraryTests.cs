using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    static void TestSharedLibrary()
    {
        var temp = Directory.CreateTempSubdirectory("pet-library-");
        try
        {
            string dir = temp.FullName;
            string song = Path.Combine(dir, "Example.wav");
            File.WriteAllBytes(song, []);
            using var leader = new SongPlayer();
            leader.LoadPlaylist(dir);
            var options = new PetSettings();
            (string path, bool queue)? request = null;
            var connection = new KaraokeLibrary(Path.Combine(dir, "test.dpapi"));
            bool queueOpened = false;
            (Window owner, string? path)? selectedList = null;
            var picker = new KaraokeWindow(dir, leader, () => options, (path, queue) =>
            {
                request = (path, queue);
                return true;
            }, "Neuron", connection, (owner, path) => selectedList = (owner, path), () => queueOpened = true);
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(picker.Dispatcher));
            void WaitForPicker(Task? scan = null)
            {
                var limit = Environment.TickCount64 + 4000;
                while (scan is { IsCompleted: false } || picker.Selected.Text == "Matching recordings…" || picker.CancelWork.Visibility == Visibility.Visible)
                {
                    if (Environment.TickCount64 > limit) throw new TimeoutException("Picker did not respond.");
                    WaitForPickerFrame();
                }
            }
            try
            {
                picker.Prepare("Example");
                Check(!picker.IsVisible && !picker.Lookup.IsEnabled && !picker.Play.IsEnabled &&
                    picker.Query.Text == "Example", "offscreen karaoke window defaults to offline file selection");
                picker.OpenQueue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                picker.ManageLists.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(queueOpened && selectedList == (picker, (string?)null), "the karaoke picker opens the queue and all playlists without a song selection");
                options.Karaoke = true;
                picker.Prepare("Example");
                Check(picker.Lookup.IsEnabled && picker.Results.Items.Count == 0, "typing a request never submits a search");
                Check(!picker.Play.IsEnabled && !picker.Queue.IsEnabled, "catalog consent alone does not provide a playable recording");
                picker.Results.ItemsSource = new[] { new KaraokeEntry("test-123", "Example", "", "", "", 0),
                    new KaraokeEntry("test-456", "Other", "", "", "", 0) };
                picker.Results.SelectedIndex = 0;
                WaitForPicker();
                picker.Lists.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(picker.Lists.IsEnabled && selectedList == (picker, song) && request == null,
                    "the picker opens playlists with the selected file without playing or queuing it");
                Check(picker.Play.IsEnabled && picker.Queue.IsEnabled, "selected catalog result resolves to an existing recording");
                picker.Queue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(request == (song, true) && picker.Status.Text == "Queued Example." && picker.Queue.IsEnabled,
                    "queueing a recording keeps the picker open for additional requests");
                picker.Results.SelectedIndex = 1;
                WaitForPicker();
                Check(!picker.Play.IsEnabled && !picker.Queue.IsEnabled && !picker.Lists.IsEnabled, "an unmatched result only offers file selection");
                picker.DisplayPage(new KaraokePage([new("artist-01","Title","Evil","","",0),
                    new("artist-02","Title","Neuro","","",0)], 40, true), "Title", 0);
                Check(picker.Results.SelectedIndex == 1 && picker.Next.IsEnabled && !picker.Previous.IsEnabled,
                    "offscreen picker highlights the named singer and enables the next catalog page");
                picker.BrowseFiles.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(picker.CancelWork.Visibility == Visibility.Visible && !picker.Actions.IsEnabled, "search exposes a cancel button");
                picker.CancelWork.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForPicker();
                Check(picker.Status.Text == "Search stopped." && picker.Actions.IsEnabled && picker.Results.Items.Count == 0,
                    "cancelling a recording search restores controls and discards results");
                // Cancel stops this picker, while a scan shared with another pet
                // can still need a dispatcher turn to publish its index.
                var sharedScan = leader.RefreshPlaylistAsync(dir);
                WaitForPicker(sharedScan);
                sharedScan.GetAwaiter().GetResult();
                options.Karaoke = false;
                picker.Prepare("");
                Check(!picker.Lookup.IsEnabled && picker.Results.Items.Count == 0, "disabling catalog lookup clears online results");
                var transferFolder = Directory.CreateTempSubdirectory("pet-download-");
                try { TestDownloadPicker(transferFolder.FullName, connection); }
                finally { transferFolder.Delete(true); }
            }
            finally { picker.Close(); SynchronizationContext.SetSynchronizationContext(previous); }
            using var guest = leader.NewPlayer();
            Check(ReferenceEquals(leader.Playlist, guest.Playlist) && guest.PositionOf(song) == 0,
                "a new pet reuses its parent's local song index");
            guest.Volume = 17;
            Check(guest.PrepareAt(0) && leader.Volume == 100 && leader.CurrentTitle == null &&
                guest.CurrentTitle == "Example", "shared indexes have independent volume, position and preparation");
            void Refresh() => Task.Run(() => guest.RefreshPlaylistAsync(dir)).GetAwaiter().GetResult();
            var old = leader.Playlist;
            Refresh();
            Check(ReferenceEquals(old, guest.Playlist), "unchanged scans preserve existing song menus");
            for (int i=0; i<105; i++) File.WriteAllBytes(Path.Combine(dir, $"A{i:000}.wav"), []);
            Refresh();
            Check(guest.CurrentIndex == 105 && leader.PositionOf(song) == 105 && old.Count == 1 &&
                ReferenceEquals(guest.Playlist, leader.Playlist), "refresh keeps the selected track across a large reordering");
            var menu = new MenuItem();
            string? choice = null;
            MainWindow.PopulateSongItems(menu, leader.Playlist, path => choice = path);
            var last = (MenuItem)menu.Items[2];
            Check(menu.Items.Count == 3 && last.Items.Count == 1, "large song menus initially build only page headers and placeholders");
            last.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, last));
            last.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, last));
            Check(last.Items.Count == 6 && ((MenuItem)menu.Items[1]).Items.Count == 1, "opening one menu page loads it exactly once");
            ((MenuItem)last.Items[5]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(choice == song, "the final partial page selects the correct file");
            File.Delete(song);
            Refresh();
            Check(guest.CurrentIndex == -1 && leader.PositionOf(choice!) == -1 && leader.Playlist.Count == 105,
                "removed selections cannot start a different track on a second pet");
            leader.LoadPlaylist(Path.Combine(dir, "absent"));
            Check(guest.Playlist.Count == 0, "removing a song folder clears the shared index");
        }
        finally { temp.Delete(true); }
    }

    private static void WaitForPickerFrame()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        Thread.Sleep(1);
    }

    private static void TestDownloadPicker(string dir, KaraokeLibrary connection)
    {
        string songs = dir;
        using var player = new SongPlayer();
        var options = new PetSettings { Karaoke = true, KaraokeChat = true };
        var entry = new KaraokeEntry("manual-01", "Trial?", "Tester", "", "", 0) { RecordingPath = "fixture/file.wav", HasLyrics = true };
        var page = new KaraokePage([entry, entry with { Id = "manual-02", Title = "Other", RecordingPath = "other.mp3" }], 51, true);
        int calls = 0;
        using var client = new HttpClient(new DownloadFixture(request =>
        {
            calls++;
            if (request.Method != HttpMethod.Get || request.RequestUri?.AbsoluteUri != "https://storage.neurokaraoke.com/fixture/file.wav")
                throw new Exception("Unexpected recording request");
            return new HttpResponseMessage { Content = new ByteArrayContent("RIFF0000WAVEfixture"u8.ToArray()) };
        }));
        var window = new KaraokeWindow(songs, player, () => options, (_, _) => throw new Exception("Unexpected playback or queue"),
            library: connection, downloadClient: client);
        void WaitUntil(Func<bool> ready)
        {
            var limit = Environment.TickCount64 + 5000;
            while (!ready())
            {
                if (Environment.TickCount64 > limit) throw new TimeoutException("Download picker stalled: " + window.Status.Text);
                WaitForPickerFrame();
            }
        }
        void Click() => window.Download.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            window.Prepare("", page);
            window.Results.SelectedIndex = 0;
            WaitUntil(() => window.Selected.Text != "Matching recordings…");
            Click();
            Check(calls == 0 && window.Download.Visibility == Visibility.Collapsed, "catalog and chat permissions cannot download a song");
            options.KaraokeManualDownload = true;
            window.SyncConsent();
            Check(!window.Download.IsEnabled && window.DownloadRights.Visibility == Visibility.Visible && calls == 0, "selecting a result and enabling downloads requires per-recording permission");
            Click();
            Check(calls == 0, "download cannot start without recording permission");
            window.DownloadRights.IsChecked = true;
            Check(window.Download.IsEnabled && calls == 0, "permission alone does not initiate a download");
            Click();
            Click();
            Check(!window.Actions.IsEnabled && !window.Next.IsEnabled, "one click locks selection and pagination during download");
            WaitUntil(() => window.Actions.IsEnabled);
            Check(calls == 1 && player.Playlist.Count == 1 && window.Play.IsEnabled && window.Queue.IsEnabled &&
                window.Next.IsEnabled && !window.Download.IsEnabled, "double click saves one song and enables playback without starting it");
            var saved = player.Playlist.Single();
            Check(SongRequests.Describe(saved).Id == entry.Id && Path.GetFileName(saved) == "Tester - Trial_.wav" &&
                File.Exists(Path.Combine(Path.GetDirectoryName(saved)!, ".evil-pet-copy")), "download retains recording ID, safe filename and cleanup receipt");
            window.Results.SelectedIndex = 1;
            window.Results.SelectedIndex = 0;
            WaitUntil(() => window.Play.IsEnabled);
            Click();
            Check(calls == 1 && !window.Download.IsEnabled, "reselecting a saved recording reuses the matching copy");
            var reused = KaraokeDownload.SaveAsync(entry, songs, new Progress<int>(), default, client).GetAwaiter().GetResult();
            Check(reused == saved && calls == 1, "a stale picker in another pet reuses the saved ID without a network request");
        }
        finally { window.Close(); }
        using var waiting = new WaitingDownload();
        using var slow = new HttpClient(waiting);
        window = new KaraokeWindow(songs, player, () => options, (_, _) => false, library: connection, downloadClient: slow);
        try
        {
            window.Prepare("", page);
            window.Results.SelectedIndex = 1;
            window.DownloadRights.IsChecked = true;
            WaitUntil(() => window.Download.IsEnabled);
            Click();
            WaitUntil(() => waiting.Started.Task.IsCompleted);
            options.KaraokeManualDownload = false;
            window.SyncConsent();
            WaitUntil(() => window.Actions.IsEnabled);
            Check(window.Status.Text == "Download stopped." && window.Download.Visibility == Visibility.Collapsed &&
                player.Playlist.Count == 1, "revoking permission stops an in-flight download and restores the picker");
        }
        finally { window.Close(); }

        options.KaraokeManualDownload = true;
        using var pendingSong = new WaitingDownload();
        using var pendingClient = new HttpClient(pendingSong);
        window = new KaraokeWindow(songs, player, () => options, (_, _) => throw new Exception("Cancelled performance started"),
            library: connection, downloadClient: pendingClient);
        try
        {
            window.Prepare("Other", page, group: true, queue: false);
            Check(window.Heading.Text == "Group song request" && window.Results.SelectedIndex == 1,
                "the group sing request keeps its action and best title in the picker");
            window.DownloadRights.IsChecked = true;
            WaitUntil(() => window.Play.IsEnabled);
            window.Play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => pendingSong.Started.Task.IsCompleted);
            window.CancelPerformanceRequest();
            WaitUntil(() => window.Actions.IsEnabled);
            Check(window.Status.Text == "Download stopped." && player.Playlist.Count == 1 && window.Play.IsEnabled,
                "stop singing cancels a pending performance before it reaches the player");
        }
        finally { window.Close(); }
        var actions = new List<(string file, bool queue)>();
        int recordings = 0, captions = 0;
        using var fixture = new HttpClient(new DownloadFixture(request =>
        {
            if (request.RequestUri!.Host == "storage.neurokaraoke.com")
            {
                recordings++;
                return new HttpResponseMessage { Content = new ByteArrayContent(TestPcm()) };
            }
            if (request.RequestUri.AbsoluteUri == "https://api.neurokaraoke.com/api/songs/manual-03/lyrics")
            {
                captions++;
                return new HttpResponseMessage { Content = new StringContent("""
                    [{"time":1,"text":"Caption test"},{"time":"00:03.00","text":"♪"}]
                    """) };
            }
            throw new Exception("Unexpected request for " + request.RequestUri);
        }));
        var picks = new KaraokePage([entry with { Id = "manual-03", Title = "PCM check" },
            entry with { Id = "manual-04", Title = "Second test" }], 2, false);
        window = new KaraokeWindow(dir, player, () => options, (file, queue) => { actions.Add((file, queue)); return true; },
            library: connection, downloadClient: fixture);
        window.Prepare("PCM check", picks, group: true, queue: true);
        window.DownloadRights.IsChecked = true;
        WaitUntil(() => window.Download.IsEnabled);
        Check(window.GroupRequest && window.Heading.Text == "Queue a song" && window.Queue.FontWeight == FontWeights.SemiBold &&
            !window.Queue.IsDefault && window.Play.Content.Equals("Download and sing") && window.Queue.Content.Equals("Download and queue") &&
            window.Captions.Visibility == Visibility.Visible && window.Captions.IsChecked != true && recordings == 0,
            "unresolved group requests show explicit actions and wait for a click");
        window.Captions.IsChecked = true;
        window.Queue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitUntil(() => window.Actions.IsEnabled);
        Check(actions.Count == 1 && actions[0].queue && recordings == 1 && captions == 1 &&
            window.Play.Content.Equals("Sing"), "one click downloads and enqueues the selected song once");
        string track = actions[0].file;
        Check(TimedCaptions.Load(track).At(2) == "Caption test" && TimedCaptions.Load(track).At(4) == "",
            "the selected caption file is readable next to the saved song");
        Check(SongPlayer.ScoreSeconds(track) == 8, "the native audio reader measures the duration of a synthetic WAV");
        var timing = File.ReadAllLines(Path.ChangeExtension(track, ".sing"));
        string mouth = timing.Single(x => x.StartsWith("mouth="))[6..];
        var beats = timing.Single(x => x.StartsWith("beats="))[6..].Split(' ').Select(x =>
            double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Check(mouth.Length == 200 && mouth[..25].All(x => x == '0') && mouth[25..75].Any(x => x != '0') &&
            mouth[75..].All(x => x == '0') && beats.Length >= 12 && beats.Zip(beats.Skip(1)).All(pair => pair.Second > pair.First),
            "native animation timing follows the audio and closes the mouth in caption gaps");
        window.Results.SelectedIndex = 1;
        Check(window.DownloadRights.IsChecked != true && !window.Download.IsEnabled && window.Captions.IsChecked != true && recordings == 1,
            "recording and caption permission reset for each song");
        window.DownloadRights.IsChecked = true;
        WaitUntil(() => window.Download.IsEnabled);
        window.Play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitUntil(() => window.Actions.IsEnabled);
        Check(actions.Count == 2 && !actions[1].queue && actions[1].file != track && recordings == 2 && captions == 1 &&
            !File.Exists(Path.ChangeExtension(actions[1].file, ".lrc")), "download and sing starts only the clicked song and skips unchecked captions");
        var remove = KaraokeCopies.Remove(songs, player.Key(track), () => false);
        WaitUntil(() => remove.IsCompleted);
        Check(remove.GetAwaiter().GetResult() && !File.Exists(track) && !File.Exists(Path.ChangeExtension(track, ".sing")) &&
            !File.Exists(Path.ChangeExtension(track, ".lrc")) && File.Exists(actions[1].file),
            "automatic cleanup covers the downloaded audio and both timing files without deleting a second song");
    }

    // A synthetic signal for decoder tests. No music, network access or sound output.
    private static byte[] TestPcm()
    {
        const int rate = 16000, samples = rate * 8;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8); writer.Write(36 + samples * 2); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate);
        writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(samples * 2);
        for (int i = 0; i < samples; i++)
            writer.Write((short)(i % (rate / 2) < rate / 8 ? (i / 16 % 2 == 0 ? 6000 : -6000) : 0));
        return stream.ToArray();
    }
}
