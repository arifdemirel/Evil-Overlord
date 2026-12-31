using System.IO;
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
                    var frame = new DispatcherFrame();
                    picker.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                    Dispatcher.PushFrame(frame);
                    Thread.Sleep(1);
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
}
