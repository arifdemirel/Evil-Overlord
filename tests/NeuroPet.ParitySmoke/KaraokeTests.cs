using System.IO;
using System.Net.Http;
using System.Text.Json;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static async Task TestKaraoke(string dir)
    {
        var settings = new PetSettings();
        const string credits = "Neuro-sama & Evil Neuro";
        Check(SongRequests.By(credits, "Neuron") && SongRequests.By(credits, "Eviling") && !SongRequests.By(credits, "Tuteling"),
            "catalog duet credits resolve the same performers as local song requests");
        Check(!settings.Karaoke && !settings.KaraokeDelete, "catalog lookup and copy deletion start disabled");
        Check(!settings.KaraokeChat, "catalog requests from chat require separate consent");
        Check(!settings.KaraokeManualDownload, "manual song downloads start disabled");
        settings.KaraokeManualDownload = settings.KaraokeChat = settings.Karaoke = settings.KaraokeDelete = true;
        string profile = Path.Combine(dir, "karaoke-test.json");
        settings.Save(profile);
        Check(PetSettings.Load(profile) is { Karaoke: true, KaraokeChat: true, KaraokeManualDownload: true, KaraokeDelete: true }, "karaoke preferences survive a settings reload");
        await TestManualDownload(Path.Combine(dir, "download-fixture"));

        int calls = 0;
        using var client = new HttpClient(new DownloadFixture(request =>
        {
            calls++;
            Check(request.RequestUri!.AbsoluteUri == "https://api.neurokaraoke.com/api/songs" && request.Method == HttpMethod.Post,
                "karaoke lookup uses only the catalog endpoint");
            using var json = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            Check(json.RootElement.GetProperty("search").GetString() == "Test A" &&
                json.RootElement.GetProperty("page").GetInt32() == 1 && json.RootElement.GetProperty("pageSize").GetInt32() == 25,
                "catalog query is trimmed and paginated");
            return new HttpResponseMessage { Content = new StringContent("""
                {"totalCount":74,"items":[
                  {"id":"abcd-1234","title":"Test A","coverArtists":["Evil","Neuro"],"originalArtists":["Fixture"],
                   "absolutePath":"https://example.invalid/ignored","duration":95,"streamDate":"2026-12-01T00:00Z"},
                  {"id":"abcd-1234","title":"duplicate"},{"id":"../other","title":"not an id"},null]}
                """) };
        }));
        var page = await KaraokeCatalog.Search("  Test A ", 1, default, client);
        var entry = page.Items.Single();
        Check(calls == 1 && page.HasMore && entry.RecordingPath == null && entry.Label == "Evil & Neuro - Test A" && entry.Details.Contains("1:35") &&
            entry.Date == "2026-12-01", "catalog ignores media URLs, duplicates and malformed entries");
        Check(entry.Match(["Test A.wav", "Evil & Neuro - Test A (Instrumental).wav", "Evil & Neuro - Test A (Vocals).wav"]) ==
            "Evil & Neuro - Test A (Vocals).wav", "karaoke prefers the local vocal recording with matching performers");
        var test = new KaraokeEntry("site-001", "Testing", "Neuro", "Sample", "", 100);
        var live = test with { Id = "live-001", Title = "Testing (Live)" };
        Check(SongRequests.Best([live, test], "Testing", null) == test &&
            SongRequests.Best([test, live], "Testing (Live)", null) == live && SongRequests.Best([live], "Testing", "Neuron") == null,
            "live catalog versions require a matching request before automatic selection");
        const string candidate = "Neuro - Testin.wav";
        Check(SongRequests.Match(test, [candidate], _ => 112) == candidate &&
            SongRequests.Match(test, [candidate], _ => 113) == null,
            "catalog matching recognizes the alternate English ending and the twelve-second recording tolerance");
        var original = test with { Artists = "Neuro" };
        const string duet = "Neuro & Evil - Testing.wav";
        Check(SongRequests.Match(original, [duet], _ => 102) == duet &&
            SongRequests.Match(original, [duet], _ => 103) == null && SongRequests.Match(test, [duet], _ => 100) == null,
            "a missing duet credit requires an original artist, a shared performer and duration within two seconds");
        Check(test.Match(["Neuro - Testing (Piano).wav", "Neuro - Testing (Cover).wav"]) == null &&
            SongRequests.Choose(SongRequests.Rank(["Neuro - Testing (Remix).wav"], "Testing", null), "Testing") == null,
            "alternate versions stay available for review without automatically replacing the requested recording");
        string scored = Path.Combine(dir, "Neuro - Testing.wav");
        File.WriteAllBytes(scored, [0]);
        Check(SongPlayer.ScoreSeconds(scored) == null && await KaraokeRequests.MatchAsync(test, dir, [scored], null, [], default) == scored,
            "unknown score lengths do not use the fallback playback duration for comparison");
        File.WriteAllText(Path.ChangeExtension(scored, ".sing"), "seconds=115");
        Check(await KaraokeRequests.MatchAsync(test, dir, [scored], null, [], default) == null,
            "the background catalog resolver reads matching local timing metadata");
        string source = Path.Combine(dir, "my file.wav");
        string songs = Path.Combine(dir, "local songs");
        File.WriteAllBytes(source, [1,2,3,4]);
        File.WriteAllText(Path.ChangeExtension(source, ".lrc"), "fixture");
        File.WriteAllText(Path.ChangeExtension(source, ".sing"), "seconds=10");
        string copy = KaraokeCopies.Import(songs, source, entry.Id, true, default);
        using var player = new SongPlayer();
        player.LoadPlaylist(songs);
        string key = player.Key(copy);
        Check(entry.Match(player.Playlist) == copy && player.PrepareAt(0) && player.ActiveFile == copy,
            "chosen copy is indexed, linked to its request and prepared without starting audio");
        Check(!await KaraokeCopies.Remove(songs, key, () => player.ActiveFile == copy), "active recording is protected");
        player.Stop();
        Check(!KaraokeCopies.Managed("Karaoke/request-abcd-1234_0123456789abcdef0123456789abcdef/../name.wav") &&
            !await KaraokeCopies.Remove(songs, "my file.wav", () => false), "normal files and path traversal cannot become cleanup targets");
        settings.BirthdayTrack = key;
        Check(KaraokeCopies.Keep(settings, key), "birthday selection is protected from automatic cleanup");
        settings.BirthdayTrack = "";
        var list = settings.Playlists.Create("Keep", [key])!;
        Check(!await KaraokeCopies.Remove(songs, key, () => KaraokeCopies.Keep(settings, key)), "saved playlist protects karaoke copy");
        list.Tracks.Clear();
        settings.Playlists.Upcoming.AddLast(key);
        Check(KaraokeCopies.Keep(settings, key), "queue protects karaoke copy");
        settings.Playlists.Clear();
        int checks = 0;
        Check(!await KaraokeCopies.Remove(songs, key, () => ++checks >= 3) && File.Exists(copy), "playlist protection is checked again after hashing");
        Check(await KaraokeCopies.Remove(songs, key, () => KaraokeCopies.Keep(settings, key)) &&
            !File.Exists(copy) && !File.Exists(Path.ChangeExtension(copy, ".lrc")) && !File.Exists(Path.ChangeExtension(copy, ".sing")) &&
            File.Exists(source) && File.Exists(Path.ChangeExtension(source, ".lrc")), "cleanup removes only the app copy and its own timing files");
        copy = KaraokeCopies.Import(songs, source, null, false, default);
        player.LoadPlaylist(songs);
        Check(!File.Exists(Path.ChangeExtension(copy, ".lrc")), "timing file import can be disabled");
        var fake = Path.Combine(songs, "Karaoke", "request-personal_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fake);
        var fakeAudio = Path.Combine(fake, Path.GetFileName(copy));
        File.Copy(copy, fakeAudio);
        File.Copy(Path.Combine(Path.GetDirectoryName(copy)!, ".evil-pet-copy"), Path.Combine(fake, ".evil-pet-copy"));
        await player.RefreshPlaylistAsync(songs, changed: true);
        Check(!await KaraokeCopies.Remove(songs, player.Key(fakeAudio), () => false) && File.Exists(fakeAudio),
            "a copied receipt cannot authorize removal of an identical track in another folder");
        File.AppendAllText(copy, "edit");
        Check(!await KaraokeCopies.Remove(songs, player.Key(copy), () => false) && File.Exists(copy), "an edited recording is preserved");
        var other = KaraokeCopies.Import(songs, source, null, true, default);
        File.AppendAllText(Path.ChangeExtension(other, ".sing"), "edit");
        player.LoadPlaylist(songs);
        Check(other != copy && !await KaraokeCopies.Remove(songs, player.Key(other), () => false) && File.Exists(other),
            "duplicate names remain isolated and edits to timing files protect the entire set");
    }

    private sealed class WaitingDownload : HttpMessageHandler
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        }
    }

    private static async Task TestManualDownload(string songs)
    {
        using var metadata = new HttpClient(new DownloadFixture(_ => new HttpResponseMessage { Content = new StringContent("""
            {"totalCount":1,"items":[{"id":"fixture-01","title":"Test","hasLyrics":true,"absolutePath":"/uploads/A%20B #1?.mp3"}]}
            """) }));
        var entry = (await KaraokeCatalog.Search("Test", 0, default, metadata)).Items.Single();
        Check(entry.HasLyrics, "the song catalog reports available captions without fetching text");
        var lrc = CatalogCaptions.ConvertToLrc("""
            [{"time":"00:00:05.37","text":"  Fixture\n one "},{"time":59.999,"text":"♪"},
             {"time":"01:02.5","text":"Two [03:02]"},{"time":-1,"text":"bad"},{"time":"0:64","text":"bad"},{}]
            """u8.ToArray());
        Check(lrc?.ReplaceLineEndings("\n") == "[00:05.37]Fixture one\n[01:00.00]\n[01:02.50]Two (03:02)\n",
            "timed text handles hours, fractional seconds, timestamp rollover, clear cues and embedded tags");
        Check(CatalogCaptions.ConvertToLrc("""[{"time":3,"text":"♫"}]"""u8.ToArray()) == null,
            "a caption response with no text does not create an empty sidecar");
        Check(KaraokeDownload.Address(entry)?.AbsoluteUri == "https://idk.neurokaraoke.com/uploads/A%20B%20%231%3F.mp3",
            "catalog upload paths use a fixed host and escaped filenames");
        foreach (var path in new[] { "//other.invalid/a.mp3", "https://other.invalid/a.mp3", "../a.mp3", "%2e%2e/x.wav",
            "uploads/%2fx.mp3", "a\\b.wav", "foo/%252e%252e/a.wav", "empty.exe", "file.wav?next=evil" })
            Check(KaraokeDownload.Address(entry with { RecordingPath = path }) == null, "reject unsafe or unsupported recording path " + path);

        var handler = new WaitingDownload();
        using var stalled = new HttpClient(handler);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var progress = new Progress<int>();
        var pending = KaraokeDownload.SaveAsync(entry, songs, progress, cancel.Token, stalled);
        await handler.Started.Task.WaitAsync(cancel.Token);
        Check(await KaraokeDownload.SaveAsync(entry, songs, progress, cancel.Token, stalled) == null,
            "a second pet cannot start or queue a parallel song download");
        cancel.Cancel();
        try { await pending; throw new Exception("Expected cancellation"); }
        catch (OperationCanceledException) { Check(!Directory.Exists(songs), "cancelled download leaves the library untouched"); }

        foreach (string mode in new[] { "redirect", "oversized", "truncated", "html" })
        {
            using var client = new HttpClient(new DownloadFixture(_ =>
            {
                var response = new HttpResponseMessage { Content = new StringContent(mode == "html" ? "<html>oops</html>" : "ID3 dummy header") };
                if (mode == "redirect") response.StatusCode = System.Net.HttpStatusCode.Found;
                if (mode == "oversized") response.Content.Headers.ContentLength = 80_000_001;
                if (mode == "truncated") response.Content.Headers.ContentLength = 100;
                return response;
            }));
            try { await KaraokeDownload.SaveAsync(entry, songs, progress, default, client); throw new Exception("Accepted " + mode); }
            catch (InvalidDataException) { Check(!Directory.Exists(songs), "no library entry for " + mode + " response"); }
        }
        using var unavailable = new HttpClient(new DownloadFixture(request =>
            request.RequestUri?.Host == "api.neurokaraoke.com" ? new HttpResponseMessage { Content = new StringContent("{bad json") }
                : new HttpResponseMessage { Content = new ByteArrayContent(TestPcm()) }));
        var song = await KaraokeDownload.SaveAsync(entry with { RecordingPath = "test.wav" }, songs,
            progress, default, unavailable, captions: true);
        Check(song != null && File.Exists(song) && SongPlayer.ScoreSeconds(song) == 8 && !File.Exists(Path.ChangeExtension(song, ".lrc")),
            "unavailable catalog captions preserve the selected recording and local animation timing");
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        try { RecordingScore.TryCreate(song!, stopped.Token); throw new Exception("Expected score cancellation"); }
        catch (OperationCanceledException) { Check(SongPlayer.ScoreSeconds(song!) == 8, "cancelled timing work preserves an existing score"); }
    }
}
