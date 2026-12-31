using System.IO;
using System.Windows;
using System.Windows.Controls;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static void TestJavaSongLists()
    {
        var temp = Directory.CreateTempSubdirectory("pet-java-playlists-");
        try
        {
            string root = Directory.CreateDirectory(Path.Combine(temp.FullName, "songs")).FullName;
            string file = Path.Combine(temp.FullName, "songlists.tsv");
            string[] keys = ["Sample.wav", "renamed.wav", "album/Sample.wav", "a/Twin.wav", "b/Twin.wav",
                "album/Unique.wav", "Karaoke/request-site-002_test/Own.wav"];
            foreach (var key in keys)
            {
                var path = Path.Combine(root, key);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, [0]);
            }
            File.WriteAllText(Path.Combine(root, "karaoke.tsv"), "site-001\trenamed.wav\n");
            File.WriteAllLines(file, [
                "# saved playlists", "list\tEvening", "file\tSAMPLE.wav", "file\tUnique.wav", "file\tSample.wav",
                "site\tsite-001\tAlias\tignored\t9\t0", "site\tsite-002\tLocal\tignored\t1\t0",
                "file\tTwin.wav", "site\tsite-003\tOffline example\thttps://example.invalid/test\t1\t1", "file\tMissing.wav",
                "file\t../Sample.wav", "file\tC:\\Songs\\Sample.wav", "file\thttps://example.invalid/a.wav", "file\tnotes.txt",
                "list\tMorning", "file\trenamed.wav", "queue\tloop\trandom", "file\tSample.wav", "file\tGone.wav", "file\tSample.wav"
            ]);
            using var player = new SongPlayer();
            player.LoadPlaylist(root);
            var draft = JavaSongLists.Read(file, root, player.Playlist, default);
            Check(draft.Lists.Count == 2 && draft.Lists[0].Tracks.Take(5).SequenceEqual([keys[0], keys[5], keys[0], keys[1], keys[6]]),
                "Java import keeps order, duplicates, direct filenames, unique nested names and both recording ID formats");
            Check(draft.Missing == 4 && draft.Skipped == 4 && draft.Lists[0].Tracks.Count == 8 &&
                player.AvailableTracks(draft.Lists[0]).Length == 5 && JavaSongLists.Label(draft.Lists[0].Tracks[6]) == "Offline example",
                "ambiguous and missing songs stay unresolved while external paths and non-media entries are skipped");
            Check(draft.Queue.Count == 3 && draft.AvailableQueue.SequenceEqual([keys[0], keys[0]]) && draft.Loop && draft.Shuffle,
                "the complete Java queue survives separately from its playable subset");
            var preview = new PlaylistImportWindow(draft);
            Check(!preview.IsVisible && preview.Names.Items.Count == 3 && preview.AppendQueue.IsChecked == false &&
                preview.ApplyModes.IsChecked == false && preview.Summary.Text.Contains("4 missing"),
                "offscreen import preview leaves playback preferences and the active queue alone by default");
            preview.Close();
            var queue = new LocalPlaylists();
            queue.Upcoming.AddLast(keys[0]);
            queue.Upcoming.AddLast(keys[1]);
            var duplicate = queue.Upcoming.AddLast(keys[0]);
            Check(queue.Take(player, duplicate) == player.Resolve(keys[0]) && queue.InRound &&
                queue.Upcoming.SequenceEqual([keys[0], keys[1]]), "play selected consumes only the chosen duplicate and preserves upcoming order");
            Check(queue.Take(player, duplicate) == -1 && queue.Upcoming.Count == 2,
                "a stale queue selection cannot consume another entry");
            Check(queue.Next(player, false, false, Random.Shared) == player.Resolve(keys[0]) &&
                queue.Next(player, false, false, Random.Shared) == player.Resolve(keys[1]) &&
                queue.Next(player, false, true, Random.Shared) == player.Resolve(keys[0]),
                "repeat all includes a manually chosen queue entry");
            var book = new LocalPlaylists();
            book.Create("Evening", [keys[1]]);
            book.Upcoming.AddLast(keys[1]);
            var first = draft.Apply(book, false);
            Check(first?.Name == "Evening 2" && book.Lists.Count == 4 && book.Upcoming.SequenceEqual([keys[1]]) &&
                book.Find("Imported queue")!.Tracks.SequenceEqual(draft.Queue), "non-destructive import names conflicts and preserves the old queue");

            var settings = new PetSettings();
            settings.Playlists.Upcoming.AddLast(keys[1]);
            (bool shuffle, bool loop)? modes = null;
            int saves = 0;
            var editor = new PlaylistWindow(settings, player, player.IndexedPath(keys[0]), () => saves++,
                () => throw new Exception("Unexpected playback"), root, (shuffle, loop) => modes = (shuffle, loop));
            try
            {
                void Click(string caption) => ((Grid)editor.Content).Children.OfType<DockPanel>()
                    .SelectMany(x => x.Children.OfType<WrapPanel>()).SelectMany(x => x.Children.OfType<Button>())
                    .Single(b => (string)b.Content == caption).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                editor.ApplyImport(draft, true, true);
                Check(saves == 1 && modes == (true, true) && settings.Playlists.Upcoming.SequenceEqual([keys[1], keys[0], keys[0]]) &&
                    editor.Lists.SelectedIndex == 0, "explicit import choices append only playable entries and apply repeat and shuffle");
                editor.Songs.SelectedIndex = 6;
                Click("Queue selected");
                Check(saves == 1 && editor.Songs.SelectedItem!.ToString() == "Missing  ·  Offline example",
                    "an unresolved catalog entry cannot enqueue a website location");
                Click("Relink");
                Click("Queue selected");
                Check(saves == 3 && editor.Songs.SelectedIndex == 6 && settings.Playlists.Upcoming.Count == 4 &&
                    settings.Playlists.Lists[0].Tracks[6] == keys[0] && draft.Lists[0].Tracks[6].StartsWith('?'),
                    "relinking and queueing one recording leaves the import draft intact");
                editor.Library.SelectedIndex = player.Resolve(keys[1]);
                Click("Relink");
                Check(saves == 3 && settings.Playlists.Lists[0].Tracks[6] == keys[0], "relink cannot silently replace a working track");
            }
            finally { editor.Close(); }
            string own = Path.Combine(temp.FullName, "replacement.wav");
            File.WriteAllBytes(own, [0, 1, 0]);
            File.WriteAllText(Path.ChangeExtension(own, ".sing"), "seconds=12");
            var missing = draft.Lists[0].Tracks[6];
            string attached = Task.Run(() => JavaSongLists.Attach(player, root, missing, own, default)).GetAwaiter().GetResult();
            Check(File.Exists(own) && attached != own && player.PositionOf(attached) >= 0 &&
                SongPlayer.ScoreSeconds(attached) == 12 && SongRequests.Describe(attached).Id == "site-003",
                "a replacement recording preserves the user's original, timing metadata and Java catalog ID");
            int total = player.Playlist.Count;
            Check(JavaSongLists.Attach(player, root, missing, attached, default).GetAwaiter().GetResult() == attached &&
                player.Playlist.Count == total, "selecting an indexed replacement does not copy it twice");
            bool rejected = false;
            File.WriteAllText(file, "file\tignored.wav\n");
            try { JavaSongLists.Read(file, root, player.Playlist, default); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "a file with no playlist or queue cannot be imported");
            bool cancelled = false;
            try { JavaSongLists.Read(file, root, player.Playlist, new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "a closed playlist editor cancels the import reader");
        }
        finally { temp.Delete(true); }
    }
}
