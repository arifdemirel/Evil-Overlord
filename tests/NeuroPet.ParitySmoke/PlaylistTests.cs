using System.IO;
using System.Windows;
using System.Windows.Controls;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static void TestLocalPlaylists()
    {
        var chat = new Companion();
        PetCommand? Ask(string text) => chat.Interpret(text, DateTimeOffset.Now);
        Check(Ask("Please play my playlist Road Trip") == new PetCommand("playList", "Road Trip") &&
            Ask("queue playlist Evening") == new PetCommand("queueList", "Evening") &&
            Ask("shuffle the playlist Evening") == new PetCommand("shuffleList", "Evening"),
            "English playlist commands preserve the requested list name");
        Check(Ask("show my playlists")?.Action == "playlists" && Ask("play the queue")?.Action == "playQueue" &&
            Ask("mix the queue")?.Action == "mixQueue" && Ask("play in order") == new PetCommand("shuffle", "off"),
            "English playlist, queue and ordering commands");
        Check(Ask("don't play playlist Evening")?.Action != "playList" &&
            Ask("sing play playlist Evening")?.Action == "requestSong" && Ask("queue Evening")?.Action == "queueSong",
            "negative requests and song titles stay out of playlist handling");
        var folder = Directory.CreateTempSubdirectory("pet-playlists-").FullName;
        string profile = Path.Combine(folder, "settings.json");
        string[] dirs = [Path.Combine(folder, "original"), Path.Combine(folder, "replacement")];
        string[] keys = ["first.wav", "sub/first.wav", "another.wav"];
        var rng = new Random(190);
        try
        {
            foreach (string dir in dirs)
            {
                Directory.CreateDirectory(Path.Combine(dir, "sub"));
                foreach (string key in keys) File.WriteAllBytes(Path.Combine(dir, key), []);
            }
            using var player = new SongPlayer();
            player.LoadPlaylist(dirs[0]);
            Check(keys.All(key => player.Resolve(key) >= 0 && player.Key(player.IndexedPath(key)!) == key),
                "playlist keys distinguish folders containing the same file name");
            var settings = new PetSettings { SingAlone = true };
            var book = settings.Playlists;
            var list = book.Create("  Test\tlist  ", keys)!;
            var second = book.Create("Test list", [])!;
            Check(list.Name == "Test list" && second.Name == "Test list 2" &&
                book.Create(" \n", []) == null && !book.Rename(second, list.Name),
                "playlist names are cleaned, unique and non-empty");
            book.Source = list.Name;
            Check(book.Rename(list,"Evening") && book.Source == "Evening" &&
                !list.Add("FIRST.wav") && list.Move(0,1) && list.Tracks[0] == keys[1] && !list.Move(0,-1),
                "renames preserve the occasional source and moving a track respects bounds");
            foreach (string key in list.Tracks) book.Upcoming.AddLast(key);
            book.Upcoming.AddLast(keys[2]);
            settings.Save(profile);
            Check(!File.ReadAllText(profile).Contains("original"), "saved playlists keep no absolute library paths");
            var loaded = PetSettings.Load(profile);
            book = loaded.Playlists;
            Check(loaded.SingAlone && book.Source == "Evening" && book.Find("evening")!.Tracks.SequenceEqual(list.Tracks) &&
                book.Upcoming.SequenceEqual(list.Tracks.Append(keys[2])), "named lists and ordered queue survive a restart including repeated entries");
            player.LoadPlaylist(dirs[1]);
            Check(player.AvailableKey(Path.Combine(dirs[0],keys[0])) == null &&
                player.AvailableKey(Path.Combine(dirs[1],keys[0])) == keys[0],
                "an open library cannot queue a stale selection after a reload");
            Check(book.Next(player,false,false,rng) == player.Resolve(keys[1]) &&
                player.IndexedPath(keys[1])!.StartsWith(dirs[1]), "queue resolves after the local pack moves");
            book.Clear();
            book.Upcoming.AddLast("../first.wav");
            book.Upcoming.AddLast("https://example.invalid/song.wav");
            book.Upcoming.AddLast(Path.Combine(dirs[0], keys[0]));
            Check(book.Next(player,true,true,rng) == -1 && book.Upcoming.Count == 0 && !book.InRound,
                "non-library entries cannot escape the local index or trigger playback");
            foreach (var key in keys) book.Upcoming.AddLast(key);
            var shuffled = Enumerable.Range(0, keys.Length).Select(_ => book.Next(player,true,false,rng)).ToHashSet();
            Check(shuffled.SetEquals([0,1,2]) && book.Next(player,true,false,rng) == -1,
                "shuffle plays each queued entry once without leaking into the full library");
            foreach (var key in keys) book.Upcoming.AddLast(key);
            Check(Enumerable.Range(0,7).All(i => book.Next(player,false,true,rng) == player.Resolve(keys[i % keys.Length])),
                "repeat all stays inside the playlist");
            book.Clear();
            Check(book.Next(player,false,true,rng) == -1, "clearing the queue forgets any repeat cycle");
            var solo = new OccasionalSongs();
            var allowed = new HashSet<string> { player.IndexedPath(keys[1])! };
            Check(solo.Pick(player.Playlist,null,rng,allowed) == player.Resolve(keys[1]) &&
                solo.Pick(player.Playlist,null,rng,new HashSet<string>()) == -1,
                "occasional singing is limited to the selected playlist even with duplicate titles");
            File.Delete(Path.Combine(dirs[1],keys[2]));
            book.Upcoming.AddLast(keys[2]);
            book.Upcoming.AddLast(keys[1]);
            Check(book.Next(player,false,false,rng) == player.Resolve(keys[1]), "queue skips a disappeared local file");
            book.Clear();
            int saves = 0;
            var window = new PlaylistWindow(loaded, player, player.IndexedPath(keys[0]), () => saves++,
                () => throw new Exception("Unexpected playback"));
            try
            {
                void Click(string text) => ((Grid)window.Content).Children.OfType<DockPanel>()
                    .SelectMany(x => x.Children.OfType<WrapPanel>()).SelectMany(x => x.Children.OfType<Button>())
                    .Single(b => (string)b.Content == text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!window.IsVisible && window.Lists.Items.Count == 2 && window.Songs.Items.Count == 3,
                    "hidden WPF editor loads saved lists and songs");
                Click("Queue all");
                Check(book.Upcoming.SequenceEqual(new[] {keys[1], keys[0]}), "queue all skips missing files");
                window.ListName.Text = "Later";
                Click("From queue");
                Check(book.Find("Later")?.Tracks.SequenceEqual(book.Upcoming) == true, "copying the queue preserves its order");
                window.Songs.SelectedIndex = 1;
                Click("Move up");
                Click("Remove");
                Check(book.Find("Later")!.Tracks.SequenceEqual([keys[1]]) && book.Upcoming.Count == 2,
                    "playlist edits leave the active queue untouched");
                ((Button)((DockPanel)((Grid)window.Content).Children[1]).Children.OfType<DockPanel>().Single()
                    .Children.OfType<Button>().Single()).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(book.Find("Later")!.Tracks.SequenceEqual(new[] {keys[1], keys[0]}) && saves == 5,
                    "add song resolves the selected local track and persists each edit");
                window.ListName.Text = "Morning";
                Click("Rename");
                Check(book.Find("Morning") != null && book.Find("Later") == null, "editor keeps the renamed list selected");
            }
            finally { window.Close(); }
            book.Delete(book.Find("Evening")!);
            Check(book.Source.Length == 0 && book.Upcoming.Count == 2, "deleting the source preserves the queue");
            File.WriteAllText(profile,"{\"Character\":\"Weuron\",\"Playlists\":{\"Lists\":[null],\"Upcoming\":null}}");
            var repaired = PetSettings.Load(profile);
            Check(repaired.Character == "Weuron" && repaired.Playlists.Lists.Count == 0 && repaired.Playlists.Upcoming.Count == 0,
                "malformed optional playlist entries do not discard unrelated preferences");
        }
        finally
        {
            File.Delete(profile);
            foreach (string dir in dirs)
            {
                foreach (string key in keys) File.Delete(Path.Combine(dir, key));
                Directory.Delete(Path.Combine(dir, "sub"));
                Directory.Delete(dir);
            }
            Directory.Delete(folder);
        }
    }
}
