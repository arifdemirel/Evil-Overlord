using System.IO;
using System.Net.Http;
using System.Text.Json;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private sealed class SlowCatalog : HttpMessageHandler
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Started.TrySetResult();
            // Simulate a delayed response arriving even after the user changed their mind.
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return new HttpResponseMessage { Content = new StringContent("""
                {"totalCount":1,"items":[{"id":"changed-001","title":"Alias","coverArtists":["Evil"]}]}
                """) };
        }
    }

    private static async Task TestConnectedSongs(string temp)
    {
        string dir = Path.Combine(temp, "request-library");
        string songs = Path.Combine(temp, "request-songs");
        string pref = Path.Combine(temp, "request-folder.dpapi");
        var album = Directory.CreateDirectory(Path.Combine(dir, "Album"));
        Directory.CreateDirectory(songs);
        string Track(string name) => Path.Combine(album.FullName, name + ".wav");
        static void FixtureFile(string name) => File.WriteAllBytes(name, [8, 6, 7, 5]);
        FixtureFile(Track("Evil - Test Alpha"));
        FixtureFile(Track("Neuro - Test Alpha"));
        FixtureFile(Track("Smith - Test Beta"));
        FixtureFile(Track("Evil - Second Edition"));
        FixtureFile(Track("Evil - Third Edition"));
        File.WriteAllText(Path.ChangeExtension(Track("Neuro - Test Alpha"), ".sing"), "seconds=8");
        File.WriteAllText(Path.ChangeExtension(Track("Neuro - Test Alpha"), ".lrc"), "fixture");
        File.WriteAllText(Path.Combine(album.FullName, "ignore.txt"), "not media");
        var folder = new KaraokeLibrary(pref);
        using var player = new SongPlayer();
        int count = 0;
        using var web = new HttpClient(new DownloadFixture(req =>
        {
            using var json = JsonDocument.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            string? term = json.RootElement.GetProperty("search").GetString();
            Check(term is "Beta" or "Missing" or "Alias", "only approved catalog search terms leave the request resolver");
            count++;
            return new HttpResponseMessage { Content = new StringContent("""
                {"totalCount":3,"items":[
                    {"id":"changed-001","title":"Alias","coverArtists":["Evil"]},
                    {"id":"label-0001","title":"Beta","coverArtists":["Smith"],"absolutePath":"https://example.invalid/no-media"},
                    {"id":"label-0002","title":"Missing","coverArtists":["Neuro"],"absolutePath":"file:///ignored.wav"}]}
                """) };
        }));
        Task<KaraokeRequests.Result> Ask(string title, bool online, string account = "Neuron", CancellationToken ct = default)
            => KaraokeRequests.Resolve(songs, player, folder, title, account, () => online, ct, web);
        Check((await Ask("Test Alpha", false)).Path == null && count == 0, "an unconnected folder is never searched");
        folder.Connect(dir, songs);
        Check(new KaraokeLibrary(pref).Folder == dir && (await folder.ListAsync(default)).Length == 5,
            "folder consent survives reload and the connected inventory includes nested audio only");
        bool blocked = false;
        try { folder.Connect(songs, songs); } catch (ArgumentException) { blocked = true; }
        Check(blocked && folder.Folder == dir, "the managed songs directory cannot be its own source");
        try { await folder.CopyAsync(songs, Path.Combine(temp, "my file.wav"), null, true, default); blocked = false; }
        catch (IOException) { }
        Check(blocked, "connected copies cannot escape the selected folder");
        var copy = (await Ask("Test Alpha", true)).Path;
        Check((await Ask("", true)).Path == copy && count == 0 &&
            SongRequests.Any([Track("Neuro - Test Alpha"), Track("Evil - Test Alpha")], "Eviling") == Track("Evil - Test Alpha"),
            "random song requests prefer the requested singer and never contact the site");
        Check(copy != null && Path.GetFileName(copy) == "Neuro - Test Alpha.wav" && player.PositionOf(copy) >= 0 &&
            File.Exists(Path.ChangeExtension(copy, ".sing")) && File.Exists(Path.ChangeExtension(copy, ".lrc")) && count == 0,
            "a named singer wins the title tie and timing files follow the authorized recording");
        Check((await Ask("Test Alpha", true)).Path == copy && player.Playlist.Count == 1 && count == 0,
            "a second request reuses the local copy without a new import or web request");
        var ambiguous = await Ask("Edition", true);
        Check(ambiguous.Path == null && ambiguous.Connected.Length == 5 && count == 0, "ambiguous matches go to the picker");
        Check((await Ask("Missing", false)).Page == null && count == 0, "a missing recording with chat search disabled stays offline");
        var missing = await Ask("Missing", true);
        Check(missing.Page?.Items.Count == 3 && missing.Path == null && count == 1,
            "unmatched catalog results are returned for review without using remote locators");
        Check(!SongRequests.CanSend("a@b") && !SongRequests.CanSend("C:\\songs") && !SongRequests.CanSend("a") &&
            !SongRequests.CanSend(new string('b', 61)), "invalid or private-looking requests cannot be automatic catalog queries");
        var linked = KaraokeCopies.Import(songs, Track("Smith - Test Beta"), "changed-001", false, default);
        var alias = await Ask("Alias", true, "Eviling");
        Check(alias.Path == linked && alias.Page != null && count == 2 && player.PositionOf(linked) >= 0,
            "catalog request automatically resolves a previously linked recording with a different title");
        using (var delayed = new SlowCatalog())
        using (var slow = new HttpClient(delayed))
        using (var replacement = new CancellationTokenSource())
        {
            var previousSearch = KaraokeRequests.Resolve(songs, player, folder, "Alias", null, () => true,
                replacement.Token, slow);
            await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            replacement.Cancel();
            var winner = await Ask("Test Alpha", false);
            delayed.Release.SetResult();
            bool ignored = false;
            try { await previousSearch; } catch (OperationCanceledException) { ignored = true; }
            Check(ignored && winner.Path == copy, "a superseded online request cannot start a song after a newer local request");
        }
        using (var delayed = new SlowCatalog())
        using (var slow = new HttpClient(delayed))
        {
            bool allow = true;
            var lookup = KaraokeRequests.Resolve(songs, player, folder, "Alias", null, () => allow, default, slow);
            await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            allow = false;
            delayed.Release.SetResult();
            Check(await lookup is { Path: null, Page: null }, "revoking online chat search while waiting discards the response");
        }
        string oldFile = Path.Combine(dir, "renamed.wav");
        FixtureFile(oldFile);
        var legacy = new KaraokeLibrary(Path.Combine(temp, "legacy.dpapi"));
        legacy.Connect(dir, songs);
        string index = Path.Combine(dir, "karaoke.tsv");
        var inventory = await legacy.ListAsync(default);
        string? Lookup() => KaraokeRequests.FromIndex(dir, inventory, "label-0002", default);
        File.WriteAllText(index, "label-0002\t../renamed.wav\nlabel-0002\thttps://example.invalid/song.wav\nlabel-0002\tSmith - Test Beta.wav");
        Check(Lookup() == null, "Java catalog rows cannot access nested files, parent paths or URLs");
        File.WriteAllText(index, "label-0002\tunlisted.wav");
        FixtureFile(Path.Combine(dir, "unlisted.wav"));
        Check(Lookup() == null, "a Java catalog reference must be part of the connected inventory");
        File.WriteAllText(index, "label-0002\tRENAMED.wav\r\n");
        Check(Lookup() == oldFile, "the Java index resolves a direct child with Windows filename casing");
        var mapped = await KaraokeRequests.Resolve(songs, player, legacy, "Missing", "Neuron", () => true, default, web);
        Check(mapped.Path != null && player.PositionOf(mapped.Path) >= 0 && File.Exists(oldFile) &&
            SongRequests.Describe(mapped.Path).Id == "label-0002" && Path.GetFileName(mapped.Path) == "renamed.wav",
            "a catalog request reuses a Java recording, keeping the original and mapping its copy to the ID");
        File.Delete(oldFile);
        Check(Lookup() == null, "stale Java catalog references are ignored");
        var previous = folder.Connection;
        folder.Connect(null, songs);
        Check(previous.IsCancellationRequested && !File.Exists(pref) && new KaraokeLibrary(pref).Folder == null &&
            (await folder.ListAsync(default)).Length == 0 && File.Exists(Track("Neuro - Test Alpha")),
            "disconnect cancels the old connection, forgets the path and leaves the source intact");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        bool cancelled = false;
        try { await Ask("Missing", true, ct: stop.Token); } catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && count == 3, "a cancelled request cannot fall through to the catalog");
        var memory = new Companion();
        PetCommand? AskPet(string text) => memory.Interpret(text, DateTimeOffset.Now);
        Check(AskPet("Could you sing me the song “Test Again” please?") == new PetCommand("requestSong", "Test Again") &&
            AskPet("play us the song Example for us, please") == new PetCommand("playLocal", "Example") &&
            Companion.GroupAction("play \"Example\" now") == new PetCommand("playLocal", "Example"),
            "polite English requests extract the title for one performer or a group");
        Check(AskPet("play Example") == new PetCommand("playLocal", "Example") &&
            AskPet("play some music")?.Action == "sing" && AskPet("sing us anything")?.Action == "sing" &&
            AskPet("queue “Test Please”") == new PetCommand("queueSong", "Test Please"),
            "bare play requests remain local, generic phrases choose a song and quoted queue titles stay literal");
        Check(AskPet("play hide and seek")?.Action == "hide" && AskPet("play with Evil")?.Action == "play" &&
            AskPet("play my playlist Slow")?.Action == "playList" && AskPet("play the queue")?.Action == "playQueue" &&
            AskPet("play for cookies")?.Action == "duel" && AskPet("do not play Example")?.Action != "playLocal" &&
            AskPet("sing \"play with Evil\"") == new PetCommand("requestSong", "play with Evil"),
            "named songs do not reroute social play, games, negative prompts or playlist commands");
        var results = new[]
        {
            new KaraokeEntry("entry-001","Longer Test Alpha", "Neuro", "", "", 20),
            new KaraokeEntry("entry-002","Test Alpha", "Evil", "", "", 10),
            new KaraokeEntry("entry-003","Test Alpha (Vocals)", "Neuro", "", "", 10)
        };
        Check(SongRequests.Best(results, "test-alpha", "Neuron") == results[2] &&
            SongRequests.Best(results, "Test Alpha", "Eviling") == results[1] &&
            SongRequests.Best(results, "Test Alpha", null) == results[1] && SongRequests.Best(results, "est", null) == null,
            "catalog scoring prefers exact words then the requested singer, preserving source order for ties");
        Check(Companion.GroupAction("sing Test A") == new PetCommand("requestSong", "Test A") &&
            Companion.GroupAction("sing it again") == new PetCommand("encore", "same") &&
            Companion.GroupAction("sing")?.Action == "sing" && Companion.GroupAction("stop singing")?.Action == "stop",
            "group song commands use one performer and preserve title casing, stop and encore intent");
    }
}
