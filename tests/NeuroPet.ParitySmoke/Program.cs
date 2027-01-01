using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NeuroPet.App;
using NeuroPet.Core;
using NeuroPet.Core.Image;
using NeuroPet.Core.Actions;

static partial class Program
{
    private sealed class ErrandGround : NeuroPet.Core.Actions.IGround
    {
        public Rect WorkArea { get; } = new(-1000, 0, 1000, 360);
        public bool IsOnGround(Point anchor) => Math.Abs(anchor.Y - WorkArea.Bottom) < 2 ||
            anchor.X >= -900 && anchor.X <= -650 && Math.Abs(anchor.Y - 160) < 2;
        public double FloorY(double x) => x >= -900 && x <= -650 ? 160 : WorkArea.Bottom;
    }

    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine($"PASS {label}");
    }

    static void CheckPersonalMemory()
    {
        var facts = new Companion();
        var profile = new PetSettings();
        var now = new DateTimeOffset(2027, 3, 1, 12, 30, 0, TimeSpan.Zero);
        string? Say(string line) => facts.Interpret(line, now, "Eviling", profile)?.Argument;
        Say("People call me Jay");
        Say("My favourite drink is Tea");
        Say("I love tea");
        Check(facts.Nickname == "Jay" && facts.Likes.Count == 1 && Say("what's my name?") == "I call you Jay.",
            "nickname lookup excludes unrelated preferences and duplicates");
        Say("Actually, I don't like tea");
        Check(facts.Likes.Count == 0 && facts.Dislikes.Single() == "tea" && Say("what do I dislike?") == "You dislike tea.",
            "reversing a preference replaces the previous fact");
        Say("Remember that my cat is named Bean");
        Say("Note: my cat is named Bean");
        Check(facts.Notes.Count == 1 && Say("list notes") == "my cat is named Bean", "notes deduplicate and preserve capitalization");
        Say("My birthday is February 29th");
        Check(profile.Birthday == "02-29" && Say("when is my birthday?") == "Your birthday is February 29.",
            "month and day share the existing birthday setting");
        Say("My birthday is February 29, 2025");
        Check(profile.Birthday == "02-29", "an invalid date leaves the birthday unchanged");
        Say("I was born on March 7, 2001");
        Check(profile.Birthday == "2001-03-07", "spoken date includes an optional birthday year");
        Check(Say("remember that my password is not-a-real-password")?.Contains("won't save") == true &&
            Say("remember my card number 0000 0000 0000 0000")?.Contains("won't save") == true &&
            facts.Notes.Count == 1, "sensitive notes are rejected before persistence");
        Say("turn off memory");
        Say("call me Sam");
        Say("I hate beans");
        Check(facts.Nickname == "Jay" && facts.Dislikes.Count == 1 && facts.Recall() == "" &&
            facts.Address("Hi human!") == "Hi human!", "paused personal memory neither learns nor personalizes");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Check(facts.Save(path), "save personal memory");
            facts = Companion.Load(path);
            Check(!facts.RememberFacts && facts.Notes.Count == 1 && facts.Dislikes.Count == 1, "memory pause and facts survive relaunch");
        }
        finally { File.Delete(path); }
        Say("enable memory");
        Say("forget tea");
        Check(facts.Dislikes.Count == 0 && facts.Notes.Count == 1, "forget one preference by name");
        Say("forget everything");
        Say("no");
        Say("forget everything");
        now = now.AddSeconds(46);
        Say("yes");
        Check(facts.Nickname == "Jay" && profile.Birthday != "", "expired or declined clear confirmation keeps personal facts");
        Say("set a 15 minute timer");
        Say("forget everything");
        Say("yes");
        Check(facts.Recall() == "" && profile.Birthday == "" && facts.Reminders.Count == 1,
            "confirmed personal memory removal leaves timers intact");
    }

    static void CheckBedtime()
    {
        var start = new DateTimeOffset(2027, 2, 10, 23, 30, 0, TimeSpan.Zero);
        var bed = new Bedtime();
        Check(Bedtime.DelayMs(BedCue.Yawn) == (620, 4200) && Bedtime.DelayMs(BedCue.Urge) == (2600, 0) &&
            Bedtime.DelayMs(BedCue.Sleep) == (2300, 5200), "bedtime delays the first line, answering yawn and second nap");
        var high = new Bedtime();
        BedCue High(int s, bool ready = false, uint idle = 0) =>
            high.Tick(start.AddSeconds(s), 23, false, idle, ready, .5, canDescend: true);
        Check(High(0) == BedCue.None && High(135) == BedCue.None && High(165, true) == BedCue.Yawn &&
            High(1005, true) == BedCue.Urge && High(1845) == BedCue.Sleep,
            "a climber waits for a floor prompt but can descend for bedtime");
        int generation = high.Generation;
        high.Enough(start.AddSeconds(1846));
        Check(generation != high.Generation && High(5000) == BedCue.None && !high.Begun,
            "opting out invalidates pending bedtime lines");
        high = new Bedtime();
        Check(High(0) == BedCue.None && High(135, idle: 301000) == BedCue.Nap && !high.Begun,
            "an unattended climber can come down for a quiet nap");
        BedCue Step(int seconds, bool blocked = false, int idle = 0, bool ready = true) =>
            bed.Tick(start.AddSeconds(seconds), 23, blocked, (uint)idle, ready, .5);
        Check(Step(0) == BedCue.None && Step(134) == BedCue.None && !bed.Begun &&
            Step(135, blocked: true) == BedCue.None && Step(154) == BedCue.None &&
            Step(155, ready: false) == BedCue.None && Step(185) == BedCue.Yawn && bed.Begun,
            "bedtime waits for quiet mode to end and a free pet");
        bool first = bed.NeuroFirst;
        Check(Step(1025) == BedCue.Urge && first != bed.NeuroFirst && Step(1865) == BedCue.Sleep &&
            bed.NeuroFirst == first && Step(4264) == BedCue.None && Step(4265) == BedCue.Urge,
            "bedtime alternates speakers across midnight with a longer break after sleep");
        bed.Enough(start.AddSeconds(4266));
        Check(!bed.Begun && Step(8800) == BedCue.None && Step(24*3600) == BedCue.None &&
            Step(24*3600+135, idle: 310000) == BedCue.Nap && !bed.Begun &&
            Step(24*3600+735) == BedCue.Yawn && Step(30*3600) == BedCue.None && !bed.Begun,
            "bedtime honors opt-out, quiet unattended naps and morning reset");
        var eve = new DateTimeOffset(2027, 12, 31, 23, 30, 0, TimeSpan.Zero);
        Check(bed.Tick(eve, 23, false, 0, true, 0) == BedCue.None &&
            bed.Tick(eve.AddHours(1), 23, false, 0, true, 0) == BedCue.None && !bed.Begun,
            "bedtime stays off through the New Year countdown");
        var chat = new Companion();
        Check(chat.Interpret("good night", start)?.Action == "goodnight" &&
            chat.Interpret("stop nagging me", start)?.Action == "skipBed" &&
            chat.Interpret("wake up", start)?.Action == "wake" &&
            chat.Interpret("wake me up at 9 am", start)?.Action == "reply" && chat.Reminders.Count == 1,
            "sleep, opt-out, wake and alarm commands stay distinct");
    }

    static void CheckSchedules()
    {
        var friday = new DateTimeOffset(2027, 1, 1, 16, 30, 0, TimeSpan.Zero);
        Reminder Parse(string command)
        {
            var c = new Companion();
            var result = ReminderSchedule.Handle(c, command, friday, "Neuron", TimeZoneInfo.Utc);
            if (c.Reminders.Count != 1) throw new Exception(command + " => " + result);
            return c.Reminders.Single();
        }
        Check(Parse("remind me tomorrow at 7:30 am to get coffee") ==
            new Reminder(friday.AddHours(15), "get coffee", Speaker: "Neuron", LocalMinute: 450),
            "English clock time, date and named reminder speaker");
        Check(Parse("remind me to stretch every weekday at 9 am") ==
            new Reminder(friday.AddDays(3).AddHours(-7.5), "stretch", "weekdays", Speaker: "Neuron", LocalMinute: 540),
            "workday reminders skip weekends");
        var weekly = Parse("remind me every Friday at 4 pm to check the report");
        Check(weekly.Due == friday.AddDays(7).AddMinutes(-30) && weekly.Repeat == "weekly" &&
            weekly.Next(friday.AddDays(28), TimeZoneInfo.Utc)?.Due == friday.AddDays(35).AddMinutes(-30),
            "weekly recurrence catches up without drift");
        Check(Parse("set a 15-minute timer").Due == friday.AddMinutes(15) &&
            Parse("set a timer for half an hour").Due == friday.AddMinutes(30) &&
            Parse("remind me in one hour and twenty minutes to read").Due == friday.AddMinutes(80) &&
            Parse("remind me to go in 1h30m").Due == friday.AddMinutes(90), "timers accept fractions, words and mixed units");
        Check(Parse("wake me up at quarter to seven tomorrow").Due == friday.AddHours(14.25) &&
            Parse("set an alarm for midnight").Due == friday.AddHours(7.5) &&
            Parse("remind me on January 4th at noon to pack").Due == friday.AddDays(3).AddHours(-4.5) &&
            Parse("remind me on 2027-02-03 at 19:00 to pack").Due.Month == 2,
            "spoken times, midnight, English and ISO dates");
        Check(Parse("set an alarm for tomorrow at 9 am").Text == "Wake up!" &&
            Parse("remind me to cook for 2 at 6 pm").Text == "cook for 2", "alarm defaults and numbers inside tasks");
        Check(Parse("remind me every morning to stretch") is { Repeat: "daily", LocalMinute: 480, Text: "stretch" } &&
            Parse("remind me each afternoon to hydrate").LocalMinute == 900 &&
            Parse("remind me tomorrow evening at 7 to read").LocalMinute == 1140 &&
            Parse("remind me on Monday to pay rent").LocalMinute == 540,
            "parts of day and date-only reminders use English scheduling defaults");
        Check(Parse("remind me at 5 to leave").Due == friday.AddMinutes(30) &&
            Parse("wake me up at 5").Due == friday.AddHours(12.5) &&
            Parse("remind me at 5 am to pack").Due == friday.AddHours(12.5) &&
            Parse("remind me every 2 seconds").IntervalSeconds == 10,
            "ambiguous hours, explicit am, wake alarms and minimum repeat interval");
        var focus = new Companion();
        focus.Interpret("focus for 90 seconds", friday);
        Check(focus.TakeDue(friday.AddSeconds(90)).Count() == 1 && focus.FocusPrompt == "work" &&
            focus.LastFocusSeconds == 90, "completed focus remembers the round length");
        focus.Interpret("take a break", friday.AddSeconds(91));
        Check(focus.FocusPrompt == "" && focus.BreakUntil == friday.AddSeconds(391) &&
            focus.Interpret("time left", friday.AddSeconds(151))?.Argument.Contains("4 min") == true &&
            !focus.Silent(friday.AddSeconds(151)), "five-minute breaks are separate from quiet time");
        Check(focus.TakeDue(friday.AddSeconds(391)).Count() == 1 && focus.FocusPrompt == "break" &&
            focus.Journal.Balances["You"] == 1, "break ends without awarding a second prize");
        focus.Interpret("another round", friday.AddSeconds(400));
        Check(focus.FocusUntil == friday.AddSeconds(490) && focus.FocusPrompt == "" &&
            focus.BreakUntil == null, "another round restores the previous focus duration");
        var monthEnd = new Companion();
        ReminderSchedule.Handle(monthEnd, "remind me in one month to renew", friday.AddDays(30), "", TimeZoneInfo.Utc);
        Check(monthEnd.Reminders.Single().Due == friday.AddDays(58), "calendar month clamps to February's last day");
        var interval = Parse("remind me to stretch every 20 minutes");
        Check(interval.IntervalSeconds == 1200 && interval.Next(friday.AddDays(500), TimeZoneInfo.Utc)?.Due ==
            friday.AddDays(500).AddMinutes(20), "fixed intervals skip long absences in one step");
        var state = new Companion();
        string? Send(string line) => ReminderSchedule.Handle(state, line, friday, "Eviling", TimeZoneInfo.Utc);
        Check(Send("remind me to feed the cat")?.StartsWith("When") == true &&
            Send("tomorrow at 9 am")?.StartsWith("Scheduled") == true && state.Reminders.Single().Text == "feed the cat",
            "missing time can be supplied in a follow-up");
        Send("remind me today to call James");
        Send("at 8 pm");
        Check(state.Reminders.First().Text == "call James" && state.Reminders.First().Due == friday.AddHours(3.5),
            "follow-up keeps the previously supplied date");
        Check(Send("cancel reminder")?.StartsWith("Which") == true && state.Reminders.Count == 2 &&
            Send("cancel reminder about the cat")?.Contains("cat") == true && state.Reminders.Count == 1,
            "ambiguous cancellation preserves the list until clarified");
        Send("cancel all reminders");
        foreach (var line in new[] { "don't remind me tomorrow at 8", "remind me today at 2 pm to leave",
            "remind me to go at 25:00", "remind me in zero seconds", "remind me at 14:88", "remind me on February 30 at 5 pm" })
            Send(line);
        Check(state.Reminders.Count == 0, "invalid dates, past times, zero durations and negations stay unscheduled");
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var before = new Reminder(new DateTimeOffset(2027, 3, 13, 2, 30, 0, TimeSpan.FromHours(-5)), "stretch", "daily", LocalMinute: 150);
        var spring = before.Next(before.Due, eastern)!;
        Check(spring.Due.Hour == 3 && spring.Next(spring.Due, eastern)!.Due is { Hour: 2, Minute: 30 },
            "spring gap reschedules the missing local time without permanent drift");
        var fall = ReminderSchedule.LocalTime(new DateTime(2027, 11, 7), 90, eastern);
        Check(fall.Offset == TimeSpan.FromHours(-4) &&
            new Reminder(fall, "test", "daily").Next(fall, eastern)!.Due.Day == 8, "fall clock repeats only ring once");
        state.AddReminder(interval);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
        try
        {
            state.Save(path);
            state = Companion.Load(path);
            Check(state.Reminders.Single() == interval && !state.TakeDue(friday.AddDays(2)).Any() &&
                state.Reminders.Single().Due == friday.AddDays(2).AddMinutes(20), "restart skips stale repeating alarms without losing the schedule");
            var due = state.Reminders.Single().Due;
            Check(state.TakeDue(due).Single().Contains("stretch") && state.Interpret("snooze for five minutes", due)?.Argument.StartsWith("Scheduled") == true &&
                state.Reminders[0].Due == due.AddMinutes(5) && state.Reminders[0].Repeat == "" &&
                state.Reminders[1].Due == due.AddMinutes(20), "snooze creates one extra alarm without shifting the recurring series");
            Check(state.TakeDue(due.AddMinutes(5)).Count() == 1 &&
                !state.TakeDue(due.AddMinutes(20), idleMs: 660000).Any() && state.Reminders.Count == 1,
                "unattended interval alarms advance without a notification backlog");
        }
        finally { File.Delete(path); }
    }

    private sealed class Fixture : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string path = request.RequestUri!.AbsolutePath;
            long? declaredLength = request.Content?.Headers.ContentLength;
            string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (path.EndsWith("/voices"))
            {
                Check(request.RequestUri.IsLoopback && request.Method == HttpMethod.Get, "voice availability checks only localhost");
                return new() { Content = new StringContent("[{\"name\":\"evil\"},\"neuro\",{\"id\":\"evil\"}]") };
            }
            if (path.EndsWith("/speech"))
            {
                Check(request.RequestUri.IsLoopback && body.Contains("\"input\":\"hello\"") && body.Contains("gpt-sovits") == (request.RequestUri.Port == 18600), "local voice request " + request.RequestUri.Port);
                Check(declaredLength == Encoding.UTF8.GetByteCount(body), "local voice JSON declares a Content-Length for Python server");
                var data = new byte[44];
                "RIFF"u8.CopyTo(data); "WAVE"u8.CopyTo(data.AsSpan(8));
                return new() { Content = new ByteArrayContent(data) };
            }
            if (path == "/inference")
            {
                Check(request.RequestUri.IsLoopback && body.Contains("a.wav") && body.Contains("en"), "local transcription request");
                return new() { Content = new StringContent("hello") };
            }
            if (path.EndsWith("/models")) return new() { Content = new StringContent("{\"data\":[{\"id\":\"test\"}]}") };
            bool claude = path.EndsWith("/messages");
            Check(claude ? request.Headers.Contains("x-api-key") && body.Contains("\"system\":\"pet\"") :
                request.Headers.Authorization?.Scheme == "Bearer" && body.Contains("\"role\":\"system\""), "provider request " + path);
            return new() { Content = new StringContent(claude ? "{\"content\":[{\"type\":\"text\",\"text\":\"ok\"}]}" :
                "{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}") };
        }
    }

    private sealed class DownloadFixture(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(reply(request));
        }
    }

    private static async Task TestDownloads(string dir)
    {
        byte[] data = Encoding.ASCII.GetBytes("0123456789");
        string path = Path.Combine(dir, "download.partial");
        var part = new Addon.Part("TEST", "data.bin", data.Length,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)), "https://components.example/data");
        var progress = new Progress<string>();
        HttpResponseMessage Partial(int from, int to, long length)
        {
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.PartialContent)
                { Content = new ByteArrayContent(data[from..(to + 1)]) };
            response.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, to, length);
            return response;
        }
        await File.WriteAllBytesAsync(path, data[..4]);
        using (var client = new HttpClient(new DownloadFixture(request =>
        {
            Check(request.Headers.Range?.ToString() == "bytes=4-", "resumed download sends an exact Range request");
            return Partial(4, 9, 10);
        })))
            await Addon.Download(part, path, progress, default, client);
        Check((await File.ReadAllBytesAsync(path)).SequenceEqual(data), "resumed component matches original bytes");

        await File.WriteAllBytesAsync(path, data[..3]);
        using (var client = new HttpClient(new DownloadFixture(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new ByteArrayContent(data) })))
            await Addon.Download(part, path, progress, default, client);
        Check((await File.ReadAllBytesAsync(path)).SequenceEqual(data), "server ignoring Range restarts safely without duplication");

        await File.WriteAllBytesAsync(path, data[..4]);
        using (var client = new HttpClient(new DownloadFixture(_ => Partial(3, 9, 10))))
        {
            bool rejected = false;
            try { await Addon.Download(part, path, progress, default, client); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && (await File.ReadAllBytesAsync(path)).SequenceEqual(data[..4]), "incorrect Content-Range does not alter a partial");
        }

        await File.WriteAllBytesAsync(path, data[..4]);
        using (var client = new HttpClient(new DownloadFixture(_ => Partial(4, 6, 10))))
        {
            bool interrupted = false;
            try { await Addon.Download(part, path, progress, default, client); }
            catch (IOException) { interrupted = true; }
            Check(interrupted && (await File.ReadAllBytesAsync(path)).SequenceEqual(data[..7]), "incomplete response retains received bytes");
        }
        using (var client = new HttpClient(new DownloadFixture(request =>
        {
            Check(request.Headers.Range?.ToString() == "bytes=7-", "next retry starts at the saved length");
            return Partial(7, 9, 10);
        })))
            await Addon.Download(part, path, progress, default, client);
        Check((await File.ReadAllBytesAsync(path)).SequenceEqual(data), "interrupted response completes on retry");
        using (var client = new HttpClient(new DownloadFixture(_ => throw new Exception("Unexpected network call"))))
            await Addon.Download(part, path, progress, default, client);
        Check(new FileInfo(path).Length == data.Length, "complete cached file needs no new download");
        Check(!Addon.ValidSources("https://one.example/a http://two.example/a") &&
            Addon.ShouldSwitch(100,301) && !Addon.ShouldSwitch(100,300), "mirror validation and strict threefold slowdown");
        const int large = 8_000_000;
        var mirrors = part with { Bytes = large, Url = "https://slow.example/data https://fast.example/data" };
        await using (var seed = File.OpenWrite(path)) seed.SetLength(large - 10);
        int probes = 0, transfers = 0;
        using (var client = new HttpClient(new DownloadFixture(request =>
        {
            var range = request.Headers.Range!.Ranges.Single();
            bool fast = request.RequestUri!.Host == "fast.example";
            if (range.To.HasValue)
            {
                Interlocked.Increment(ref probes);
                Check(range.From == large - 10 && range.To == large - 1, "speed sample requests only the remaining range");
                var sample = Partial(0,fast ? 9 : 0,10);
                sample.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(large - 10, large - (fast ? 1 : 10), large);
                return sample;
            }
            bool first = ++transfers == 1;
            Check(first ? fast && range.From == large-10 : !fast && range.From == large-6,
                first ? "fastest source selected despite manifest order" : "fallback continues from last confirmed byte");
            var result = first ? Partial(0,3,10) : Partial(4,9,10);
            result.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(range.From!.Value,
                first ? large-7 : large-1,large);
            return result;
        })))
            await Addon.Download(mirrors, path, progress, default, client);
        Check(probes == 2 && transfers == 2 && (await File.ReadAllBytesAsync(path))[^10..].SequenceEqual(data),
            "mirror probes never append data and failover preserves the prefix");
    }

    private static async Task TestComponents()
    {
        Check(Addon.All.SelectMany(a => a.Manifest()).Count(p => p.Digest.Length == 64 && p.Bytes > 0 && p.Url.Contains(" https://")) == 4, "optional component manifest");
        Check(Addon.Chat.LaunchInfo().Environment["OLLAMA_HOST"] == "127.0.0.1:11436" &&
            Addon.Voice.LaunchInfo().ArgumentList.Contains("--parent") && Addon.Ear.LaunchInfo().ArgumentList.Contains("127.0.0.1"), "local service launch options");
        string dir = Directory.CreateTempSubdirectory("pet-component-").FullName;
        try
        {
            await TestDownloads(dir);
            await TestKaraoke(dir);
            await TestConnectedSongs(dir);
            var progress = new Progress<string>();
            var component = new Addon("fixture", "fixture", "text.txt", ["TEST"], 0);
            async Task<Addon.Part> Make(string entry)
            {
                var file = Path.Combine(dir,"fixture.zip");
                await using var stream = new FileStream(file, FileMode.Create);
                using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, true))
                {
                    using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                    writer.Write("fixture");
                }
                stream.Position = 0;
                return new("TEST", "fixture.zip", stream.Length, Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(stream)), "");
            }
            var bad = await Make("fixture/../escaped.txt");
            async Task<bool> Rejected(Addon.Part part)
            {
                try { await component.Install([part], dir, dir, progress, default); return false; }
                catch (InvalidDataException) { return true; }
            }
            Check(await Rejected(bad), "installer rejects escaping paths");
            var good = await Make("fixture/text.txt");
            Check(await Rejected(good with { Digest = "wrong" }), "installer rejects bad checksum");
            await component.Install([good], dir, dir, progress, default);
            Check(File.ReadAllText(Path.Combine(dir,"fixture","text.txt")) == "fixture", "verified local component install");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static async Task TestProviders()
    {
        using var forecast = new HttpClient(new DownloadFixture(request =>
        {
            var uri = request.RequestUri!;
            Check(uri.Scheme == "https" && (uri.Host == "geocoding-api.open-meteo.com" ?
                uri.Query.Contains("name=New%20York&") : uri.Host == "api.open-meteo.com" && uri.Query.Contains("latitude=40.7&longitude=-74")),
                "opt-in weather uses encoded town and invariant coordinates");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(
                uri.Host.StartsWith("geo") ? """{"results":[{"name":"New York","latitude":40.7,"longitude":-74}]}""" :
                    """{"current":{"temperature_2m":9.5,"weather_code":61}}""") };
        }));
        var weather = await LocalWeather.Read("New York", forecast, default);
        Check(weather.Rain && weather.Scarf(14) && !weather.Scarf(8) && (weather with { Code = 85 }).Snow, "weather outfits include rain, cold and snow");
        using var http = new HttpClient(new Fixture());
        foreach (string name in new[] { "OpenAI", "Claude", "Custom HTTPS" })
        {
            var provider = new HostedChat(name, "https://models.example/v1", http);
            var ids = await provider.Models("fixture", default);
            var reply = await provider.Reply("fixture", ids.Single(), "pet", new[] { new ChatTurn("user", "hello") }, default);
            Check(reply == "ok", "offline protocol fixture " + name);
        }
        foreach (bool cpu in new[] { true, false })
        {
            var names = await SpeechServices.AvailableVoices(cpu, default, http);
            Check(names.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(new[] { "evil", "neuro" }),
                "character voice list is parsed without synthesizing audio");
            await SpeechServices.Speak("hello", "evil", cpu, default, http);
        }
        await SpeechServices.Transcribe(new byte[44], default, http);
    }

    private static void TestReplay(BitmapImage sprite)
    {
        var replay = new PetReplay();
        for (int i=0; i<4; i++) replay.Record(50*i, new[] { new PetReplay.Layer(sprite, new Rect(i*5, 0, 128, 128), i%2 == 1) });
        var path = replay.Save(Path.GetTempPath()).GetAwaiter().GetResult();
        try
        {
            using var input = File.OpenRead(path);
            var reader = new GifBitmapDecoder(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var frame = reader.Frames[0];
            Check(reader.Frames.Count == 4 && (ushort)((BitmapMetadata)frame.Metadata).GetQuery("/grctlext/Delay") == 5, "replay frame count and timing");
            var rgba = new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var pixels = new byte[rgba.PixelWidth * rgba.PixelHeight * 4];
            rgba.CopyPixels(pixels, rgba.PixelWidth * 4, 0);
            Check(pixels[3] == 0 && pixels.Count(x => x != 0) > 4000, "replay transparency and visible pet");
        }
        finally { File.Delete(path); }
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--verify-first-run-characters", var basePack, var upstream])
        {
            VerifyFirstRunCharacters(basePack, upstream);
            return;
        }
        if (args is ["--verify-optional", var baseline, var original])
        {
            VerifyOptionalCharacters(baseline, original);
            return;
        }
        if (args is ["--verify-character-pack", var characterZip])
        {
            VerifyCharacterPack(characterZip);
            return;
        }
        if (args is ["--menu-stress" or "--menu-hover"])
        {
            WithUiProfile(() => TestUi(null, menuStress: true));
            return;
        }
        if (args is ["--compositor", var jvm, var artRoot]) { CompareCompositor(jvm, artRoot); return; }
        if (args is ["--display-scale" or "--display-output" or "--display-free"])
        {
            WithUiProfile(() => TestUi(null, displayCheck: args[0]));
            return;
        }
        if (args is ["--reference-timing", var trace]) { CompareTiming(trace); return; }
        if (args is ["--make-marker", var marker]) { OutputProbe.CreateMarker(marker); return; }
        if (args is ["--make-acoustic-marker", var acousticFile]) { OutputProbe.CreateMarker(acousticFile, true); return; }
        if (args is ["--output-latency", var jdk]) { OutputProbe.Run(jdk); return; }
        if (args is ["--acoustic-latency", var vm, var inputId]) { OutputProbe.Run(vm, inputId); return; }
        if (args is ["--light-reference", var lightsDir]) { CompareLights(lightsDir); return; }
        if (args is ["--sync-desktop", var javaExe, var packRoot]) { CompareDesktop(javaExe, packRoot); return; }
        if (args is ["--media-latency" or "--staged-latency", var media])
        {
            MeasurePlayback(media, args[0] == "--staged-latency");
            return;
        }
        if (args is ["--visual-input", var input]) { SelectVisualSamples(input); return; }
        if (args is ["--visual-reference", var pictures]) { CompareVisualSamples(pictures); return; }
        if (args is ["--scene-reference", var scenes]) { CompareScenes(scenes); return; }
        if (args is ["--setup-test", var archive]) { SetupSmoke(archive); return; }
        CheckSpeechLayout();
        CheckDropReceipt();
        if (args.Contains("--captions-only")) return;
        if (args.Contains("--profile")) { ProfileDesktop(); return; }
        if (args.Contains("--gpu-probe"))
        {
            var load = GpuPerformance.Sample();
            Console.WriteLine(load is double value ? $"GPU counters available: {value:P1}" : "GPU counters unavailable");
            return;
        }
        var now = DateTimeOffset.UtcNow;
        TestComponents().GetAwaiter().GetResult();
        TestProviders().GetAwaiter().GetResult();
        TestChatConveniences().GetAwaiter().GetResult();
        TestHandsFree();
        TestServiceSettings().GetAwaiter().GetResult();
        TestDialogueModel().GetAwaiter().GetResult();
        TestHq2x();
        TestRhythm();
        CheckBedtime();
        CheckSchedules();
        CheckPersonalMemory();
        CheckVoiceDefaultMigration();
        var memory = new Companion();
        var journal = memory.Journal;
        journal.Steal("Neuron", now);
        Check(journal.Debt == 0, "only Evil charges for theft");
        journal.Steal("Eviling", now);
        journal.Settle(false, now.AddMinutes(7));
        Check(journal.Debt == 2 && journal.AskAfter == now.AddMinutes(32), "cookie interest and cooldown");
        Check(journal.Settle(true, now) == 2 && journal.Balances.Values.Sum() == 0 && journal.Debt == 0, "cookie debt settlement");
        Check(new PetSettings().CookiesEnabled && System.Text.Json.JsonSerializer.Deserialize<PetSettings>("{\"CookiesEnabled\":false}") is { CookiesEnabled: false, CookieBankEnabled: true },
            "ordinary cookie master defaults on and preserves bank preference");
        Check(new PetSettings().CookieBankEnabled && System.Text.Json.JsonSerializer.Deserialize<PetSettings>("{\"CookieBankEnabled\":false}") is { CookieBankEnabled: false, DiaryEnabled: true },
            "cookie bank defaults on independently of diary");
        var pausedBank = new Companion();
        pausedBank.Journal.Steal("Eviling", now);
        var savedBank = pausedBank.Journal.Balances.ToDictionary(x => x.Key, x => x.Value);
        var savedAsk = pausedBank.Journal.AskAfter;
        pausedBank.Journal.BankEnabled = false;
        pausedBank.Journal.Steal("Eviling", now.AddMinutes(1));
        pausedBank.Journal.Transfer("Neuron", "You");
        pausedBank.Journal.ReturnCookie("Eviling", "Eviling");
        pausedBank.Journal.ReclaimDebt();
        pausedBank.Journal.Earn();
        pausedBank.Journal.Settle(false, now);
        pausedBank.Journal.Settle(true, now);
        Check(pausedBank.Journal.Balances.SequenceEqual(savedBank) && pausedBank.Journal.Debt == 1 &&
            pausedBank.Journal.AskAfter == savedAsk, "paused bank preserves balances debt and interest schedule");
        Check(pausedBank.Journal.Days.Single().Value["Thefts"] == 2, "bank pause does not stop diary recording");
        pausedBank.Interpret("focus for 1 minute", now);
        pausedBank.TakeDue(now.AddMinutes(1)).ToList();
        Check(pausedBank.Journal.Balances.SequenceEqual(savedBank) && pausedBank.FocusPrompt == "work", "bank pause leaves focus completion but freezes ledger reward");
        pausedBank.Journal.BankEnabled = true;
        Check(pausedBank.Journal.Settle(true, now) == 1 && pausedBank.Journal.Debt == 0, "reenabled bank resumes from preserved debt");
        Check(!System.Text.Json.JsonSerializer.Serialize(pausedBank.Journal).Contains("BankEnabled"), "bank setting is stored separately from ledger");
        journal.Played("Test A"); journal.Played("Test B"); journal.Played("Test B");
        var today = DateOnly.FromDateTime(DateTime.Today);
        Check(journal.Greeting(today, today.ToString("MM-dd"))!.Contains("birthday") && journal.Greeting(today, "") == null, "daily greetings deduplicated");
        PetCommand? Say(string message) => memory.Interpret(message, now);
        Say("Call me Arif!");
        Check(memory.Address("Hello, human! Our human is here.") == "Hello, Arif! Arif is here.", "nickname in scripted speech");
        Check(memory.Address("Thanks human. The human is here. The human brain.") == "Thanks Arif. Arif is here. The human brain.", "custom names preserve ordinary adjectives");
        Check(Say("play hide and seek")?.Action == "hide" && Say("give RAM")?.Action == "ram" &&
            Say("banana rum")?.Action == "rum" && Say("birthday cake")?.Action == "cake" && Say("countdown")?.Action == "countdown",
            "English game, snack and celebration commands");
        var quotes = new QuoteBook();
        var lines = "# skip\nEvil: One\nNeuro: Two\nBoth\nBoth";
        Check(new[] { quotes.Pick(lines, "Eviling Classic"), quotes.Pick(lines, "Eviling") }.ToHashSet().SetEquals(new[] {"One","Both"})
            && quotes.Pick(lines, "Neuron") == "Two" && quotes.Pick(lines, "Tuteling") == null, "speaker-scoped quotes avoid repeats");
        Check(PetEvents.Birthday("2/29") == "02-29" && PetEvents.Birthday("2025-02-29") == null &&
            PetEvents.Age("2000-02-29",2028) == 28 && PetEvents.IsBirthday("2000-02-29",new DateOnly(2028,2,29)), "birthday with optional year");
        var midnight = new DateTime(2027,1,1);
        Check(PetEvents.NewYear(midnight.AddSeconds(-65), 0) == midnight && PetEvents.NewYear(midnight.AddSeconds(55),2026) == midnight &&
            PetEvents.NewYear(midnight,2027) == null && PetEvents.NewYear(midnight.AddMinutes(-2),0) == null, "countdown window, late start and annual deduplication");
        Check(PetEvents.NewYear(midnight.AddHours(18), 2026) == midnight &&
            PetEvents.NewYear(midnight.AddDays(1), 2026) == null, "late celebration only on January first");
        Check(PetEvents.NewYearNotice(midnight.AddHours(-3), 0, 0, 125000, 1000) == "eve.soon" &&
            PetEvents.NewYearNotice(midnight.AddHours(-3), 2026, 0, 125000, 1000) == null &&
            PetEvents.NewYearNotice(midnight.AddMinutes(-9), 2026, 0, 125000, 1000) == "eve.near" &&
            PetEvents.NewYearNotice(midnight.AddMinutes(-9), 2026, 0, 125000, 190000) == null,
            "evening and ten-minute notices respect idle state and repeat suppression");
        Check(PetEvents.CountsDown(10,0,2) && !PetEvents.CountsDown(10,1,2) && PetEvents.CountsDown(9,1,2) &&
            PetEvents.CountsDown(9,0,1) && PetEvents.CountsDown(3,0,2) && PetEvents.CountsDown(3,1,2),
            "alternate countdown speakers and join for the last three numbers");
        Check(MainWindow.Accepts(Treat.BananaRum,"Tuteling") && !MainWindow.Accepts(Treat.Ram,"Tuteling") &&
            MainWindow.Accepts(Treat.Ram,"Eviling Classic") && !MainWindow.Accepts(Treat.BananaRum,"Eviling"), "special snack preferences");
        var desktop = new Rect(-1200,0,1200,700);
        var adjacent = new Rect(0, 0, 1920, 1040);
        Check(new PetSettings().SmoothRendering && System.Text.Json.JsonSerializer.Deserialize<PetSettings>("{\"SmoothRendering\":false}") is { SmoothRendering: false, PerformanceMode: false, ReplayEnabled: true },
            "smooth render preference defaults on independently of performance mode and replay");
        Check(MainWindow.RenderInterval(true, false, false) == 16 &&
            MainWindow.RenderInterval(false, false, false) == 40 &&
            MainWindow.RenderInterval(true, true, false) == 40 &&
            MainWindow.RenderInterval(false, true, true) == 500, "render timing honors smooth performance and lock in priority order");
        Check(new PetSettings().Multiscreen && System.Text.Json.JsonSerializer.Deserialize<PetSettings>("{\"Multiscreen\":false}") is { Multiscreen: false, StayOnMonitor: "" },
            "multiscreen preference defaults on independently of monitor pinning");
        Check(MainWindow.TravelArea(desktop, adjacent, null, false) == desktop &&
            MainWindow.TravelArea(desktop, adjacent, null, true) == adjacent &&
            MainWindow.TravelArea(desktop, desktop, adjacent, false) == adjacent,
            "cross-monitor travel respects per-pet stay and explicit pinning");
        Check(MainWindow.ClampTravelPoint(new Point(400, 900), desktop) == new Point(0, 700) &&
            MainWindow.ClampTravelPoint(new Point(-1500, -50), desktop) == new Point(-1200, 0),
            "cross-monitor drag clamping uses both edges of negative-coordinate monitor");
        Check(!MainWindow.CanTravel(desktop, adjacent, false) && MainWindow.CanTravel(desktop, desktop, false) &&
            MainWindow.CanTravel(desktop, adjacent, true), "summon and stage partners obey monitor travel preference");
        var hidden = HidingPlace.Choose([(42,new Rect(-1000,150,600,400))],desktop,1,[],new Random(2));
        Check(hidden != null && desktop.Contains(hidden.Visible) && hidden.Handle == 42 &&
            HidingPlace.Choose([(42,desktop)],desktop,1,[],new Random(2)) == null &&
            HidingPlace.Choose([(42,new Rect(-1000,150,600,400))],desktop,1,[desktop],new Random(2)) == null,
            "hide-and-seek avoids maximized, reserved and off-screen spots");
        Check(Say("sing it again") == new PetCommand("encore", "same") && Say("sing another song") == new PetCommand("encore") &&
            Say("sing Test A Again") == new PetCommand("requestSong", "Test A Again"), "distinguish same-song requests from encores and literal titles");
        Check(Say("karaoke")?.Action == "karaoke" && Say("karaoke Test A") == new PetCommand("karaoke", "Test A"),
            "karaoke chat opens the picker with optional unsent search terms");
        Check(Say("queue Test A") == new PetCommand("queueSong","Test A") && Say("sing it again")?.Action == "encore", "local song requests");
        Say("I like tea.");
        Say("I like Tea");
        Say("remind me to stretch in 5 minutes");
        Say("remind me in 30 seconds to check the oven");
        var sessions = new Companion();
        sessions.Interpret("focus for 4 minutes", now);
        sessions.TakeDue(now.AddSeconds(70)).ToList();
        sessions.TakeDue(now.AddSeconds(71)).ToList();
        sessions.Interpret("cancel focus", now.AddSeconds(136));
        Check(sessions.Journal.Days.Single().Value["Focus minutes"] == 2 && sessions.Journal.Balances["You"] == 0,
            "interrupted focus counts each completed minute once, without prize");
        Check(new PetSettings().DiaryEnabled && System.Text.Json.JsonSerializer.Deserialize<PetSettings>("{\"DiaryEnabled\":false}") is { DiaryEnabled: false, MilestoneCards: true },
            "diary recording defaults on and persists separately from milestone cards");
        var privateDiary = new Companion();
        privateDiary.Journal.Count("Pats");
        privateDiary.Interpret("focus for 4 minutes", now);
        privateDiary.SetDiaryRecording(false, now.AddMinutes(1));
        privateDiary.Journal.Count("Pats", 5);
        privateDiary.SetDiaryRecording(true, now.AddMinutes(3));
        privateDiary.TakeDue(now.AddMinutes(4)).ToList();
        Check(privateDiary.Journal.Days.Single().Value["Focus minutes"] == 2 &&
            privateDiary.Journal.Days.Single().Value["Pats"] == 1 &&
            privateDiary.Journal.Balances["You"] == 1, "paused diary preserves past entries and focus prize without backfilling minutes");
        privateDiary.SetDiaryRecording(false, now.AddMinutes(5));
        privateDiary.Journal.Steal("Eviling", now);
        privateDiary.Journal.Played("Test fixture");
        Check(privateDiary.Journal.Debt == 1 && privateDiary.Journal.Songs["Test fixture"] == 1 &&
            !privateDiary.Journal.Days.Single().Value.ContainsKey("Thefts") && !privateDiary.Journal.Days.Single().Value.ContainsKey("Songs"),
            "diary pause leaves independent cookie bank and song ranking active");
        var missedDay = new DateOnly(2027, 2, 6);
        privateDiary.Journal.FirstDay = missedDay.AddDays(-6);
        Check(privateDiary.Journal.Greeting(missedDay, "") == null &&
            privateDiary.Journal.Greeting(missedDay.AddDays(1), "02-07")?.Contains("birthday") == true,
            "diary pause suppresses automatic anniversaries, not birthday greetings");
        var savedDiary = System.Text.Json.JsonSerializer.Serialize(privateDiary);
        Check(!savedDiary.Contains("RecordingEnabled") && savedDiary.Contains("Focus minutes"), "diary preferences stay separate from intact historical entries");
        var events = new DialogueLibrary("", events: true);
        Check(events.Next("Eviling.ram.yum") != null && events.Next("Tuteling.hide.found") != null &&
            events.Next("Neuron.focus.cookie") != null, "embedded English events without external files");
        Say("focus for 1 minute");
        Say("quiet for 1 hour");
        Check(Say("cookie")?.Action == "cookie", "cookie request waits for eating");
        Check(Say("could you make it rain 75 cookies please?") == new PetCommand("pile", "75") &&
            Say("give me 999 cookies") == new PetCommand("pile", "200") && Say("I ate 75 cookies") == null &&
            Say("don't rain 20 cookies") == null && Say("0 cookies") == null, "numbered English cookie rain with cap and conversation exclusions");
        Check(Say("share your cookie")?.Action == "share" && Say("steal Neuro's cookie")?.Action == "rob" &&
            Companion.GroupAction("have a cookie")?.Action == "cookie", "English sharing, theft and group feeding requests");
        Check(memory.Reminders.Count == 2 && memory.Reminders[0].Text == "check the oven", "ordered reminders in both formats");
        Check(memory.Silent(now) && memory.FocusUntil == now.AddMinutes(1), "quiet and focus timers");
        Say("remind me in 0 minutes to test");
        Check(memory.Reminders.Count == 2 && memory.Cookies == 0, "invalid duration and an unexecuted cookie command do not change counters");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Check(memory.Save(path), "save");
            memory = Companion.Load(path);
            Check(memory.Journal.Favourites().First() == "Test B" && memory.Journal.Days[today]["Thefts"] == 2, "diary and favourite persistence");
            Check(memory.Recall() == "I call you Arif. You like tea.", "memory round trip and deduplication");
            Check(memory.TakeDue(now.AddSeconds(31)).Single().Contains("oven"), "overdue reminder after restart");
            Check(!memory.TakeDue(now.AddSeconds(31)).Any(), "no duplicate reminder");
            Check(memory.TakeDue(now.AddMinutes(1)).Single().Contains("break"), "focus ends");
            Check(!memory.TakeDue(now.AddMinutes(2)).Any() && memory.Journal.Balances["You"] == 1 &&
                memory.Journal.Days.Values.Sum(day => day.GetValueOrDefault("Focus minutes")) == 1,
                "persisted focus awards one cookie and stops counting at deadline");
            Check(memory.Silent(now.AddMinutes(2)), "independent quiet timer");
            Say("unmute");
            Say("cancel reminder 1");
            Say("forget me");
            Check(memory.Reminders.Count == 0 && memory.Recall() == "" && !memory.Silent(now), "cancel and forget");
        }
        finally { File.Delete(path); }
        Check(Say("dance together")?.Action == "groupDance" && Say("take a group photo")?.Action == "photo" &&
            Say("encore")?.Action == "encore" && Say("please explain dance") == null, "command routing");

        string root = Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet");
        using var songs = new SongPlayer();
        songs.LoadPlaylist(Path.Combine(root, "songs"));
        string playlist = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".m3u8");
        try
        {
            var expected = new[] { songs.Playlist[1], songs.Playlist[0], songs.Playlist[1] };
            songs.SaveQueue(playlist, expected);
            File.AppendAllText(playlist, "https://example.invalid/test.mp3\nmissing.mp3\n");
            Check(songs.ReadQueue(playlist).SequenceEqual(expected), "local playlist order, duplicates and ignored external entries");
        }
        finally { File.Delete(playlist); }
        var lrc = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".lrc");
        try
        {
            File.WriteAllText(lrc, "[offset:100]\n[00:01.20][00:03.20]Test A\n[00:02.2]Test B\n[00:04.00]\n");
            var captions = TimedCaptions.Load(lrc);
            var alternate = lrc[..^4] + " (Vocals).mp3";
            Check(TimedCaptions.Load(alternate).At(1.15) == "Test A" &&
                SongPlayer.Sidecar(alternate, ".lrc") == lrc, "local vocal version reuses sibling timing");
            var solo = new OccasionalSongs();
            var random = new Random(17);
            Check(!solo.Due(0, 1, false, true, random) && !solo.Due(65000, 1, false, false, random)
                && solo.Due(66000, 1, false, true, random) && !solo.Due(68000, 1, false, true, random)
                && !solo.Due(500000, 1, true, true, random) && !solo.Due(900000,0,false,true,random),
                "occasional singing delays, defers in quiet time and resets while playing");
            string[] tracks = ["Alpha.mp3","Beta.mp3"];
            Check(solo.Pick(tracks, ["Beta"], random) == 1 && solo.Pick(tracks, null, random) == 0 &&
                solo.Pick(tracks, ["Unknown"], random) == -1, "occasional songs honor favorites and avoid repeats");
            Check(captions.At(0) == "" && captions.At(1.15) == "Test A" && captions.At(2.2) == "Test B"
                && captions.At(3.2) == "Test A" && captions.At(4) == "", "local LRC offset, repeated timestamps and clearing");
        }
        finally { File.Delete(lrc); }
        Check(FrameSet.Load(Path.Combine(root, "img", "Tuteling"), "ride_e")?.Named("ride_e_a00_0")?.Get(false).Width == 112,
            "turtle riding pose for Evil");
        var resources = new PetResources(root);
        TestPetting(root, resources);
        TestLonely(root);
        TestActivityLevels(root);
        TestThrowCollisions(root);
        TestHeadRide(root);
        TestClones(root);
        TestTapResponses(root);
        TestRpsFormation(root);
        TestCursorChase(root);
        TestManualClimbs(root);
        TestHideRounds(root);
        TestCelebrations(root);
        TestDesktopControls(root);
        TestJavaRequests();
        Check(resources.IsHead("Eviling", "shime1", new Point(50, 50)) &&
            !resources.IsHead("Eviling", "shime1", new Point(50, 100)), "head and body");
        Check(resources.Recording("Neuron", "I got even smarter today. Probably.")?.EndsWith(".m4a") == true, "bundled recording");
        var dialogue = new DialogueLibrary(Path.Combine(root, "conf", "neuro_lines.txt"), Path.Combine(root, "conf", "neuro_translations.tsv"));
        Check(dialogue.Next("Eviling.idle")?.Any(char.IsAsciiLetter) == true &&
            dialogue.Next("Neuron.idle")?.Any(char.IsAsciiLetter) == true, "English dialogue");
        var responses = new OfflineResponses(Path.Combine(root, "source", "resources"));
        var evil = responses.Reply("Eviling", "Can you swim?");
        var neuro = responses.Reply("Neuron", "can you swim");
        Check(evil != null && neuro != null && evil != neuro && responses.Reply("Eviling", "was vedal at the concert") != null,
            "character-specific chat and English aliases");
        TestDesktopReactions(dialogue);
        TestOccasions(dialogue);
        Check(dialogue.WindowTopic("Example - Visual Studio") == "desktop.coding" &&
            dialogue.WindowTopic("Minecraft") == "desktop.minecraft" && dialogue.WindowTopic("") == null,
            "active-window topic matching on synthetic titles");
        Check(DialogueLibrary.DropTopic(["Evil-final.png"]) == "drop.us" && DialogueLibrary.DropTopic(["Final.zip"]) == "drop.zip" &&
            DialogueLibrary.DropTopic(["notes_v2.md"]) == "drop.final" && DialogueLibrary.DropTopic(["project.yaml"]) == "drop.code" &&
            DialogueLibrary.DropTopic(["sample.kra"]) == "drop.picture", "file drop classification prioritizes the pet and excludes archives from final drafts");
        Check(DialogueLibrary.DropTopic(new[] { "sample.PNG" }) == "drop.picture" &&
            DialogueLibrary.DropTopic(new[] { "test.cs" }) == "drop.code" && DialogueLibrary.DropTopic(new[] { "1", "2", "3", "4" }) == "drop.many",
            "filename-only drop classification");
        var script = dialogue.Script("Squabble").ToList();
        Check(script.Any(x => x.Speaker == "Neuron") && script.Any(x => x.Speaker == "Eviling") &&
            script.All(x => !x.Text.Contains('|')), "translated two-pet script");
        var life = new PetLife();
        var customLife = new PetLife();
        var behaviorSettings = new PetSettings { SulkWindowSeconds = 5, SulkThrows = 2, SulkSeconds = 15, LonelyMinutes = 2 };
        Check(customLife.Thrown(now, behaviorSettings) == "thrown" &&
            customLife.Thrown(now.AddSeconds(6), behaviorSettings) == "thrown" &&
            customLife.Thrown(now.AddSeconds(7), behaviorSettings) == "sulk" &&
            customLife.SulkUntil == now.AddSeconds(22), "configured throw window and sulk duration");
        for (int tick = 0; tick < 130; tick++) customLife.Tick(50, false, behaviorSettings.LonelySeconds);
        Check(customLife.BoredSeconds == 120, "custom boredom threshold");
        Check(new PetSettings().LifeEnabled && System.Text.Json.JsonSerializer.Deserialize<PetSettings>("{\"LifeEnabled\":false}") is { LifeEnabled: false, SpeechEnabled: true },
            "life master defaults on and persists independently of speech");
        var pausedLife = new PetLife();
        pausedLife.Touch(20);
        pausedLife.Tick(0, false, 60, false);
        Check(pausedLife.BoredSeconds == 0 && pausedLife.Mood == 80, "life off freezes passive mood and boredom");
        var noLife = new PetSettings { LifeEnabled = false, SulkThrows = 1 };
        Check(pausedLife.Thrown(now, noLife) == "thrown" && !pausedLife.Sulking(now) && pausedLife.Mood == 72,
            "life off preserves direct throw reaction without autonomous sulking");
        Check(pausedLife.Poke(now, 5, false) == "poke.angry" && !pausedLife.Sulking(now), "life off preserves direct poke reaction");
        Check(pausedLife.Pat(now.AddSeconds(3)) && pausedLife.Mood == 72, "life off preserves direct pat reward");
        pausedLife.Thrown(now.AddSeconds(10), new PetSettings { SulkThrows = 1 });
        pausedLife.ClearSulk();
        Check(!pausedLife.Sulking(now.AddSeconds(11)) && pausedLife.BoredSeconds == 0, "disabling life clears active sulk and boredom");
        pausedLife.Tick(50, false, 60);
        Check(pausedLife.BoredSeconds == 1, "life resumes passive tick when restored");
        Check(life.Thrown(now) == "thrown" && life.Thrown(now.AddSeconds(1)) == "thrown"
            && life.Thrown(now.AddSeconds(2)) == "sulk" && life.Sulking(now.AddSeconds(91)), "throw window and sulk timer");
        Check(life.Pat(now.AddSeconds(3)) && !life.Pat(now.AddSeconds(4)) && !life.Sulking(now.AddSeconds(73)), "petting cooldown and recovery");
        Check(!SocialReplies.ShouldQueue(0, 0) && SocialReplies.ShouldQueue(40, .39) &&
            !SocialReplies.ShouldQueue(40, .40) && SocialReplies.ShouldQueue(100, .99),
            "social reply probability is user-controlled");
        Check(SocialReplies.Category("Eviling", true, .5) == "interject.user" &&
            SocialReplies.Category("Neuron", false, .5) == "interject.self" &&
            SocialReplies.Category("Tuteling", true, .5) == "interject.tutel" &&
            SocialReplies.Category("Neuron", true, .1) == "interject", "context-specific authored reaction categories");
        Check(SocialReplies.Delay("Hi!", 4).TotalSeconds == 4 && SocialReplies.Delay(new string('a', 200), 4).TotalSeconds == 7,
            "social replies allow the first bubble time and cap the delay");
        var stageArea = new Rect(-1200, 0, 1200, 800);
        var singers = new[] { -650d, -500d };
        var seatA = StageSeating.Seat(stageArea, singers, Array.Empty<double>(), -1000, 1);
        var seatB = StageSeating.Seat(stageArea, singers, new[] { seatA!.Value }, -1000, 1);
        Check(seatA == -778 && seatB != seatA && seatB >= -1130 && seatB <= -70 &&
            StageSeating.Seat(new Rect(0, 0, 150, 600), new[] { 75d }, Array.Empty<double>(), 75, 1) == null,
            "concert seats are distinct, bounded, and outside the duet");
        Check(StageSeating.Performer(stageArea, -1198, 1) == -1080 &&
            StageSeating.Performer(stageArea, -1198, 1, -1080) == -840,
            "performer margin and duet separation on a left monitor");
        Check(StageSeating.Destination(stageArea, new Point(-540, 480), 1, 1, _ => true).Y == 480 &&
            StageSeating.Destination(stageArea, new Point(-540, 380), 1, 1, _ => true).Y == 800 &&
            StageSeating.Destination(stageArea, new Point(-540, 380), 1, 2, _ => false).Y == 800,
            "singers keep supported lower ledges and descend when the surface is unavailable");
        var raised = StageSeating.AudienceSpot(stageArea, singers, [], -930, 1, 400, p => p.X is >= -800 and <= -680);
        var below = StageSeating.AudienceSpot(stageArea, singers, [-778], -930, 1, 400, p => p.X is >= -800 and <= -680);
        Check(raised == new Point(-778, 400) && below is { Y: 800 } && below.Value.X != -778,
            "elevated listeners use supported ledges and fall back to distinct floor seats");
        Check(PetResources.SocialRole("Neuron Classic") == "Neuron" && PetResources.SocialRole("Eviling Classic") == "Eviling" &&
            PetResources.SocialRole("Weuron") == "Neuron" && PetResources.SocialRole("Tuteling") == null,
            "social roles support Classic and transformed sisters rather than unrelated pets");
        var address = PetAddress.Parse("Neuro-sama, could you follow me?");
        Check(address is { Target: "Neuron" } && address.Text == "could you follow me?" &&
            address.Pick(new[] { "Eviling", "Neuron Classic" }) == 1, "named pet selects its available Classic variant");
        Check(PetAddress.Parse("Evil Classic: dance")?.Pick(new[] { "Eviling", "Neuron" }) == -1 &&
            PetAddress.Parse("Neuro is cute") == null && PetAddress.Parse("hello, Evil") == null,
            "explicit variant and named-prefix matching never misroutes ordinary chat");
        Check(PetAddress.Parse("Everyone, sit")?.All == true && Companion.GroupAction("sit")?.Action == "sit" &&
            Companion.GroupAction("pay debt") == null && Companion.GroupAction("forget me") == null, "group actions are scoped and cannot duplicate shared changes");
        var spoken = new Companion();
        string? ActionOf(string line) => spoken.Interpret(line, now)?.Action;
        Check(ActionOf("Could you give me a hug?") == "hug" && ActionOf("dance, please!") == "dance" &&
            ActionOf("Please, talk to each other") == "banter" && ActionOf("would you make it rain cookies?") == "pile",
            "natural polite English commands route to native activities");
        Check(ActionOf("play rock, paper, scissors") == "chooseSign" &&
            ActionOf("show me the diary") == "diary" && ActionOf("no more singing") == "stop",
            "original-style English game, diary and song aliases");
        Check(ActionOf("don't dance") == null && ActionOf("do you like dancing") == null &&
            ActionOf("I watched you dance yesterday") == null, "negated and descriptive English does not start an activity");
        Check(spoken.Interpret("Could you sing Song Title Please?", now)?.Argument == "Song Title Please",
            "polite normalization preserves dynamic song titles");
        Check(PetAddress.Parse("Hey, Neruo can you sit down?") is { Target: "Neuron", Text: "can you sit down?" } &&
            PetAddress.Parse("Come here, Evli!") is { Target: "Eviling", Text: "Come here" } &&
            PetAddress.Parse("tutle, play!")?.Target == "Tuteling", "direct, trailing and misspelled addresses");
        Check(PetAddress.Parse("Where's Evil Classic?") is { Target: "Eviling Classic", Text: "what are you doing" } &&
            PetAddress.Parse("what are you two doing?")?.All == true &&
            PetAddress.Parse("Is Neuro sleeping?")?.Target == "Neuron", "questions resolve the correct individual or group");
        Check(new[] { "sing Hello, Evil", "remind me in 5 minutes to call, Neuro", "my friend is called Evil",
            "hey there, Evil", "your buddy Evil loves to dance", "Neuro likes pizza", "call me Evli", "evil@example.com" }
            .All(line => PetAddress.Parse(line) == null), "mentions and payloads do not reroute chat");
        Check(ActionOf("Would you mind dancing for me?") == "dance" &&
            ActionOf("Can I get a hug?") == "hug" && ActionOf("how about a nap") == "sleep" &&
            ActionOf("Take a seat, please") == "sit", "polite movement requests with varied phrasing");
        Check(ActionOf("you can talk again") == "reply" && ActionOf("I'm in a meeting") == "reply" && spoken.Silent(now) &&
            ActionOf("my meeting is over") == "reply" && !spoken.Silent(now), "meeting quiet mode starts and clears locally");
        Check(new[] { "I'm working out", "I'm working tomorrow", "don't follow me to work", "she is dancing", "why are you singing",
            "I was in a meeting", "I'm not busy", "I enjoy watching you dance sometimes, don't stop",
            "a quiet place", "what did you sing", "don't change back", "don't throw away my hat" }.All(s => ActionOf(s) == null) &&
            !spoken.Silent(now), "reports, negations and questions never start an unrelated activity");
        Check(ActionOf("make another copy") == "clone" && ActionOf("dismiss your clones") == "recall" &&
            ActionOf("turn into a witch") == "transform" && ActionOf("be yourself again") == "back", "clone and transformation requests");
        Check(PetAddress.Parse("Evil go and play with Neuro") is { Target: "Eviling", Text: var invitation } &&
            spoken.Interpret(invitation, now) == new PetCommand("play", "sister") &&
            Companion.GroupAction("go play with Vedal") == new PetCommand("play", "turtle"),
            "go and play preserves the invited partner");
        Check(Companion.GroupAction("say cheese!")?.Action == "photo" && ActionOf("could you snap a picture of us?") == "photo" &&
            ActionOf("save the last ten seconds as a GIF") == "gif" && ActionOf("don't save that as a GIF") == null &&
            ActionOf("I took a picture of us") == null, "group photo and replay requests preserve negations and reports");
        Check(ActionOf("play with Evil") == "play" && spoken.Interpret("play with the turtle", now)?.Argument == "turtle" &&
            ActionOf("go play") == "play" && ActionOf("gossip with your sister") == "banter" &&
            ActionOf("play for cookies") == "duel", "social play distinguishes invitations from wagers");
        Check(ActionOf("whatcha doing?") == "doing" && ActionOf("are you still sleeping?") == "doing" &&
            ActionOf("where are you?") == "doing" && ActionOf("what am I doing?") == "look", "pet activity stays independent of the local desktop question");
        Check(spoken.Interpret("would you put on your heart headband?", now) == new PetCommand("wear", "heart") &&
            spoken.Interpret("take your hat off", now) == new PetCommand("wear", "none") &&
            Companion.GroupAction("use automatic accessories") == new PetCommand("wear", "auto") &&
            Companion.GroupAction("pay debt") == null, "wardrobe commands stay within the accessory list");
        Check(spoken.Interpret("sing Dance For Me", now) == new PetCommand("requestSong", "Dance For Me") &&
            spoken.Interpret("queue Boogie Again", now) == new PetCommand("queueSong", "Boogie Again") &&
            ActionOf("sing me a song") == "sing", "title text stays verbatim in song requests");
        var diary = new PetJournal { FirstDay = new DateOnly(2026, 1, 1) };
        var diaryDay = new DateOnly(2026, 2, 19);
        diary.Days[diaryDay] = new() { ["Minutes"] = 65, ["Cookies"] = 2, ["Pats"] = 0 };
        Check(diary.DayNumber(diaryDay) == 50 && PetJournal.IsMilestone(50) && PetJournal.IsMilestone(1000) &&
            !PetJournal.IsMilestone(51) && diary.Greeting(diaryDay, "")!.Contains("50") &&
            diary.Greeting(diaryDay, "") == null, "extended diary milestones fire once");
        Check(diary.DayRows(diaryDay).SequenceEqual(new[] { ("Active time", "1h 5m"), ("Cookies", "2") }) &&
            diary.DayRows(diaryDay.AddDays(1)).Count == 0, "diary shows formatted counts only for selected day");
        Check(PetJournal.ActiveIdle(299999) && !PetJournal.ActiveIdle(300000) && !PetJournal.ActiveIdle(null), "diary excludes idle or unavailable input timing");
        var diaryMemory = new Companion { Journal = diary };
        var diaryNow = new DateTimeOffset(2026, 2, 19, 12, 0, 0, TimeSpan.Zero);
        Check(diaryMemory.Interpret("how long have we been together", diaryNow)?.Argument.Contains("day 50") == true &&
            diaryMemory.Interpret("we met on 2026-02-20", diaryNow)?.Argument.Contains("no later") == true &&
            diary.FirstDay == new DateOnly(2026, 1, 1), "days-together command rejects future date");
        Check(diaryMemory.Interpret("we met on 2026-02-01", diaryNow)?.Argument.Contains("day 19") == true &&
            diary.FirstDay == new DateOnly(2026, 2, 1), "explicit meeting-date command updates diary");

        var quietNames = QuietRules.Names("blender.exe, OBS64; BlEnder; C:\\private\\app.exe; *.exe");
        Check(quietNames.Length == 2 && QuietRules.Matches("BLENDER.EXE", quietNames) &&
            QuietRules.Matches("obs64", quietNames) && !QuietRules.Matches("blender-helper", quietNames) &&
            !QuietRules.Matches(@"C:\private\app.exe", quietNames), "foreground quiet names match exact basenames only");
        Check(!QuietRules.CpuBusy(.84, 85, false) && QuietRules.CpuBusy(.85, 85, false) &&
            QuietRules.CpuBusy(.79, 85, true) && !QuietRules.CpuBusy(.76, 85, true), "CPU quiet threshold has release hysteresis");
        var ports = QuietRules.ServicePorts("8188, 0, 8188; 65536 -1 server 11434");
        Check(ports.SequenceEqual(new[] { 8188, 11434 }) && QuietRules.ActiveService(ports,
            [new(System.Net.IPAddress.Loopback, 8188)]) == 8188 &&
            QuietRules.ActiveService(ports, [new(System.Net.IPAddress.IPv6Any, 11434)]) == 11434 &&
            QuietRules.ActiveService(ports, [new(System.Net.IPAddress.Loopback, 2222)]) == null &&
            QuietRules.ActiveService(ports, [new(System.Net.IPAddress.Parse("192.0.2.25"), 8188)]) == null,
            "local quiet rules match only configured ports on loopback or wildcard listeners");
        var profileTest = new PetSettings { SharedFacts = "Sparrows like seeds.\nMy cactus is green." };
        profileTest.Personas["Eviling"] = new("Act like a detective.", "Any leads? => A clue!\nBad line");
        var classic = profileTest.Persona("Eviling Classic");
        Check(classic.Answer("ANY leads!") == "A clue!" && profileTest.Persona("Neuron").Answer("Any leads?") == null,
            "custom offline examples respect speaker variants");
        var modelPrompt = classic.Prompt("Eviling", "generic", profileTest.SharedFacts, "Where are the sparrows?");
        Check(modelPrompt.Contains("detective") && modelPrompt.Contains("A clue!") && modelPrompt.Contains("seeds") &&
            !modelPrompt.Contains("cactus") && !modelPrompt.Contains("Bad line"), "local personality selects examples and relevant facts");
        var quietFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            profileTest.Save(quietFile);
            Check(PetSettings.Load(quietFile).Persona("Eviling").Answer("Any leads?") == "A clue!", "individual chat profiles persist");
            var defaults = new PetSettings();
            Check(!defaults.AutoGpuQuiet && defaults.QuietRunningApplications == "", "GPU and background process rules are opt-in");
            var loads = new[] { ("pid_1_luid_a_phys_0_eng_0_engtype_3D", 35d),
                ("pid_2_luid_a_phys_0_eng_0_engtype_3D#1", 40d),
                ("pid_1_luid_a_phys_0_eng_1_engtype_Copy", 50d),
                ("pid_1_luid_b_phys_0_eng_0_engtype_3D", 60d),
                ("invalid", 99d), ("pid_2_luid_b_phys_0_eng_0_engtype_3D", double.NaN) };
            Check(GpuLoad.Peak(loads) == .75, "GPU load groups processes by physical engine and adapter");
            Check(GpuLoad.Peak(new[] { ("invalid", 99d) }) == null &&
                GpuLoad.Peak(new[] { ("pid_1_luid_a_phys_0_eng_0", 200d) }) == 1, "GPU missing and saturated counters are safe");
            new PetSettings { QuietCpuPercent = 75, QuietApplications = "blender, obs64",
                AutoQuiet = true, QuietFullscreen = false, QuietServicePorts = "8188",
                AutoGpuQuiet = true, QuietGpuPercent = 95, QuietRunningApplications = "game" }.Save(quietFile);
            var restored = PetSettings.Load(quietFile);
            Check(restored.QuietCpuPercent == 75 && restored.QuietApplications == "blender, obs64", "quiet rules persist in local settings");
            Check(restored.AutoQuiet && restored.QuietFullscreen == false && restored.QuietServicePorts == "8188",
                "separate fullscreen, processor and local service preferences persist");
            Check(restored.AutoGpuQuiet && restored.QuietGpuPercent == 95 && restored.QuietRunningApplications == "game", "GPU and background process rules persist");
        }
        finally { File.Delete(quietFile); }
        var geometry = new WindowGeometryCache();
        int scans = 0;
        IReadOnlyList<Rect> ScanFake() { scans++; return new[] { new Rect(-900, 100, 200, 100) }; }
        var snapshot = geometry.Get(1000, ScanFake);
        Check(ReferenceEquals(snapshot, geometry.Get(1400, ScanFake)) && scans == 1,
            "multiple pets share one recent immutable desktop geometry scan");
        Check(!ReferenceEquals(snapshot, geometry.Get(2000, ScanFake)) && scans == 2,
            "shared geometry refreshes when the snapshot expires");
        string artDir = Path.Combine(root, "img", "Eviling");
        string artFile = Directory.GetFiles(artDir, "*.png").First();
        var shared = ImagePair.Shared(artFile, null);
        Check(Enumerable.Range(0, 16).AsParallel().All(_ => ReferenceEquals(shared, ImagePair.Shared(artFile, null))) &&
            shared.Get(false).Source.IsFrozen, "same pet variants share one thread-safe frozen sprite");
        var actions1 = FrameSet.LoadActions(artDir, "Stand", "Walk");
        var actions2 = FrameSet.LoadActions(artDir, "Walk", "Stand");
        Check(actions1.Count > 0 && ReferenceEquals(actions1, actions2), "same character shares parsed action catalog across pets");
        TestTipsyMotion(root);
        string drunkPack = Path.Combine(Path.GetTempPath(), "evil-pet-drunk-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(drunkPack, "conf"));
            File.Copy(artFile, Path.Combine(drunkPack, "shime1.png"));
            File.WriteAllText(Path.Combine(drunkPack, "conf", "actions.xml"),
                "<Mascot><ActionList><Action Name=\"Stand\"><Animation><Pose Image=\"shime1.png\" Duration=\"5\" /></Animation></Action>" +
                "<Action Name=\"Drunk\"><Animation><Pose Image=\"shime1.png\" Duration=\"10\" /></Animation></Action></ActionList></Mascot>");
            var turtleWithClip = new Mascot(new Rect(0, 0, 640, 400), drunkPack) { ScanWindows = false };
            Check(turtleWithClip.Perform("Drunk") && turtleWithClip.Performing == "Drunk",
                "a pack-provided drunken pose is available to the mascot");
            turtleWithClip.Tick(.2);
            Check(turtleWithClip.Performing == "Drunk", "the drunken pose plays for its pack-defined duration");
            turtleWithClip.CancelPreloading();
        }
        finally { Directory.Delete(drunkPack, true); }
        var claims = SnackPursuit.Assign(new SnackPursuit.Candidate[]
        {
            new(0, 0, 250), new(1, 0, 40), new(0, 1, 60), new(1, 1, 300)
        });
        Check(claims.Count == 2 && claims.Any(c => c.Pet == 1 && c.Snack == 0) &&
            claims.Any(c => c.Pet == 0 && c.Snack == 1), "nearest pets claim distinct cookies regardless of roster order");
        Check(SnackPursuit.Assign(new SnackPursuit.Candidate[] { new(0, 0, 200, Owner: true), new(1, 0, 5) })
            .Single().Pet == 0, "stolen cookie claimant gets priority");
        Check(SnackPursuit.Assign(new SnackPursuit.Candidate[] { new(0, 0, 65, Previous: true), new(1, 0, 40) })
            .Single().Pet == 0, "prior cookie claim remains stable over small distance changes");
        Check(SnackPursuit.Assign(new SnackPursuit.Candidate[] { new(0, 0, 10, Turtle: true), new(1, 0, 200) })
            .Single().Pet == 1, "other pets get first chance before Tuteling");
        var flightArea = new Rect(-1000, 50, 1000, 700);
        double landing = SnackPursuit.LandingX(flightArea, new Point(-800, 200), new Vector(180, 0), 20);
        double bounce = SnackPursuit.LandingX(flightArea, new Point(-40, 200), new Vector(800, 0), 20);
        Check(landing > -650 && landing < -620 && bounce < -20 && bounce >= -980,
            "cookie pursuit predicts flight landing and side-wall bounce on secondary monitor");
        var aimArea = new Rect(-1100, -200, 1100, 850);
        var launch = new Point(-800, 470);
        var hands = new Point(-400, 510);
        var hit = SnackPursuit.Aim(launch, new Vector(640, -310), hands, aimArea, 1);
        Check(hit.HasValue && hit.Value.Velocity.X > 0 &&
            SnackPursuit.Aim(launch, new Vector(-640, -310), hands, aimArea, 1) == null &&
            SnackPursuit.Aim(launch, new Vector(50, 0), hands, aimArea, 1) == null,
            "flick assistance only aims at reachable pets in the throw direction");
        var pass = SnackPursuit.Pass(new Point(-800, 360), new Point(-320, 340), -80);
        double passTime = 480 / pass.X;
        Check(Math.Abs(360 + pass.Y * passTime + SnackPursuit.FlightGravity * passTime * passTime / 2 - 340) < .01,
            "shared cookie arc reaches a sister on a negative-coordinate monitor");
        var heap = new CookieHeap(new Rect(-1000, 50, 1000, 700), 1, new Random(89));
        Check(heap.Pour(-850, false) == 40 && heap.Pour(-850, false, 250) == 160 && heap.Count == 200, "cookie rain and 200 piece cap");
        heap.Advance(15);
        Check(!heap.Moving && heap.Pieces.Count == 200 && heap.Pieces.All(p => heap.Area.Contains(p.Center)) &&
            heap.Pieces.Select(p => p.Center).Distinct().Count() == 200, "stable staggered pile on a secondary display");
        var support = heap.Pieces.First(p => p.Center.Y >= 739 && !heap.Accessible(p));
        var previous = heap.Pieces.ToDictionary(p => p, p => p.Center);
        heap.Remove(support);
        heap.Advance(3);
        Check(!heap.Moving && heap.Pieces.Count == 199 && heap.Pieces.Any(p => p.Center.Y > previous[p].Y), "removing a support collapses cookies above it");
        var highest = heap.Pieces.MinBy(p => p.Center.Y)!;
        Check(heap.Land(highest.Center, new Vector(0, -50), 2, 45) == CookieHeap.Impact.Miss &&
            heap.Land(new Point(highest.Center.X, 739), new Vector(310, 40), 2, 45) == CookieHeap.Impact.Bounce &&
            heap.Count == 199, "side impacts bounce and upward flight bypasses the pile");
        Check(heap.Land(highest.Center, new Vector(0, 100), 2, 45) == CookieHeap.Impact.Joined &&
            heap.Count == 200 && heap.Pieces.Last().Bites == 2 && !heap.DropAt(highest.Center),
            "partially eaten cookie lands on the pile without exceeding the cap");
        heap.Sweep();
        heap.Advance(3);
        Check(heap.Count == 0 && !heap.Moving, "cookie sweep empties the whole pile");
        var results = new HashSet<RpsResult>();
        for (int seed = 0; seed < 256; seed++)
        {
            var match = new RpsMatch(new Random(seed), true);
            while (!match.Finished && match.Round < 10)
            {
                match.Next(evilSecond: true);
                results.Add(match.Result);
                if (match.Result is RpsResult.Draw or RpsResult.Foul or RpsResult.Rematch)
                {
                    if (match.Finished || !match.Wager) throw new Exception("Void round settled or lost its wager.");
                }
            }
            if (!match.Finished || match.First == match.Second || !match.Wager ||
                (match.Result == RpsResult.FirstWins) != ((match.First + 1) % 3 == match.Second))
                throw new Exception("Invalid RPS settlement.");
        }
        Check(results.SetEquals(Enum.GetValues<RpsResult>()), "RPS draws, fouls, rematches, and decisive results preserve one wager");
        var refereeRounds = new HashSet<RpsResult>();
        for (int seed = 0; seed < 128; seed++)
        {
            var match = new RpsMatch(new Random(seed), true);
            match.Next(evilSecond: true);
            bool shouldShowWinner = match.Result is RpsResult.Rematch or RpsResult.FirstWins or RpsResult.SecondWins;
            if (match.FirstWonRound.HasValue != shouldShowWinner ||
                shouldShowWinner && match.FirstWonRound != ((match.First + 1) % 3 == match.Second))
                throw new Exception("Referee selected the wrong round winner.");
            refereeRounds.Add(match.Result);
        }
        Check(refereeRounds.SetEquals(Enum.GetValues<RpsResult>()), "referee displays a winner on rematches and nobody on draws or fouls");
        var userMatch = new RpsMatch(new Random(537), false);
        while (!userMatch.Finished && userMatch.Round < 10)
        {
            userMatch.Next(0, evilSecond: true);
            if (userMatch.First != 0 || userMatch.Late || userMatch.Wager)
                throw new Exception("User RPS changed choice or wager.");
        }
        Check(userMatch.Finished, "user RPS preserves selected sign and resolves");

        Check(!new PetSettings().SitOnUi && !LedgeDetector.EligibleTitle("My passwords") &&
            !LedgeDetector.EligibleTitle("Page - InPrivate") && LedgeDetector.EligibleTitle("Drawing"),
            "ledge sampling defaults off and skips sensitive title matches");
        TestLedgeTracking(root);
        var mock = new int[640 * 400];
        for (int y = 150; y < 285; y++) Array.Fill(mock, 0x909090, y * 640 + 170, 270);
        var ledges = LedgeDetector.Find(mock, 640, 400, []);
        Check(ledges.Count == 1 && ledges[0] == new Rect(170,150,270,135), "synthetic closed panel has climbable sides");
        Check(!LedgeDetector.Find(mock, 640, 400, [new Rect(180, 120, 80, 80)]).Any(r => r.Y == 150),
            "covered UI edge excluded");
        var walker = new Mascot(new Rect(0, 0, 640, 400), Path.Combine(root, "img", "Eviling Classic")) { ScanWindows = false };
        walker.SetLedges(ledges.ToList());
        Check(walker.JumpToLedge(), "manual jump to detected edge");
        for (int i = 0; i < 20; i++) walker.Tick(.04);
        Check(walker.CurrentOnGround && walker.Anchor == new Point(305,150), "lands on UI edge");
        walker.SetLedges([new Rect(170, 110, 270, 135)]);
        Check(walker.Anchor.Y == 110, "sitting pet follows a scrolling ledge");
        walker.SetLedges(null);
        walker.Tick(.05);
        Check(walker.Anchor.Y > 110 && !walker.CurrentOnGround, "disappearing ledge releases pet");
        var originalClips = FrameSet.LoadActions(Path.Combine(root, "img", "Eviling"), FrameMode.Original, "Walk", "Run");
        var smoothClips = FrameSet.LoadActions(Path.Combine(root, "img", "Eviling"), FrameMode.Smooth, "Walk", "Run");
        Check(originalClips.Count == 2 && smoothClips.Count == 2 && originalClips != smoothClips &&
            originalClips["Run"].Frames.Count < smoothClips["Run"].Frames.Count, "original and in-between frame catalogs stay separate");
        Check(FrameSet.LoadActions(Path.Combine(root, "img", "Eviling"), FrameMode.Original, "DanceAction").ContainsKey("DanceAction"),
            "original cadence retains newer companion clips");
        var mixed = FrameSet.LoadActions(Path.Combine(root, "img", "Eviling"), FrameMode.WalkingOnly, "Run", "Stand");
        Check(mixed["Run"].Frames.Count == smoothClips["Run"].Frames.Count && mixed["Stand"].Frames.Count == 5, "walking-only interpolation");
        var weights = BehaviorWeights.Load(Path.Combine(root, "img", "Eviling"));
        Check(BehaviorWeights.Factor("HugEvil", 100, 90, 0, true, false, false, false) == .05 &&
            BehaviorWeights.Factor("SitAndFaceMouse", 50, 75, 0, false, false, false, false) == 2 &&
            BehaviorWeights.Factor("Wink", 80, 50, 0, false, false, false, false) == 1.6,
            "sulking, affection and mood affect social choices");
        Check(BehaviorWeights.Factor("HugEvil", 100, 90, 100, true, false, false, false, false) == 1 &&
            BehaviorWeights.Factor("SitDown", 1, 20, 100, true, false, true, true, false) == 5 &&
            BehaviorWeights.Factor("JumpFromLeftWall", 100, 100, 100, false, true, false, false, false) == 0,
            "life off removes mood bias but preserves focus and ledge constraints");
        Check(BehaviorWeights.Factor("RunAlongWorkAreaFloor", 50, 50, 100, false, false, false, false) == 1.4 &&
            BehaviorWeights.Factor("JumpFromLeftWall", 50, 50, 100, false, true, false, false) == 0 &&
            BehaviorWeights.Factor("CrawlAlongIECeiling", 50, 50, 0, false, false, true, false) == 0 &&
            BehaviorWeights.Factor("SitDown", 50, 50, 0, false, false, true, true) == 5,
            "boredom, focused work and elevated edges change the behavior weights");
        Check(weights.Choose(null, ["SitDown","WalkAlongWorkAreaFloor"], new Random(7), action => action == "SitDown" ? 0 : .04)
            == "WalkAlongWorkAreaFloor", "fractional weighting keeps eligible rare moves");
        Check(!new PetSettings().AutoWindowThrows, "window movement requires explicit opt-in or a manual target");
        var playArea = new Rect(-1600,-200,1600,900);
        var otherWindow = new Rect(-1250,0,580,360);
        Check(!WindowToss.Fits(playArea, new Rect(-1500,100,720,560),1), "window needs clearance below it");
        foreach (bool run in new[] {true,false})
        foreach (bool leftSide in new[] {true,false})
        {
            var toss = new WindowToss(playArea, otherWindow, new Point(leftSide ? -1400 : -250, 700), 1, run);
            var route = Enumerable.Range(0, 801).Select(k => toss.At(k*.01)).ToArray();
            Check(route.All(f => playArea.Contains(new Rect(f.Window, otherWindow.Size)) && playArea.Contains(f.Feet))
                && route[0].Window == otherWindow.TopLeft && route[^1].Finished && toss.Right == leftSide,
                "window and pet stay on negative monitor during " + (run ? "running" : "walking") + " throw");
            Check(route.Select(f => f.Pose).Distinct().SequenceEqual(new[] {"jump","FallWithIe",run ? "RunWithIe" : "WalkWithIe","ThrowIe"}) &&
                route[^1].Window.X == (leftSide ? playArea.Right-otherWindow.Width : playArea.Left),
                "throw uses all four stages in order and ends inside desktop");
        }
        Check(weights.Choose("CrawlAlongWorkAreaFloor", new[] { "WalkAlongWorkAreaFloor", "LieDown" }, new Random(1))
            == "LieDown", "pack successor overrides default actions");
        var closet = new Wardrobe(root);
        Check(closet.PlacementFor("Eviling/tw_hug_hug01_001") == (103.27, 32.77, 2.36) &&
            closet.PlacementFor("Eviling/tw_hug_hug01_001#b") == (50.73, 20.95, -.07) &&
            closet.PlacementFor("Tuteling/shime5") == (62.27, 48.28, 2.27) &&
            closet.PlacementFor("Tuteling/tw_held_5_006") == (62.26, 48.56, 2.25),
            "release 2026.12.30-4 hug and held turtle coordinates");
        var frontHat = closet.Overlay("Eviling Classic", "hug01", "beanie", "none");
        var backHat = closet.Overlay("Eviling", "hug01", "none", "party");
        var bothHats = closet.Overlay("Eviling", "hug01", "beanie", "party");
        Check(frontHat != null && backHat != null && bothHats != null &&
            bothHats.Drawing.Bounds == Rect.Union(frontHat.Drawing.Bounds, backHat.Drawing.Bounds) &&
            backHat.Drawing.Bounds.Left < frontHat.Drawing.Bounds.Left &&
            closet.Umbrella("Eviling", "hug01") == null && closet.Umbrella("Tuteling", "shime1") == null,
            "independent accessories for both heads and no umbrella over a shared pose or turtle");
        Check(closet.Overlay("Eviling Classic", "shime1", "beanie") != null &&
            closet.Umbrella("Eviling Classic", "shime1") is { IsFrozen: true }, "Classic placement data and umbrella art");
        foreach (string item in Wardrobe.Choices.Skip(2))
        {
            var overlay = closet.Overlay("Eviling", "shime1", item);
            Check(overlay != null && overlay.Drawing.Bounds.Width > 10 && overlay.IsFrozen, "outfit " + item);
        }
        Check(closet.Overlay("Tuteling", "shime1", "scarf") == null &&
            closet.Overlay("Tuteling", "shime1", "beanie") != null, "turtle outfit rules");
        Check(Wardrobe.Automatic(new DateTime(2027, 2, 6), false) == "lunar" &&
            Wardrobe.Automatic(new DateTime(2027, 2, 6), true) == "nightcap", "calendar and sleep overrides");
        var stand = FrameSet.LoadActions(Path.Combine(root, "img", "Eviling"), "Stand")["Stand"];
        Check(stand.At(0).Name == "shime1" && stand.At(6.02).Name == "shime1w", "timed XML animation");
        foreach (var dir in Directory.EnumerateDirectories(Path.Combine(root, "img")))
        {
            if (NeuroPet.Core.Deployment.AssetPack.IsExcludedCharacter(Path.GetFileName(dir))) continue;
            var mascot = new Mascot(new Rect(0, 0, 1200, 800), dir);
            mascot.CancelPreloading();
            Check(mascot.CurrentFramePair()?.Get(false).Width > 0, Path.GetFileName(dir) + " visible");
            if (mascot.CharacterName.EndsWith(" Classic"))
            {
                mascot.ScanWindows = false;
                Check(mascot.CanClimb && mascot.Climb(false) && mascot.BorderPhase == "approach", mascot.CharacterName + " native climbing");
                mascot.Sit();
                Check(mascot.CurrentFramePair()?.Name == "shime11", mascot.CharacterName + " seated sprite");
            }
            if (mascot.CharacterName is "Neuron" or "Weuron" or "Eviling")
            {
                string idle = mascot.CharacterName switch { "Neuron" => "HeartHeartHeart", "Weuron" => "MagicTrick", _ => "FrickYou" };
                Check(!mascot.TryIdleCharacterMove(idle), mascot.CharacterName + " idle signature move is gated");
                mascot.AutoCharacterMoves = true;
                Check(mascot.TryIdleCharacterMove(idle) && mascot.Performing == idle + "Action", mascot.CharacterName + " idle signature move uses the real clip");
                Check(!mascot.TryIdleCharacterMove(idle), mascot.CharacterName + " signature move cooldown");
                mascot.AutoCharacterMoves = false;
                string trick = mascot.CharacterName switch { "Neuron" => "HeartHeartHeartAction", "Weuron" => "MagicTrickAction", _ => "LMAO" };
                Check(mascot.Perform(trick) && mascot.Performing == trick && mascot.CurrentFramePair() != null, trick + " animation");
            }
            if (mascot.CharacterName is "Neuron" or "Weuron" or "Tuteling")
            {
                Check(mascot.Transform() && mascot.IsChanging, mascot.CharacterName + " change sequence");
                for (int i=0; i<200; i++) mascot.Tick(.02);
                Check(!mascot.IsChanging && (mascot.CharacterName == "Tuteling" || mascot.Transform(true)), mascot.CharacterName + " arrival sequence");
            }
            if (mascot.CharacterName == "Tuteling")
            {
                mascot.ScanWindows = false;
                mascot.SetLedges(new List<Rect>());
                mascot.Anchor = new Point(140, 720);
                mascot.LaunchTurtle(1);
                Check(mascot.InTurtleFlight && mascot.CurrentFramePair()?.Name == "transform6d",
                    "turtle release uses the first flight pose");
                int contacts = 0;
                bool inAir = true, secondPose = false, thirdPose = false, contained = true;
                for (int tick = 0; tick < 360 && mascot.InTurtleFlight; tick++)
                {
                    mascot.Tick(.02);
                    var frame = mascot.CurrentFramePair()?.Name;
                    secondPose |= frame == "transform7";
                    thirdPose |= frame == "transform8";
                    contained &= mascot.WorkArea.Contains(mascot.Anchor);
                    if (mascot.CurrentOnGround && inAir) contacts++;
                    inAir = !mascot.CurrentOnGround;
                }
                Check(contacts == 2 && !mascot.InTurtleFlight && mascot.CurrentOnGround && secondPose && thirdPose && contained,
                    "turtle follows both flight arcs and lands within the monitor");
                mascot.Anchor = new Point(1000, 720);
                mascot.LaunchTurtle(-1);
                mascot.Tick(.02);
                Check(!mascot.CatchTurtle(new Point(1000, 800)), "no midair catch from the floor");
                for (int i = 0; i < 180 && !mascot.CurrentOnGround; i++) mascot.Tick(.02);
                Check(mascot.CatchTurtle(mascot.Anchor) && !mascot.InTurtleFlight, "a catch on landing prevents a second launch");
                mascot.LaunchTurtle(-1);
                mascot.Tick(.05);
                mascot.DragTo(new Point(275, 420));
                mascot.Tick(.08);
                Check(!mascot.InTurtleFlight && mascot.Anchor == new Point(275, 420),
                    "drag interrupts the whole throw including the second launch");
                foreach (char flag in new[] { 'n', 'e', 'x', 'u' })
                {
                    mascot.Judge(flag);
                    Check(mascot.IsJudging && mascot.CurrentFramePair()?.Name == $"rps_{flag}00",
                        $"referee flag {flag} starts with correct sprite");
                    for (int step = 0; step < 14; step++) mascot.Tick(.04);
                    Check(mascot.CurrentFramePair()?.Name.StartsWith($"rps_{flag}") == true, $"referee flag {flag} waves");
                }
            }
            if (mascot.CharacterName == "Eviling")
            {
                mascot.ScanWindows = false;
                Check(mascot.BeginToss(new Rect(320,80,440,300),1,true) && mascot.TossFrame?.Pose == "jump", "Eviling window toss starts with real XML artwork");
                var snapshots = new HashSet<string>();
                for (int i = 0; i < 600 && mascot.TossFrame != null; i++)
                {
                    if (mascot.CurrentFramePair() != null) snapshots.Add(mascot.TossFrame.Value.Pose);
                    mascot.Tick(.02);
                }
                Check(snapshots.Count == 4 && mascot.TossFrame == null && mascot.CurrentOnGround, "window toss settles into idle after release");
                mascot.BeginToss(new Rect(300,50,500,340),1,false);
                mascot.DragTo(new Point(160,800));
                Check(mascot.TossFrame == null, "drag cancels pending window movement");
                mascot.Recoil(1,true);
                bool airborne = false, sprawled = false;
                for(int i=0; i<230; i++)
                {
                    mascot.Tick(.02);
                    airborne |= mascot.Anchor.Y < 750;
                    sprawled |= mascot.CurrentOnGround && mascot.CurrentFramePair()?.Name == "hurt";
                }
                Check(airborne && sprawled && mascot.CurrentOnGround && mascot.Anchor.X > 500, "hurled pet flies, bounces and comes to rest");
                mascot.Anchor = new Point(200, 800);
                mascot.Meet(800, false, "ThrowTutel");
                mascot.Tick(.12);
                Check(mascot.Meeting && !mascot.ApproachingPartner && mascot.Anchor.X == 200,
                    "turtle approach starts with the XML standing delay");
                for (int i = 0; i < 50 && !mascot.ApproachingPartner; i++) mascot.Tick(.02);
                Check(mascot.ApproachingPartner && mascot.CurrentFramePair()?.Name.StartsWith("sprint") == true &&
                    mascot.Anchor.X > 200 && mascot.Anchor.X < 800, "Evil sprints toward the waiting turtle");
                double beforeTurn = mascot.Anchor.X;
                mascot.TrackPartner(75);
                mascot.Tick(.02);
                Check(mascot.Anchor.X < beforeTurn && !mascot.LookRight, "a running partner tracks a moving target without resetting its stride");
                mascot.Meet(800,false);
                mascot.Wink();
                mascot.EndMeeting();
                Check(!mascot.Meeting && mascot.Performing != null, "canceling an approach keeps a newer user action");
                Check(mascot.Listen(-400), "audience role available");
                mascot.Tick(.55);
                Check(mascot.ListeningPose(1, true)?.Name == "glow_i00" && mascot.ListeningPose(2.5, true)?.Name == "glow_w06", "light stick beat positions");
                mascot.StopListening();
                mascot.Eat(2, 2);
                Check(mascot.SnackBites == 2 && mascot.CurrentFramePair()?.Name.StartsWith("eat_k2x") == true, "catch a partially eaten cookie");
                var ram = mascot.Taste(false, false);
                mascot.Tick(.18);
                Check(ram.State == 1 && !ram.Finished && mascot.SnackBites == -1, "RAM bite progress is separate from cookie accounting");
                mascot.Sit();
                Check(mascot.Tasting == null && ram.State == 1, "interrupted RAM preserves the bitten side");
                var drink = mascot.Taste(true, false);
                mascot.Tick(.92);
                Check(!drink.Sipped && drink.State == 1, "uncorking precedes the first sip");
                mascot.Tick(.08);
                Check(drink.Sipped && drink.State == 2 && !drink.Finished, "bottle changes state at the sip frame");
                var half = mascot.Eat(1, 0);
                for (int i = 0; i < 200 && half.Bites == 0; i++) mascot.Tick(.02);
                Check(half.Bites == 1 && half.Split() && half.Bites == 2, "sharing advances the giver to the second half");
                for (int i = 0; i < 150 && half.Removed == 2; i++) mascot.Tick(.02);
                mascot.Sit();
                Check(half.Removed == 3 && mascot.Meal == null, "interrupted chewing preserves exactly the uneaten part");
                mascot.Eat(0, 0);
                var bites = new HashSet<int>();
                for (int i = 0; i < 300 && mascot.SnackBites >= 0; i++) { bites.Add(mascot.SnackBites); mascot.Tick(.04); }
                Check(bites.SetEquals(new[]{0,1,2,3,4}), "four bites, chewing and exit pose");
                Check(mascot.Carry() && mascot.CurrentFramePair()?.Name == "carry_i00", "carry intro");
                mascot.Tick(.45);
                Check(mascot.CurrentFramePair()?.Name.StartsWith("carry_a") == true, "carry loop");
                mascot.WorkArea = new Rect(-700, -120, 700, 480);
                mascot.Anchor = new Point(-350, 360);
                mascot.Anchor = new Point(-690, 360);
                mascot.TakeStage(0, 1);
                mascot.Tick(.05);
                Check(mascot.TakingStage && mascot.IsSinging && mascot.Anchor.X is > -690 and < -580 &&
                    mascot.StagePosition.X == -580, "performer walks in from the edge without teleporting");
                for (int i = 0; i < 80 && mascot.TakingStage; i++) mascot.Tick(.02);
                Check(mascot.IsSinging && !mascot.TakingStage && Math.Abs(mascot.Anchor.X + 580) < 1,
                    "singer reaches microphone before switching to performance poses");
                mascot.Anchor = new Point(-630, -50);
                mascot.TakeStage(0, 1, new Point(-580, 360));
                mascot.Tick(.1);
                Check(mascot.Anchor.Y is > -50 and < 360 && mascot.StagePosition.X > -580, "duet partner descends toward an unoccupied position");
                mascot.StopSinging();
                Check(!mascot.IsSinging && !mascot.TakingStage, "stop during stage entrance cancels the route");
                mascot.Anchor = new Point(-350, 360);
                mascot.ChaseCookie(new Point(-175, 180), 1);
                for (int i = 0; i < 120; i++) mascot.Tick(.02);
                Check(mascot.CookieChase is { Reached: false } && Math.Abs(mascot.Anchor.X + 175) < 48 &&
                    mascot.CurrentFramePair()?.Name.StartsWith("beg_h") == true, "chase and hop for a cookie held too high");
                mascot.CookieChase!.Target = new Point(mascot.Anchor.X, 300);
                for (int i = 0; i < 20; i++) mascot.Tick(.02);
                Check(!mascot.CookieChase.Reached, "briefly lowering a cookie lets the user keep it");
                for (int i = 0; i < 6 && !mascot.CookieChase.Reached; i++) mascot.Tick(.02);
                Check(mascot.CookieChase.Reached, "a low cookie stays within reach for the required time");
                mascot.Sit();
                mascot.StopCookieChase();
                Check(mascot.Performing != null, "ending a chase preserves a newer command");
                mascot.Anchor = new Point(-350, 360);
                var climb = new NeuroPet.Core.Actions.WindowClimbAction(new Dictionary<string, FrameSet?>(), mascot.Anchor, new Rect(-600, 0, 300, 220));
                var pathTaken = new HashSet<string>();
                for (int step=0; step<500 && climb.HasNext(.02); step++)
                {
                    pathTaken.Add(climb.Phase);
                    climb.Tick(.02, mascot, mascot);
                }
                Check(pathTaken.Contains("ceiling") && pathTaken.Contains("wall") && mascot.Anchor.Y == 0 && climb.Phase == "done", "window underside and side traversal");
                var win = new Rect(-600, 0, 300, 330);
                Check(WindowClimbAction.JumpBehavior(new Point(-650, 240), win, false) == null &&
                    WindowClimbAction.JumpBehavior(new Point(-450, 360), win, false) == null &&
                    WindowClimbAction.JumpBehavior(new Point(-300, 360), win, true) == null,
                    "window jumps respect height, floor and edge conditions");
                var emptyFrames = new Dictionary<string, FrameSet?>();
                foreach (var (from, entry) in new[] { (-650, "JumpOnIELeftWall"), (-200, "JumpOnIERightWall"), (-450, "JumpFromBottomOfIE") })
                {
                    mascot.Anchor = new Point(from, 360);
                    Check(WindowClimbAction.JumpBehavior(mascot.Anchor, win, true) == entry, entry + " eligible");
                    var route = new WindowClimbAction(emptyFrames, mascot.Anchor, win, entry, weights, new Random(3));
                    for (int i = 0; i < 36 && route.Phase == "jump"; i++) route.Tick(.02, mascot, mascot);
                    bool underWindow = entry == "JumpFromBottomOfIE";
                    Check(underWindow ? route.Phase == "grabCeiling" && mascot.Anchor.Y == win.Bottom && Math.Abs(mascot.Anchor.X - from) <= 37.5
                        : route.Phase == "grabWall" && mascot.Anchor.X == (from < win.Left ? win.Left : win.Right) &&
                            mascot.Anchor.Y >= win.Bottom - win.Height / 4 && mascot.Anchor.Y <= win.Bottom,
                        entry + " catches the correct surface");
                    int held = 0;
                    while (held < 410 && route.Phase.StartsWith("grab")) { route.Tick(.02, mascot, mascot); held++; }
                    Check(held is >= 200 and <= 401, entry + " holds for 100 to 200 XML ticks");
                    for (int i = 0; i < 1000 && route.HasNext(.02); i++) route.Tick(.02, mascot, mascot);
                    Check(route.Phase == "done" && mascot.Anchor.Y == win.Top && mascot.Anchor.X > win.Left && mascot.Anchor.X < win.Right,
                        entry + " finishes on window top");
                }
                foreach (bool onRight in new[] { false, true })
                {
                    mascot.Anchor = new Point(-350, 360);
                    var wallJump = new BorderAction(emptyFrames, onRight, false, mascot.Anchor, new Random(10));
                    Check(BorderAction.CanJump(mascot.Anchor, mascot.WorkArea, onRight) &&
                        !BorderAction.CanJump(new Point(-350, 240), mascot.WorkArea, onRight), "desktop wall jump height gate");
                    for (int i = 0; i < 36; i++) wallJump.Tick(.02, mascot, mascot);
                    Check(wallJump.Phase == "grabWall" && mascot.Anchor.X == (onRight ? 0 : -700) && mascot.Anchor.Y >= 240 &&
                        !BorderAction.CanJump(mascot.Anchor, mascot.WorkArea, onRight), "desktop wall caught without a repeat jump");
                }
                mascot.Anchor = new Point(-350, 360);
                foreach (bool traverse in new[] { false, true })
                {
                    var route = new Queue<string>(traverse
                        ? ["HoldOntoWall", "ClimbHalfwayAlongWall", "ClimbAlongWall", "HoldOntoCeiling", "ClimbAlongCeiling", "FallFromCeiling"]
                        : new[] { "FallFromWall" });
                    var auto = new BorderAction(emptyFrames, traverse, traverse ? "RunAndGrabBottomRightWall" : "GrabWorkAreaBottomLeftWall",
                        mascot.Anchor, new Random(73), ceiling =>
                        {
                            string chosen = route.Dequeue();
                            if (ceiling != chosen.Contains("Ceiling")) throw new InvalidOperationException(chosen);
                            return chosen;
                        });
                    for (int i = 0; i < 10000 && auto.HasNext(.02); i++)
                    {
                        auto.Tick(.02, mascot, mascot);
                        if (!mascot.WorkArea.Contains(mascot.Anchor)) throw new InvalidOperationException("Border overshoot");
                    }
                    Check(route.Count == 0 && auto.Phase == "fall" &&
                        Math.Abs(mascot.Anchor.Y - (traverse ? mascot.WorkArea.Top : mascot.WorkArea.Bottom - 64)) <= 1,
                        traverse ? "automatic wall pause, partial climb, ceiling hold, traversal and drop" : "automatic wall drop after initial grip");
                    mascot.Anchor = new Point(-350, 360);
                }
                Check(mascot.Climb(true), "climb available");
                var phases = new HashSet<string>();
                bool bounded = true;
                for (int i = 0; i < 15000; i++)
                {
                    mascot.Tick(0.02);
                    if (mascot.BorderPhase is string phase) phases.Add(phase);
                    bounded &= mascot.WorkArea.Contains(mascot.Anchor) && mascot.CurrentFramePair() != null;
                    if (mascot.BorderPhase == null && mascot.CurrentOnGround) break;
                }
                Check(bounded && mascot.CurrentOnGround && phases.Contains("wall") && phases.Contains("ceiling"),
                    "run, climb, traverse and land on a negative-coordinate monitor");
                mascot.Climb(false);
                mascot.DragTo(new Point(-400, 40));
                mascot.ReleaseDrag(-1200, -700);
                for (int i = 0; i < 100 && !mascot.CurrentOnGround; i++) mascot.Tick(0.04);
                Check(mascot.BorderPhase == null && mascot.CurrentOnGround && mascot.WorkArea.Contains(mascot.Anchor), "drag cancels climb and thrown pet lands");
                var errandGround = new ErrandGround();
                var errand = new NeuroPet.Core.Actions.ErrandAction(null, null, null, -300);
                var errandArea = mascot.WorkArea;
                mascot.WorkArea = errandGround.WorkArea;
                mascot.Anchor = new Point(-750, 160);
                var errandPhases = new HashSet<string>();
                for (int i = 0; i < 1000 && errand.HasNext(.02); i++)
                {
                    errandPhases.Add(errand.Phase);
                    errand.Tick(.02, mascot, errandGround);
                }
                Check(!errand.HasNext(.02) && errand.Falls == 1 && errandPhases.SetEquals(new[] { "run", "fall", "land" }) &&
                    Math.Abs(mascot.Anchor.X + 300) < 1 && errandGround.IsOnGround(mascot.Anchor),
                    "errand resumes after leaving a ledge and reaches the original goal");
                mascot.WorkArea = errandArea;
                mascot.Anchor = new Point(-600, errandArea.Bottom);
                mascot.ComeTo(new Point(-200, errandArea.Bottom - 100));
                Check(mascot.IsOnErrand && mascot.Anchor.X == -600, "summon runs toward goal instead of teleporting");
                for (int i = 0; i < 300 && mascot.IsOnErrand; i++) mascot.Tick(.02);
                Check(!mascot.IsOnErrand && Math.Abs(mascot.Anchor.X + 200) < 1, "summon reaches the goal and stops");
                mascot.ComeTo(new Point(-450, errandArea.Bottom));
                mascot.Pat();
                Check(!mascot.IsOnErrand, "another explicit action cancels the errand");
                mascot.Follow(true);
                mascot.FacePoint(new Point(-100, 360));
                for (int i = 0; i < 160; i++) mascot.Tick(0.04);
                Check(Math.Abs(mascot.Anchor.X + 100) <= 25, "follow cursor");
                mascot.Follow(false);
                mascot.Anchor = new Point(-600, errandArea.Bottom);
                mascot.AutoCharacterMoves = true;
                mascot.FacePoint(new Point(-250, 200));
                Check(mascot.ChaseCursor(), "idle mouse chase runs toward the cursor without permanent follow");
                for (int i = 0; i < 600 && mascot.ChasingCursor; i++) mascot.Tick(.02);
                Check(!mascot.ChasingCursor && Math.Abs(mascot.Anchor.X + 250) <= 200 && !mascot.IsFollowing,
                    "mouse chase stops within the XML gap without enabling permanent follow");
                mascot.Tick(.02); mascot.Tick(.02);
                Check(mascot.CurrentFramePair()?.Name == "shime26", "mouse chase ends in original looking pose");
                mascot.AutoCharacterMoves = false;
                mascot.Rps(2, true);
                Check(mascot.CurrentFramePair()?.Name == "bet_00", "cookie wager intro");
                for (int i = 0; i < 87; i++) mascot.Tick(0.04);
                Check(mascot.RpsRevealReady && mascot.CurrentFramePair()?.Name.StartsWith("rps_tp") == true, "cookie wager reveal");
                mascot.Pat();
                Check(mascot.CurrentFramePair()?.Name == "pat_s_00", "pat clip");
                mascot.Rps(1);
                Check(mascot.CurrentFramePair()?.Name == "rps_i00", "rps intro");
                mascot.Rps(0, late: true);
                for (int i = 0; i < 49; i++) mascot.Tick(.04);
                Check(!mascot.RpsRevealReady, "late RPS throw delays the reveal");
                for (int i = 0; i < 14; i++) mascot.Tick(.04);
                Check(mascot.RpsRevealReady && mascot.CurrentFramePair()?.Name.StartsWith("rps_tr") == true, "late throw reveals rock");
            }
        }
        string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        string dressed = PetPhoto.Save(root, folder, new[] { ("Eviling", 'a'), ("Neuron", 'b') }, closet, new[] { "santa", "beanie" });
        Check(new FileInfo(dressed).Length > 10000, "outfits in group photo");
        if (args.Contains("--preview")) File.Copy(dressed, Path.Combine(AppContext.BaseDirectory, "wardrobe-check.png"), true);
        File.Delete(dressed);
        var book = new PetJournal { FirstDay = new DateOnly(2026, 1, 1) };
        var sampleDate = book.FirstDay.AddDays(99);
        book.Days[sampleDate] = new() { ["Pats"] = 9, ["Cookies"] = 8, ["Thefts"] = 3, ["Minutes"] = 238,
            ["Focus minutes"] = 70, ["User wins"] = 5, ["Pet wins"] = 3, ["Chats"] = 25 };
        Check(book.Topic(sampleDate) == "focus" && book.Topic(sampleDate.AddDays(1)) == "quiet" &&
            book.CardRows(sampleDate).Count == 6 && book.CardRows(sampleDate)[1].Value == "1h 10m" &&
            book.CardRows(sampleDate).Last().Value == "5W   3L", "diary topic priority, six-row summary and combined game results");
        book.Days[sampleDate]["Focus minutes"] = 24;
        Check(book.Topic(sampleDate) == "steal" && PetJournal.Anniversary(book.DayNumber(sampleDate)) == "hundred",
            "diary focus threshold and milestone dialogue");
        var portrait = PetPhoto.Render(root, [("Neuron", 'a'), ("Eviling", 'b')]);
        foreach (bool milestone in new[] { false, true })
        {
            var cardImage = DiaryCard.Draw(book, sampleDate, "You worked so hard today! I kept you company and breathed very quietly. Not that I need to breathe!", "Neuron", portrait, milestone);
            var file = DiaryCard.Save(folder, sampleDate, cardImage, milestone);
            Check(cardImage.IsFrozen && cardImage.PixelWidth == 1128 && new FileInfo(file).Length > 10000,
                milestone ? "illustrated anniversary PNG" : "illustrated daily diary PNG");
            if (args.Contains("--preview")) File.Copy(file, Path.Combine(AppContext.BaseDirectory,
                milestone ? "anniversary-check.png" : "diary-check.png"), true);
            File.Delete(file);
        }
        string photo = PetPhoto.Save(root, folder, new[] { ("Eviling", 'a'), ("Neuron", 'b'), ("Tuteling", 'c') });
        try
        {
            using var stream = File.OpenRead(photo);
            var pixels = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            var raw = new byte[pixels.PixelHeight * pixels.PixelWidth * 4];
            pixels.CopyPixels(raw, pixels.PixelWidth * 4, 0);
            Check(raw[3] == 0 && raw.Count(b => b > 0) > 10000 && pixels.PixelWidth > 1500, "transparent group PNG");
        }
        finally { File.Delete(photo); Directory.Delete(folder); }
        TestReplay(stand.Frames[0].Get(false).Source);
        TestReplayMark();
        var popup = new Rect(200, 50, 100, 180);
        Check(MenuAim.HeadsFor(new Point(100, 80), new Point(150, 165), popup) &&
            MenuAim.HeadsFor(new Point(400, 210), new Point(335, 125), popup),
            "diagonal travel keeps left and right submenus reachable");
        Check(!MenuAim.HeadsFor(new Point(100, 80), new Point(96, 81), popup) &&
            !MenuAim.HeadsFor(new Point(100, 80), new Point(100, 84), popup) &&
            !MenuAim.HeadsFor(new Point(100, 80), new Point(101, 150), popup) &&
            !MenuAim.HeadsFor(new Point(100, 80), new Point(203, 100), popup),
            "moving away, changing rows or entering a submenu immediately releases hover");
        TestSurfaceSequences(root);
        TestDanceTiming(root);
        TestShell(root);
        TestSongOptions();
        TestStagePlayback(root);
        TestLocalPlaylists();
        TestJavaSongLists();
        TestSharedLibrary();
        TestStageCaptions();
        TestVoiceVolume();
        TestDictationShortcut();
        TestAddressPreferences();
        TestVisionPreferences();
        Check(new PetSettings().SpeechEnabled && System.Text.Json.JsonSerializer.Deserialize<PetSettings>("{\"SpeechEnabled\":false}") is { SpeechEnabled: false, DialogueBubbles: true }, "master speech defaults on and saves independently of bubbles");
        Check(new CaptionTiming(0, 10, 4, false, true).Dialogue && !new CaptionTiming(0, 10, 4, false, false).Dialogue, "status captions stay distinct from dialogue");
        TestPartnerFall(root);
        TestPackMotion(root);
        TestSticker();
        TestPhotoFormation();
        var cast = new PetPhoto.Model[] { new("Neuron", 'a', -43, false, "beanie"), new("Eviling", 'c', 43, true, "party"),
            new("Tuteling", 'b', 0, false, "none") };
        var composed = PetPhoto.Compose(root, cast);
        Check(composed.IsFrozen && composed.PixelWidth > 345 && composed.PixelWidth < 1700 && composed.PixelHeight > 220,
            "photo composition crops a mirrored, dressed group with a foreground turtle");
        TestDrop(new Mascot(new Rect(0,0,1200,800), Path.Combine(root, "img", "Eviling")));
        if (args.Contains("--native"))
        {
            Check(DialogueLibrary.IsEnglishLine("Hello, Zoë! 🎤") &&
                new[] { 0x3053, 0x4e2d, 0xac00, 0x20000, 0x0410 }.All(n => !DialogueLibrary.IsEnglishLine(char.ConvertFromUtf32(n))),
                "English script guard preserves accented names and symbols and rejects non-Latin letters");
            Check(new[] { Path.Combine(root, "conf", "neuro_lines.txt"), Path.Combine(root, "source", "resources", "neuro_examples.txt"),
                Path.Combine(AppContext.BaseDirectory, "voice-server", "server.py") }.All(file =>
                    File.Exists(file) && File.ReadLines(file).All(DialogueLibrary.IsEnglishLine)),
                "packaged dialogue, examples and voice warm-up pass the English script guard");
            var captionTrack = Path.Combine(Path.GetTempPath(), $"caption-{Guid.NewGuid():N}.wav");
            var captionFile = Path.ChangeExtension(captionTrack, ".lrc");
            try
            {
                File.WriteAllText(captionFile, $"[00:00.00]Opening\n[00:02.00]{(char)0x4e2d}\n[00:04.00]Closing");
                var cues = TimedCaptions.Load(captionTrack);
                Check(cues.At(1) == "Opening" && cues.At(3) == "" && cues.At(5) == "Closing",
                    "a skipped caption clears the previous line and leaves the following English cue on time");
            }
            finally { File.Delete(captionFile); }
            Check(!File.Exists(Path.Combine(root, "voice", "manifest.tsv")) &&
                !File.Exists(Path.Combine(root,"conf","neuro_translations.tsv")) &&
                !File.Exists(Path.Combine(root,"source","resources","neuro_ui.tsv")) &&
                !File.Exists(Path.Combine(AppContext.BaseDirectory,"native_ui.tsv")), "English-only native resources");
            Check(!Directory.Exists(Path.Combine(root,"jre")) && !Directory.EnumerateFiles(root, "*.jar", SearchOption.AllDirectories).Any(), "native package without Java");
        }
        else Check(File.Exists(Path.Combine(root, "jre", "bin", "javaw.exe")) && File.Exists(Path.Combine(root, "Neurolings.jar")), "original runtime packaged");
        if (args.Contains("--native") && !args.Contains("--ui")) TestMenus();
        if (args.Contains("--ui") || args.Contains("--original")) WithUiProfile(() =>
        {
            if (args.Contains("--live-concert")) RunConcertFixture(root);
            else TestUi(args.Contains("--original") ? root : null);
        });
    }

    static void WithUiProfile(Action test)
    {
        var saved = File.Exists(PetSettings.DefaultPath) ? File.ReadAllBytes(PetSettings.DefaultPath) : null;
        var savedCompanion = File.Exists(Companion.DefaultPath) ? File.ReadAllBytes(Companion.DefaultPath) : null;
        try
        {
            Check(new Companion().Save(), "isolated UI companion data");
            test();
        }
        finally
        {
            if (saved == null) File.Delete(PetSettings.DefaultPath);
            else File.WriteAllBytes(PetSettings.DefaultPath, saved);
            if (savedCompanion == null) File.Delete(Companion.DefaultPath);
            else File.WriteAllBytes(Companion.DefaultPath, savedCompanion);
        }
    }

    private delegate bool EnumProc(IntPtr handle, IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr arg);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr handle, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr handle, StringBuilder text, int capacity);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr handle);

    static bool HasLanguageDialog(int processId)
    {
        // The Swing dialog belongs to a hidden frame, so it is not the process's main window.
        bool found = false;
        EnumWindows((window, arg) =>
        {
            GetWindowThreadProcessId(window, out uint id);
            if (id != processId || !IsWindowVisible(window)) return true;
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            found = title.ToString().Contains("Language");
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    static async Task TestOriginal(string root, MainWindow window, Window chat)
    {
        // Use only the smoke build's clean, first-run pack. Never alter the installed profile.
        string settings = Path.Combine(root, "conf", "settings.properties");
        string saved = File.ReadAllText(settings);
        Check(saved.Contains("Neuro.LanguageChosen=false"), "first-run test profile");
        try
        {
            File.AppendAllText(settings, "\nNeuro.UpdateCheck=false\nNeuro.DesktopPeek=false\nSounds=false\n");
            var info = MainWindow.OriginalStartInfo(root);
            info.RedirectStandardError = info.RedirectStandardOutput = true;
            using var process = System.Diagnostics.Process.Start(info)!;
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();
            var handoff = window.SuspendForOriginalAsync(process);
            try
            {
                Check(!window.IsVisible && !chat.IsVisible, "native windows suspended");
                for (int i = 0; i < 100 && !process.HasExited; i++)
                {
                    process.Refresh();
                    if (HasLanguageDialog(process.Id)) break;
                    await Task.Delay(150);
                }
                Check(!process.HasExited && HasLanguageDialog(process.Id), "original Java first-run language window");
            }
            finally
            {
                if (!process.HasExited) process.Kill();
                await handoff;
            }
            Check(window.IsVisible && chat.IsVisible, "native session restored");
        }
        finally { File.WriteAllText(settings, saved); }
    }

    static async Task TestStage(MainWindow singer, Application app)
    {
        string name = $"Evil & Vedal - Smoke {Guid.NewGuid():N}";
        string wave = Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet", "songs", name + ".wav");
        using (var writer = new BinaryWriter(new FileStream(wave, FileMode.CreateNew, FileAccess.Write)))
        {
            int size = 16000 * 8;
            writer.Write("RIFF"u8); writer.Write(36 + size); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(8000); writer.Write(16000); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(size); writer.Write(new byte[size]);
        }
        static MenuItem Item(ItemsControl menu, string name) =>
            menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == name);
        static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var music = Item(singer.ContextMenu, "Sing");
        var previous = app.Windows.OfType<MainWindow>().ToArray();
        Click(Item(Item(Item(singer.ContextMenu, "Pets"), "Add pet"), "Tuteling"));
        var turtle = app.Windows.OfType<MainWindow>().Except(previous).Single();
        Click(Item(Item(Item(turtle.ContextMenu, "Pets"), "Accessories"), "Party hat"));
        Click(Item(Item(Item(singer.ContextMenu, "Pets"), "Add pet"), "Neuron"));
        var audience = app.Windows.OfType<MainWindow>().Except(previous).Single(p => p != turtle);
        try
        {
            Click(Item(music, "Songs and queue..."));
            var library = app.Windows.OfType<Window>().Single(w => w.Title == "Songs and queue");
            var panes = ((Grid)library.Content).Children.OfType<DockPanel>().ToArray();
            panes[0].Children.OfType<TextBox>().Single().Text = name;
            for (int i=0; i<100 && panes[0].Children.OfType<ListBox>().Single().Items.Count == 0; i++)
                await Task.Delay(50);
            var add = panes[0].Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Single(b => (string)b.Content == "+ Queue");
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(panes[1].Children.OfType<ListBox>().Single().Items.Count == 1, "search library and enqueue local track");
            panes[1].Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>())
                .Single(b => (string)b.Content == "Clear").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            library.Close();
            var play = Item(singer.ContextMenu, "Play");
            var floor = singer.Actor.WorkArea;
            turtle.Actor.WorkArea = audience.Actor.WorkArea = floor;
            turtle.Actor.Anchor = new Point(floor.Left + 180, floor.Bottom);
            audience.Actor.Anchor = new Point(floor.Left + 257, floor.Bottom);
            singer.Actor.Anchor = new Point(floor.Left + 400, floor.Bottom);
            audience.Actor.WaitForSnack(floor.Left);
            audience.Actor.Tick(.02);
            Check(turtle.StartShellSlide(20, false), "launch a shell toward a free pet");
            turtle.Actor.Tick(.04);
            audience.Actor.Tick(.04);
            turtle.Actor.Tick(.04);
            Check(turtle.Actor.Anchor.X < floor.Left + 200 && audience.Actor.Anchor.Y < floor.Bottom,
                "a moving shell rebounds and the struck pet hops");
            audience.Actor.Anchor = new Point(floor.Left + 340, floor.Bottom);
            audience.Actor.WaitForSnack(floor.Left);
            turtle.Taste(Treat.BananaRum, 0);
            await Task.Delay(220);
            Check(turtle.InHand.Source != null && !turtle.Tipsy && app.Windows.OfType<CookieWindow>().Any(c => c.Kind == Treat.Cork && c.Flying),
                "Tuteling lifts a bottle and launches a separate cork");
            for (int wait=0; wait < 48 && !turtle.Tipsy; wait++) await Task.Delay(100);
            Check(turtle.Tipsy && turtle.InHand.Source == null && app.Windows.OfType<CookieWindow>().Any(c => c.Kind == Treat.BananaRum && c.Discarded),
                "Tuteling finishes drinking and leaves an empty bottle");
            for (int wait = 0; wait < 25 && !turtle.Actor.IsTipsyWalking; wait++) await Task.Delay(100);
            Check(turtle.Actor.IsTipsyWalking, "Tuteling starts the continuous tipsy walk after drinking");
            var cork = app.Windows.OfType<CookieWindow>().Single(c => c.Kind == Treat.Cork);
            for (int wait = 0; wait < 80 && cork.Flying; wait++) await Task.Delay(100);
            Check(!cork.Flying && cork.IsVisible && cork.Opacity == 1, "cork settles and retains its visible pose");
            await Task.Delay((int)Math.Clamp(cork.Expires - Environment.TickCount64 - 450, 0, 8000));
            Check(cork.IsVisible && cork.Opacity is > 0 and < 1, "settled cork visibly fades before disappearing");
            await Task.Delay(700);
            Check(!cork.IsLoaded, "faded cork closes after its timeout");
            Click(Item(Item(Item(singer.ContextMenu, "Treats"), "Snacks"), "Sober up"));
            Check(!turtle.Tipsy, "sober up clears the wobble");
            for (int wait = 0; wait < 15 && turtle.Actor.IsTipsyWalking; wait++) await Task.Delay(100);
            Check(!turtle.Actor.IsTipsyWalking, "sober turtle leaves the tipsy walk at an upright frame");
            Click(Item(Item(Item(singer.ContextMenu, "Treats"), "Snacks"), "Clear snacks"));
            singer.Actor.Anchor = new Point(floor.Left + 400, floor.Bottom);
            turtle.Actor.Anchor = new Point(floor.Left + 180, floor.Bottom);
            singer.Actor.WaitForSnack(floor.Left);
            turtle.Actor.WaitForSnack(floor.Left);
            Click(Item(Item(play, "Turtle rides"), "Carry turtle"));
            Check(((Canvas)turtle.FindName("Sprite")).Visibility == Visibility.Visible &&
                ((Image)singer.FindName("Rider")).Source == null, "turtle starts jump before landing");
            for (int wait=0; wait < 35 && ((Image)singer.FindName("Rider")).Source == null; wait++) await Task.Delay(100);
            Check(((Image)singer.FindName("Rider")).Source != null && ((Canvas)turtle.FindName("Sprite")).Visibility == Visibility.Hidden,
                "manual turtle ride");
            Check(((Image)singer.FindName("Outfit")).Source != null, "riding turtle wears its own hat");
            Click(Item(Item(play, "Turtle rides"), "Hop down"));
            await Task.Delay(250);
            Check(((Canvas)turtle.FindName("Sprite")).Visibility == Visibility.Visible, "turtle dismount");
            music.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, music));
            // Do not race the random wall climbs or idle performances from the preceding snack checks.
            var area = singer.Actor.WorkArea;
            audience.Actor.WorkArea = area;
            audience.Actor.Anchor = new Point(area.Left + area.Width / 2 + 140, area.Bottom);
            audience.Actor.WaitForSnack(singer.Actor.Anchor.X);
            var songChoices = Item(music, "Choose song");
            var selected = songChoices.Items.OfType<MenuItem>().FirstOrDefault(item => (string)item.Header == name);
            if (selected == null)
                foreach (var page in songChoices.Items.OfType<MenuItem>().Where(item => item.HasItems))
                {
                    page.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, page));
                    selected = page.Items.OfType<MenuItem>().FirstOrDefault(item => (string)item.Header == name);
                    if (selected != null) break;
                }
            var audienceChat = Item(audience.ContextMenu, "Chat options");
            var audienceBubble = (FrameworkElement)audience.FindName("Bubble");
            Click(Item(audienceChat, "Say something"));
            Check(audience.DialogueAllowed && audienceBubble.IsVisible, "audience can talk before a concert");
            Click(selected ?? throw new Exception("Test track missing from the refreshed menu."));
            Check(!singer.DialogueAllowed && !audience.DialogueAllowed && !turtle.DialogueAllowed && !audienceBubble.IsVisible,
                "preparing a concert immediately clears existing dialogue and silences every pet");
            Click(Item(audienceChat, "Say something"));
            Click(Item(audienceChat, "Say a custom quote"));
            Check(!audienceBubble.IsVisible && !audience.TryQueueInterjection("Hello!", true, DateTimeOffset.Now.AddMinutes(1), 0, .5),
                "concert blocks scripted speech, custom replies and queued interjections");
            for (int wait=0; wait < 105 && ((Image)singer.FindName("Rider")).Source == null; wait++) await Task.Delay(100);
            Check(((Image)singer.FindName("Rider")).Source != null && ((Canvas)turtle.FindName("Sprite")).Visibility == Visibility.Hidden,
                "turtle seated during silent playback");
            Check(singer.PollingSong && !audience.PollingSong && !turtle.PollingSong,
                "only the active player polls for playback and stage updates");
            Check(app.Windows.OfType<StageWindow>().Any(s => s.IsVisible), "playback opens the stage");
            for (int wait = 0; wait < 35 && !audience.HasReachedAudienceSeat; wait++) await Task.Delay(100);
            Check(audience.HasReachedAudienceSeat, "audience pet approaches a stage seat and listens during silent playback");
            Check(!audience.DialogueAllowed && !turtle.DialogueAllowed && !singer.DialogueAllowed, "dialogue remains suppressed during active playback");
            Click(Item(Item(music, "Playback options"), "Encore"));
            Check(singer.EncorePending && singer.Actor.IsSinging, "an encore request waits for the playing track");
            await OpenPetMenu(singer);
            music.IsSubmenuOpen = true;
            await Task.Delay(160);
            InvokeItem(Item(music, "Stop song"));
            await Task.Delay(250);
            Check(((Image)singer.FindName("Rider")).Source == null && ((Canvas)turtle.FindName("Sprite")).Visibility == Visibility.Visible
                && !app.Windows.OfType<StageWindow>().Any(), "stop closes stage and restores turtle");
            Check(!singer.PollingSong && !audience.HasAudienceRole && !singer.EncorePending, "stopping playback releases the audience and cancels the encore");
            Click(Item(audienceChat, "Say something"));
            Check(audience.DialogueAllowed && audienceBubble.IsVisible && turtle.DialogueAllowed && singer.DialogueAllowed,
                "normal dialogue automatically returns when the concert stops");
            singer.ShowSongCard(false, name);
            var card = app.Windows.OfType<Window>().Single(w => w.Title == "Encore");
            var choices = ((StackPanel)card.Content).Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ToArray();
            Check(!card.ShowActivated && choices.Length == 3, "encore prompt offers another, same or dismiss without taking focus");
            choices.Single(b => (string)b.Content == "No thanks").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!card.IsVisible && !singer.Actor.IsSinging, "declining an encore keeps playback stopped");
            Click(Item(Item(play, "Turtle rides"), "Throw turtle"));
            for (int i = 0; i < 600 && turtle.Sprite.IsVisible && !turtle.Actor.InTurtleFlight; i++) await Task.Delay(40);
            Check(!turtle.Sprite.IsVisible && !turtle.Actor.InTurtleFlight, "the held turtle is part of the thrower's pose");
            for (int t = 0; t < 55 && !turtle.Actor.InTurtleFlight; t++) await Task.Delay(40);
            Check(turtle.Sprite.IsVisible && turtle.Actor.InTurtleFlight && singer.Actor.Performing == "TutelBeingThrownAction2",
                "turtle flight and the thrower's follow-through overlap");
        }
        finally
        {
            Click(Item(music, "Stop song"));
            Click(Item(Item(turtle.ContextMenu, "Pets"), "Remove this pet"));
            Click(Item(Item(audience.ContextMenu, "Pets"), "Remove this pet"));
            await Task.Delay(350);
            File.Delete(wave);
        }
    }

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint hwnd, int message, nint buttons, nint position);

    [DllImport("user32.dll")]
    private static extern nint GetCapture();

    static async Task OpenPetMenu(MainWindow window)
    {
        // Target only the test window. Do not move the desktop cursor or inject global input.
        var image = (Image)window.FindName("PetImage");
        var point = image.TranslatePoint(new Point(image.ActualWidth / 2, image.ActualHeight / 2), window);
        var pixels = PresentationSource.FromVisual(window)!.CompositionTarget.TransformToDevice.Transform(point);
        nint position = ((int)pixels.Y << 16) | ((int)pixels.X & 0xffff);
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        SendMessage(handle, 0x0204, 2, position); // WM_RBUTTONDOWN
        await Task.Delay(100);
        bool captured = GetCapture() == handle;
        SendMessage(handle, 0x0205, 0, -1); // WM_RBUTTONUP outside the original sprite
        await Task.Delay(180);
        Check(captured, "right button press captures the moving pet");
        var menu = window.ContextMenu;
        Check(menu.IsOpen && menu.IsVisible && menu.IsMouseCaptureWithin,
            $"pet keeps right click through frame changes and opens an interactive popup (active {window.IsActive}, " +
            $"open {menu.IsOpen}, visible {menu.IsVisible}, capture {System.Windows.Input.Mouse.Captured?.GetType().Name ?? "none"}, " +
            $"native capture {GetCapture() != 0})");
    }

    static void InvokeItem(MenuItem item)
    {
        var peer = new System.Windows.Automation.Peers.MenuItemAutomationPeer(item);
        ((System.Windows.Automation.Provider.IInvokeProvider)peer).Invoke();
    }

    static async Task TestAnimatedMenu(MainWindow window, MenuItem play)
    {
        var dance = play.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Dance");
        dance.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        // Dance waits for the next allowed beat. Start the menu clock only
        // once the intro is visibly moving, even on the longest four-beat gap.
        var image = (Image)window.FindName("PetImage");
        await Task.Delay(120);
        var firstPose = image.Source;
        for (int i = 0; i < 60 && image.Source == firstPose; i++) await Task.Delay(50);
        Check(window.Actor.Activity == "dance" && image.Source != firstPose, "dance reached a moving frame before menu input");
        await OpenPetMenu(window);
        var frame = image.Source;
        var status = (MenuItem)window.ContextMenu.Items[0];
        Check(status.Header as string == "Eviling" && status.DataContext != null && status.ActualHeight > 60,
            "live pet status in the open menu");
        var origin = window.ContextMenu.PointToScreen(new Point());
        var popup = ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(window.ContextMenu)!).Handle;
        Check(System.Windows.Forms.Screen.FromHandle(popup).DeviceName ==
            System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle).DeviceName,
            "right-click menu opens on the pet's display");
        play.IsSubmenuOpen = true;
        var wink = play.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Wink");
        for (int i = 0; i < 20 && (image.Source == frame || !wink.IsVisible); i++) await Task.Delay(50);
        var laterOrigin = window.ContextMenu.PointToScreen(new Point());
        Check(image.Source != frame && wink.IsVisible && laterOrigin == origin,
            $"Play submenu stays in place while dance frames advance (frame changed {image.Source != frame}, visible {wink.IsVisible}, origin {origin}, later {laterOrigin}, interval {window.RenderIntervalMilliseconds}, activity {window.Actor.Activity})");
        Check(MenuAim.SubmenuBounds(play).Contains(wink.PointToScreen(new Point(4, 4))),
            "menu navigation uses the actual open popup bounds");
        bool invoked = false;
        void Click(object sender, RoutedEventArgs args) => invoked = true;
        wink.Click += Click;
        InvokeItem(wink);
        await Task.Delay(200);
        wink.Click -= Click;
        Check(invoked && !window.ContextMenu.IsOpen, "menu accepts another command during a dance and dismisses");
    }

    static async Task TestMenuLatency(MainWindow window)
    {
        var tray = window.TrayMenu!;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        long last = 0, longest = 0;
        int paints = 0, ticks = 0;
        var heartbeat = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
        heartbeat.Tick += (_, _) =>
        {
            long now = watch.ElapsedMilliseconds;
            longest = Math.Max(longest, now - last);
            last = now;
            ticks++;
        };
        heartbeat.Start();
        try
        {
            // The WinForms tray and WPF popup share one STA. Verify WM_PAINT is
            // processed even when the layered sprite is moving continuously.
            tray.Paint += (_, _) => paints++;
            string closed = "none";
            tray.Opening += (_, _) => closed = "none";
            tray.Closed += (_, e) => closed = e.CloseReason.ToString();
            var play = window.ContextMenu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Play");
            var movement = window.ContextMenu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Movement");
            var left = movement.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Climb left wall");
            var right = movement.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Climb right wall");
            var jump = movement.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Jump to nearest wall");
            jump.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            for (int i = 0; i < 60 && window.BorderPhase == "jump"; i++) await Task.Delay(50);
            Check(window.BorderPhase == "grabWall", "Classic jumps to the nearest wall and hangs on");
            int beforeHang = paints;
            tray.Show(new System.Drawing.Point(40, 50));
            await Task.Delay(300);
            Check(tray.Visible && paints > beforeHang && window.BorderPhase == "grabWall",
                $"tray paints while hanging (visible {tray.Visible}, paints {paints - beforeHang}, phase {window.BorderPhase}, close reason {closed}, max gap {longest}ms)");
            tray.Close();
            await Task.Delay(100);
            await OpenPetMenu(window);
            movement.IsSubmenuOpen = true;
            await Task.Delay(200);
            InvokeItem(movement.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Drop to floor"));
            await Task.Delay(300);
            Check(!window.ContextMenu.IsOpen && window.BorderPhase == null, "right click interrupts the wall hold");
            for (int round = 0; round < 6; round++)
            {
                var action = round % 2 == 0 ? left : right;
                action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Task.Delay(250);
                int before = paints;
                tray.Show(new System.Drawing.Point(40, 50));
                await Task.Delay(400);
                Check(tray.Visible && paints > before, $"tray paints during Classic animation (round {round + 1}, visible {tray.Visible}, paints {paints - before}, close reason {closed}, max gap {longest}ms)");
                tray.Close();
                await Task.Delay(150);
                await OpenPetMenu(window);
                play.IsSubmenuOpen = true;
                await Task.Delay(200);
                InvokeItem(play.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Hug"));
                await Task.Delay(400);
                Check(!window.ContextMenu.IsOpen, "Classic accepts a command while walking");
                action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Task.Delay(4000);
            }
            Check(ticks > 300 && longest < 1000, $"Classic UI input over {watch.Elapsed.TotalSeconds:F1}s, longest gap {longest}ms, {paints} tray paints");
        }
        finally { heartbeat.Stop(); tray.Close(); }
    }

    static void TestUi(string? original, string? concert = null, string? displayCheck = null, bool menuStress = false)
    {
        // Isolate the test copy from earlier UI smoke runs.
        bool desktop = menuStress || displayCheck != null || Environment.GetCommandLineArgs().Contains("--desktop-only");
        var profile = desktop || concert != null ? new PetSettings
        {
            Muted = true, IdleChatter = false, LifeEnabled = false, SpeechEnabled = false,
            AutoSkits = false, AutoWindowThrows = false, DetectBusy = false, Climbing = false,
            SitOnUi = false, NewYearCountdown = false, WeatherEnabled = false, ReplayEnabled = false
        } : new PetSettings { AutoSkits = false };
        if (concert != null)
        {
            profile.AutoPlay = profile.VoiceEnabled = false;
            profile.MusicVolume = 0;
        }
        profile.Save();
        Exception? uiFailure = null;
        bool finished = false;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var token = Guid.NewGuid();
        using var startup = new EventWaitHandle(false, EventResetMode.ManualReset, StartupCheck.EventName(token));
        Environment.SetEnvironmentVariable(StartupCheck.Variable, token.ToString("N"));
        var window = desktop || concert != null ? new MainWindow(null, true, profile) : new MainWindow();
        if (menuStress) window.ShowActivated = false;
        app.MainWindow = window;
        window.Show();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try
            {
                Check(((Image)window.FindName("PetImage")).Source != null, "WPF pet renders");
                Check(startup.WaitOne(0) && Environment.GetEnvironmentVariable(StartupCheck.Variable) == null,
                    "only the primary WPF dispatcher receives and acknowledges the update check");
                startup.Reset();
                await Task.Delay(650);
                Check(startup.WaitOne(0), "a fresh UI input tick confirms the updated pet is still responsive");
                if (menuStress)
                {
                    if (Environment.GetCommandLineArgs().Contains("--menu-hover")) await TestMenuHover(window);
                    else await TestMenuStress(window);
                    finished = true;
                    return;
                }
                if (displayCheck != null)
                {
                    await TestPhysicalDisplays(window, profile, displayCheck);
                    finished = true;
                    return;
                }
                if (concert != null)
                {
                    await TestLiveConcert(window, app, concert);
                    finished = true;
                    return;
                }
                if (Environment.GetCommandLineArgs().Contains("--concert-only"))
                {
                    var pyroStage = new StageWindow(window, Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet"), true);
                    var stageArea = SystemParameters.WorkArea;
                    pyroStage.Present(stageArea, new Point(stageArea.Left + stageArea.Width / 2, stageArea.Bottom), 1, .7, false, default,
                        pyro: StagePyrotechnics.At(.7, 0, true, true, true));
                    await Task.Delay(250);
                    Check(pyroStage.IsVisible && !pyroStage.IsHitTestVisible && !pyroStage.IsActive, "visual pyrotechnics use a non-activating click-through layer");
                    pyroStage.Close();
                    await TestStage(window, app);
                    finished = true;
                    return;
                }
                if (desktop)
                {
                    await TestLiveDesktop(window, profile);
                    if (!Environment.GetCommandLineArgs().Contains("--menu-latency"))
                    {
                        finished = true;
                        return;
                    }
                }
                if (desktop || Environment.GetCommandLineArgs().Contains("--menus-only"))
                {
                    var picker = Sub(Sub(window.ContextMenu, "Pets"), "Character");
                    picker.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Eviling Classic")
                        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await Task.Delay(400);
                    await TestMenuLatency(window);
                    finished = true;
                    return;
                }
                TestLiveDance(window);
                var accessories = Sub(Sub(window.ContextMenu, "Pets"), "Accessories");
                var beanie = accessories.Items.OfType<MenuItem>().Single(i => i.Header.ToString() == "Beanie");
                beanie.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Task.Delay(200);
                Check(((Image)window.FindName("Outfit")).Source != null, "outfit rendered on live WPF pet");
                var play = window.ContextMenu.Items.OfType<MenuItem>().Single(i => i.Header.ToString() == "Play");
                static void Choose(ItemsControl menu, string label) =>
                    menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == label).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                static MenuItem Sub(ItemsControl menu, string title) => menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == title);
                var umbrella = Sub(accessories, "Umbrella");
                Choose(umbrella, "Open");
                await Task.Delay(180);
                Check(window.Parasol.Source != null && window.Outfit.Source != null, "umbrella behind pet with accessory in front");
                Choose(umbrella, "Follow weather");
                var controls = Sub(window.ContextMenu, "Controls");
                var toolsMenu = Sub(window.ContextMenu, "Tools");
                var treats = Sub(window.ContextMenu, "Treats");
                Choose(toolsMenu, "What's new...");
                var board = app.Windows.OfType<NewsWindow>().Single();
                Check(board.IsVisible && !board.ShowActivated && PetSettings.Load().NewsSeen != NewsWindow.Edition,
                    "native release notes open without focus and remain unread until dismissed");
                Choose(toolsMenu, "What's new...");
                Check(app.Windows.OfType<NewsWindow>().Single() == board, "single release board across repeated requests");
                board.Close();
                Check(PetSettings.Load().NewsSeen == NewsWindow.Edition, "closing release notes records this edition");
                window.ReceiveFiles(["missing-private-filename.png"]);
                Check(window.DropPaper.IsVisible && window.PaperType.Text == "PNG" && !window.DropPaper.IsHitTestVisible,
                    "dropping on a pet needs only a name and shows the extension without opening the file");
                window.ReceiveFiles(["a", "b", "c", "d"]);
                Check(window.PaperType.Text == "x4" && window.PaperStack.IsVisible, "a second drop replaces the receipt with a count");
                Choose(controls, "Mute");
                Choose(controls, "Performance mode");
                Check(PetSettings.Load() is { Muted:true, PerformanceMode:true, WeatherEnabled:false }, "mute and performance persist without weather access");
                Choose(controls, "Mute");
                Choose(controls, "Performance mode");
                var party = Sub(play, "Celebrations");
                Choose(party, "Birthday cake");
                await Task.Delay(150);
                var cake = app.Windows.OfType<CelebrationWindow>().Single();
                for (int tick = 0; tick < 300 && !cake.ReadyForWish; tick++) await Task.Delay(100);
                Check(cake.IsVisible && cake.ReadyForWish && cake.Flames == 3, "cake without age lights three candles before the wish");
                for (int candle = 0; candle < 3; candle++) cake.Blow(candle);
                Check(cake.Flames == 0, "blowing out the last candle starts birthday celebration");
                Choose(party, "Rehearse the countdown");
                await Task.Delay(120);
                Check(!cake.IsVisible && app.Windows.OfType<CelebrationWindow>().Single().IsHitTestVisible == false, "countdown is click-through and replaces cake");
                Choose(party, "Fireworks");
                await Task.Delay(180);
                window.SetSessionLocked(true);
                Check(!app.Windows.OfType<CelebrationWindow>().Any(), "session lock stops celebrations");
                window.SetSessionLocked(false);
                var snacks = Sub(treats, "Snacks");
                Choose(snacks, "Banana rum");
                Choose(snacks, "Stick of RAM");
                Check(app.Windows.OfType<CookieWindow>().Count(c => c.Kind != Treat.Cookie && c.Flying) == 2, "RAM and banana rum launch independently");
                Choose(snacks, "Clear snacks");
                Check(!app.Windows.OfType<CookieWindow>().Any(), "snacks can be cleared");
                window.HideAt(new HidingPlace(0, new Rect(200,200,360,360),0,180,new Rect(336,134,88,66)), -4500);
                await Task.Delay(80);
                Check(window.IsHiding && window.Sprite.Clip != null, "a hiding pet peeks out from a clipped edge");
                Choose(Sub(play,"Games"),"Come out");
                Check(!window.IsHiding && window.Sprite.Clip == null && window.Sprite.Opacity == 1, "ending hide-and-seek restores interaction");
                window.HideAt(new HidingPlace(23, new Rect(200,200,360,360),0,180,new Rect(336,134,88,66)), -600);
                var lostSpot = window.ActiveHideRound!;
                Check(lostSpot.BeginSearch(lostSpot.SearchAt), "missing hiding place test begins a window search");
                window.CompleteHideSearch(lostSpot, null, Environment.TickCount64);
                Check(window.IsHiding && window.Bubble.Visibility == Visibility.Visible,
                    "a missing hiding place is announced as the return begins");
                await Task.Delay(200);
                Check(window.IsHiding && window.Bubble.Visibility == Visibility.Visible,
                    "the missing-place bubble stays visible while the pet rises");
                await Task.Delay(450);
                Check(!window.IsHiding && window.Bubble.Visibility == Visibility.Visible,
                    "the pet finishes returning without restarting the missing-place reply");
                var moveMenu = Sub(Sub(window.ContextMenu, "Movement"), "Window tricks");
                Check(Sub(moveMenu,"Carry and throw a window") != null && Sub(moveMenu,"Run and throw a window") != null &&
                    !PetSettings.Load().AutoWindowThrows, "window play commands are available with automatic movement off");
                window.Actor.Anchor = new Point(window.Actor.WorkArea.Left + window.Actor.WorkArea.Width / 2, window.Actor.WorkArea.Bottom);
                window.Actor.Sit();
                Check(window.StartSkit("PullUpShimeji"), "Evil pull-up starts");
                Choose(play,"Dance");
                await Task.Delay(220);
                Check(app.Windows.OfType<MainWindow>().Count() == 1, "interrupted split never spawns a clone");
                Check(window.StartSkit("PullUpShimeji"), "split can restart after interruption");
                for (int i=0; i<120 && app.Windows.OfType<MainWindow>().Count() == 1; i++) await Task.Delay(100);
                Check(app.Windows.OfType<MainWindow>().Count() == 2 && PetSettings.Load().AdditionalCharacters.Count == 0,
                    "split spawns an airborne temporary clone after the animation");
                Choose(Sub(play, "Solo actions"), "Recall clones");
                for (int i = 0; i < 150 && app.Windows.OfType<MainWindow>().Count() > 1; i++) await Task.Delay(100);
                Check(app.Windows.OfType<MainWindow>().Count() == 1, "split clone fades after recall");
                await TestAnimatedMenu(window, play);
                Choose(Sub(play, "Solo actions"), "Temporary clone");
                for (int i=0; i<120 && app.Windows.OfType<MainWindow>().Count() == 1; i++) await Task.Delay(100);
                Check(app.Windows.OfType<MainWindow>().Count() == 2 && PetSettings.Load().AdditionalCharacters.Count == 0, "temporary clone excluded from roster");
                Choose(Sub(window.ContextMenu, "Pets"), "Manage pets...");
                var roster = app.Windows.OfType<Window>().Single(w => w.Title == "Manage pets");
                var rosterPanel = (DockPanel)roster.Content;
                var rosterList = rosterPanel.Children.OfType<ListBox>().Single();
                var rosterActions = rosterPanel.Children.OfType<WrapPanel>().Single();
                Check(rosterList.Items.Count == 2 && ((ListBoxItem)rosterList.Items[0]).IsEnabled == false &&
                    rosterActions.Children.OfType<Button>().Any(b => (string)b.Content == "Remove all extras"), "roster manager lists extra pets and protects the main pet");
                rosterList.SelectedIndex = 1;
                rosterActions.Children.OfType<Button>().Single(b => (string)b.Content == "Remove selected")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(app.Windows.OfType<MainWindow>().Count() == 1 && rosterList.Items.Count == 1,
                    "roster manager can remove one clone without touching the main pet");
                roster.Close();
                Choose(Sub(play, "Solo actions"), "Temporary clone");
                Choose(Sub(play, "Solo actions"), "Recall clones");
                for (int i = 0; i < 150 && app.Windows.OfType<MainWindow>().Count() > 1; i++) await Task.Delay(100);
                Check(app.Windows.OfType<MainWindow>().Count() == 1, "recall clones");
                Choose(Sub(window.ContextMenu, "Chat options"), "Optional services...");
                var components = app.Windows.OfType<AddonsWindow>().Single();
                Check(components.IsVisible, "component manager opens offline");
                components.Close();
                Choose(Sub(window.ContextMenu, "Chat options"), "Online chat...");
                string profileFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".dpapi");
                try
                {
                    var profile = new ProviderProfile("OpenAI", HostedChat.Providers["OpenAI"], "example", "sample-key-123");
                    profile.Save(profileFile);
                    Check(ProviderProfile.Load(profileFile) == profile && !Encoding.UTF8.GetString(File.ReadAllBytes(profileFile)).Contains(profile.Token),
                        "Windows protected profile round trip with synthetic key");
                }
                finally { File.Delete(profileFile); }
                var online = app.Windows.OfType<HostedChatWindow>().Single();
                Check(online.IsVisible, "online chat opens without network");
                online.Close();
                var timers = Sub(toolsMenu, "Focus and quiet time");
                Choose(timers, "Manage reminders...");
                var reminderWindow = app.Windows.OfType<Window>().Single(w => w.Title == "Reminders and timers");
                var reminderPane = (DockPanel)reminderWindow.Content;
                var reminderEntry = reminderPane.Children.OfType<StackPanel>().Single();
                var reminderBox = reminderEntry.Children.OfType<TextBox>().Single();
                var reminderList = reminderPane.Children.OfType<ListBox>().Single();
                var schedule = reminderEntry.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().First();
                reminderBox.Text = "in 1 second to stretch";
                schedule.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; i < 40 && !app.Windows.OfType<Window>().Any(w => w.Title == "Evil Pet reminder"); i++) await Task.Delay(100);
                var alert = app.Windows.OfType<Window>().Single(w => w.Title == "Evil Pet reminder");
                Check(!alert.ShowActivated && ((StackPanel)alert.Content).Children.OfType<TextBlock>().Any(t => t.Text == "stretch"),
                    "live reminder card displays the task without taking focus");
                ((StackPanel)alert.Content).Children.OfType<WrapPanel>().Single().Children.OfType<Button>().First()
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!alert.IsVisible && reminderList.Items.OfType<ListBoxItem>().Single().Tag is Reminder { Text: "stretch" },
                    "snooze refreshes the live reminder manager");
                reminderList.SelectedIndex = 0;
                reminderPane.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(reminderList.Items.OfType<ListBoxItem>().Single().Tag == null, "cancel selected removes only the chosen reminder");
                reminderWindow.Close();
                var effects = (Canvas)window.FindName("Hearts");
                window.Actor.Doze(45);
                await Task.Delay(1150);
                Check(window.Actor.IsAsleep && effects.Children.OfType<TextBlock>().Count(t => t.Text == "Z" && t.Opacity > 0) > 0,
                    "sleep draws floating letters over the sleeping pet");
                window.Actor.Wake();
                await Task.Delay(150);
                Check(!window.Actor.IsAsleep && !effects.Children.OfType<TextBlock>().Any(t => t.Text == "Z"),
                    "waking removes the sleeping overlay");
                window.ApplyDiaryPreference(false);
                window.ApplyCookieBankPreference(false);
                Check(!window.DiaryRecordingEnabled, "shared diary recording can be paused");
                Check(!window.CookieBankEnabled, "cookie bank can be paused independently");
                Choose(toolsMenu, "Diary and cookie ranking");
                var diary = app.Windows.OfType<Window>().Single(w => w.Title == "Diary");
                Check(diary.IsVisible, "diary window");
                var diaryPanel = (StackPanel)((ScrollViewer)diary.Content).Content;
                Check(diaryPanel.Children.OfType<TextBlock>().Any(t => t.Text.Contains("recording is paused")), "paused diary displays history with recording status");
                Check(diaryPanel.Children.OfType<TextBlock>().Any(t => t.Text.Contains("Cookie bank is paused")), "paused virtual cookie bank shows preserved balance status");
                Check(diaryPanel.Children.OfType<TextBlock>().Any(t => t.Text.StartsWith("Day ")) &&
                    diaryPanel.Children.OfType<WrapPanel>().Any(p => p.Children.OfType<Button>().Any(b => (string)b.Content == "Today")),
                    "diary exposes day count and date navigation");
                var diaryButton = diaryPanel.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>())
                    .Single(b => (string)b.Content == "Diary card");
                diaryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var page = app.Windows.OfType<Window>().Single(w => w.Title == "Diary card");
                var picture = ((DockPanel)page.Content).Children.OfType<Image>().Single();
                for (int i = 0; i < 60 && picture.Source == null; i++) await Task.Delay(50);
                Check(picture.Source is BitmapSource { IsFrozen: true } && page.IsVisible, "diary opens an illustrated card off the UI thread");
                page.Close();
                diary.Close();
                window.ApplyDiaryPreference(true);
                Check(window.DiaryRecordingEnabled && !window.CookieBankEnabled, "shared diary recording resumes without changing other preferences");
                window.ApplyCookieBankPreference(true);
                Check(window.CookieBankEnabled, "cookie bank resumes separately");
                Choose(treats, "Cookie pile");
                var pile = app.Windows.OfType<CookieHeapWindow>().Single();
                Check(pile.Heap.Count == 40 && !app.Windows.OfType<CookieWindow>().Any(), "one window for 40 cookies");
                await Task.Delay(350);
                Check(pile.Pictures().Any() && pile.Heap.Moving, "visible cookie rain during replay");
                Check(window.PourCookies(67) == 67 && pile.Heap.Count == 107 && window.PourCookies(150) == 93 &&
                    window.PourCookies(3) == 0, "requested pile quantities and desktop-wide cap");
                Choose(treats, "Sweep cookie piles");
                for (int i = 0; i < 30 && pile.IsVisible; i++) await Task.Delay(50);
                Check(!pile.IsVisible && pile.Heap.Count == 0, "sweep cancels rain and closes its window");
                Check(window.PourCookies(3) == 3, "cookie master fixture creates a small pile");
                Choose(treats, "Give a cookie");
                Check(window.MealBites >= 0, "cookie master fixture begins a meal");
                int eatenBeforePause = MainWindow.FinishedCookies;
                window.ApplyCookiesPreference(false);
                Check(!window.CookiesEnabled && !window.CookieBankEnabled && window.MealBites < 0 &&
                    !app.Windows.OfType<CookieHeapWindow>().Any() && !app.Windows.OfType<CookieWindow>().Any(c => c.Kind == Treat.Cookie),
                    "cookie master clears ordinary snacks, meals and pauses bank");
                Choose(treats, "Give a cookie");
                Check(window.MealBites < 0 && window.PourCookies(3) == 0 && MainWindow.FinishedCookies == eatenBeforePause,
                    "cookie master blocks new snacks without counting cancelled meal");
                window.ApplyCookiesPreference(true);
                Check(window.CookiesEnabled && window.CookieBankEnabled, "cookie master restores the prior bank preference");
                var rps = play.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Rock, paper, scissors");
                Window? card = null;
                for (int attempt = 0; attempt < 30 && card == null; attempt++)
                {
                    Choose(rps, "Start a match...");
                    card = app.Windows.OfType<Window>().SingleOrDefault(w => w.Title == "Rock, paper, scissors" && w.IsVisible);
                    if (card == null) await Task.Delay(100);
                }
                Check(card is { IsVisible: true }, "RPS choice card opens once the pet is available");
                if (card == null) throw new InvalidOperationException("RPS card did not open.");
                var cardPanel = (StackPanel)card.Content;
                cardPanel.Children.OfType<CheckBox>().Single().IsChecked = true;
                cardPanel.Children.OfType<StackPanel>().Single().Children.OfType<Button>()
                    .Single(b => (string)b.Content == "Rock").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(window.HasPendingRps && !card.IsVisible, "RPS wager starts after sign selection");
                Choose(rps, "Paper");
                Check(window.HasPendingRps, "active match ignores a second sign");
                Choose(window.ContextMenu, "Pause animation");
                Check(!window.HasPendingRps, "pausing a wager cancels its settlement");
                Choose(window.ContextMenu, "Resume animation");
                var photos = Sub(toolsMenu, "Photos");
                Choose(photos, "Photo studio...");
                var studio = app.Windows.OfType<PhotoStudio>().Single();
                await Task.Delay(150);
                var studioImage = studio.RenderPicture();
                var photoPixels = new byte[studioImage.PixelWidth * studioImage.PixelHeight * 4];
                studioImage.CopyPixels(photoPixels, studioImage.PixelWidth * 4, 0);
                Check(photoPixels[3] == 0 && photoPixels.Count(x => x != 0) > 5000, "photo studio transparent sticker");
                var tools = ((DockPanel)studio.Content).Children.OfType<WrapPanel>().Last();
                void StudioButton(string label) => tools.Children.OfType<Button>().Single(b => (string)b.Content == label)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                StudioButton("Next pose");
                await Task.Delay(90);
                var newPose = new byte[photoPixels.Length];
                studio.RenderPicture().CopyPixels(newPose, studioImage.PixelWidth * 4, 0);
                Check(!photoPixels.SequenceEqual(newPose), "changing a sticker pose changes the exported portrait");
                StudioButton("Flip");
                StudioButton("Add pet");
                StudioButton("Remove");
                Check(tools.Children.OfType<Slider>().Single().Maximum == 140, "sticker editor supports oversized stickers");
                Check(!window.DropPaper.IsVisible, "file drop receipt leaves without intervention");
                string studioSource = PetPhoto.SavePng(Path.GetTempPath(), new CroppedBitmap(studioImage, new Int32Rect(0,0,320,210)));
                try
                {
                    await studio.LoadImage(studioSource);
                    using var unlocked = File.Open(studioSource, FileMode.Open, FileAccess.Read, FileShare.None);
                    Check(studio.AllowDrop && studio.RenderPicture().PixelWidth == 320 && studio.RenderPicture().PixelHeight == 210,
                        "studio loads a dropped picture at original size and releases the source file");
                }
                finally { File.Delete(studioSource); }
                studio.BackgroundImage(studioImage);
                Check(studio.RenderPicture().PixelWidth == 1280, "photo studio preserves background dimensions");
                studio.Close();
                window.Actor.Anchor = new Point(window.Actor.WorkArea.Left + 350, window.Actor.WorkArea.Bottom);
                window.Actor.WaitForSnack(300);
                Choose(photos, "Save group photo");
                for (int i = 0; i < 420 && window.Actor.PosingForPhoto && !app.Windows.OfType<PhotoFinder>().Any(); i++) await Task.Delay(50);
                Check(app.Windows.OfType<PhotoFinder>().Any(), "group photo gathered before its twenty-second timeout: " + window.Actor.Activity + " / " + window.PhotoAbortReason);
                var finder = app.Windows.OfType<PhotoFinder>().Single();
                Check(!finder.IsHitTestVisible && !finder.ShowActivated && finder.IsVisible, "group photo finder passes through clicks");
                for (int i = 0; i < 100 && !app.Windows.OfType<Window>().Any(w => w.Title == "Saved photo"); i++) await Task.Delay(60);
                var previewCard = app.Windows.OfType<Window>().Single(w => w.Title == "Saved photo");
                var shot = (StackPanel)previewCard.Content;
                string savedPath = Path.Combine(AppContext.BaseDirectory, "photos", shot.Children.OfType<TextBlock>().Single().Text);
                Check(!finder.IsVisible && !previewCard.ShowActivated && File.Exists(savedPath) &&
                    shot.Children.OfType<Image>().Single().Source is BitmapSource { IsFrozen: true },
                    "group shot saves a transparent PNG and opens a non-activating preview");
                previewCard.Close();
                File.Delete(savedPath);
                for (int i = 0; i < 55 && window.Actor.PosingForPhoto; i++) await Task.Delay(50);
                Check(!window.Actor.PosingForPhoto, "group pose ends without leaving a pet stuck");
                var toss = Sub(treats, "Toss a cookie");
                toss.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Task.Delay(100);
                var cookie = app.Windows.OfType<CookieWindow>().Single();
                Check(cookie.IsVisible && cookie.ActualWidth > 10, "interactive cookie window");
                Choose(treats, "Toss a cookie");
                Check(app.Windows.OfType<CookieWindow>().Count() == 2, "tossing twice keeps two independent loose cookies");
                foreach (var loose in app.Windows.OfType<CookieWindow>().ToArray()) loose.Close();
                var spillArea = window.Actor.WorkArea;
                MainWindow.DropCookieAt(spillArea, 1, new Point(spillArea.Left + 70, spillArea.Top + 100));
                var spill = app.Windows.OfType<CookieHeapWindow>().Single();
                Check(spill.Heap.Count == 1 && spill.Top <= spillArea.Top + 100, "hand-dropped cookie starts at pointer height");
                spill.Close();
                Check(PetSettings.Load().Places.Count > 0 && PetSettings.Load().Places[0].Accessory == "beanie",
                    "profile records position and accessory");
                var stage = new StageWindow(window, Path.Combine(AppContext.BaseDirectory, "assets", "NeuroPet"), true);
                var area = SystemParameters.WorkArea;
                stage.Present(area, new Point(area.Left + area.Width / 2, area.Bottom), 1, 0.25, true,
                    new StageWords(new SongPlayer(), new PetSettings(), "Eviling", null, false,
                        new TimedCaptions.Line(0, 1, .7, "Stage check"), null));
                await Task.Delay(250);
                Check(stage.IsVisible && !stage.IsHitTestVisible && !stage.IsActive, "non-activating stage window");
                TestWindowLayering(window, stage);
                stage.Close();
                await TestStage(window, app);
                await TestTapBursts(window, app);
                var chatItem = window.ContextMenu.Items.OfType<MenuItem>().Single(i => i.Header.ToString()!.StartsWith("Chat and commands"));
                chatItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var chat = app.Windows.OfType<OfflineChatWindow>().Single();
                var panel = (DockPanel)chat.Content;
                var input = panel.Children.OfType<DockPanel>().Single();
                input.Children.OfType<TextBox>().Single().Text = "dance together";
                input.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(panel.Children.OfType<TextBox>().Single().Text.Contains("Everyone, dance!"), "offline chat dispatch");
                Choose(Sub(window.ContextMenu, "Chat options"), "Manage memories...");
                var memories = app.Windows.OfType<Window>().Single(w => w.Title == "Manage memories");
                var memoryPanel = (DockPanel)memories.Content;
                var factsList = memoryPanel.Children.OfType<ListBox>().Single();
                input.Children.OfType<TextBox>().Single().Text = "remember that the test plant is green";
                input.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var testNote = factsList.Items.OfType<ListBoxItem>().Single(i => i.Content is TextBlock t && t.Text.Contains("test plant"));
                Check(Companion.Load().Notes.Contains("the test plant is green"), "memory manager shows new chat notes immediately");
                factsList.SelectedItem = testNote;
                memoryPanel.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!Companion.Load().Notes.Contains("the test plant is green") && !factsList.Items.Contains(testNote),
                    "forget selected removes the note from disk and the live list");
                memories.Close();
                if (original != null) await TestOriginal(original, window, chat);
                chat.Close();
                var preferences = new PetSettings();
                var settings = new SettingsWindow(preferences, new[] { "Eviling" }, _ => { }, false);
                settings.Show();
                Check(settings.FindName("LanguageBox") == null && ((ComboBox)settings.FindName("EngineBox")).Items.Count == 4, "settings window");
                Check(new PetSettings().MicrophoneAccess == MicrophoneConsent.Ask &&
                    settings.FindName("MicAccessBox") is ComboBox { SelectedIndex: 0, IsEnabled: false },
                    "microphone permission defaults to ask and is primary-only");
                Check(!new PetSettings().DesktopDictation &&
                    settings.FindName("DesktopDictationBox") is CheckBox { IsEnabled: false, IsChecked: false },
                    "desktop F8 is separate, primary-only and disabled by default");
                var micWindow = new Window { Content = new StackPanel() };
                var micPanel = (StackPanel)micWindow.Content;
                var micPrompt = new TextBox(); var micStatus = new TextBlock(); var micAccess = new Button();
                micPanel.Children.Add(micPrompt); micPanel.Children.Add(micStatus); micPanel.Children.Add(micAccess);
                var permission = MicrophoneConsent.Ask;
                var fakeCalls = new List<string>();
                int asks = 0;
                Action? shortcut = null, discard = null;
                bool held = false;
                string selectedMicKey = "F8";
                var refreshMic = SpeechServices.BindInput(micWindow, micPrompt, micStatus, micAccess, () => permission, p => permission = p,
                    command => { fakeCalls.Add(command); return 0; }, () => { asks++; return true; },
                    (start, stop) => { shortcut = start; discard = stop; }, () => held, () => selectedMicKey);
                micWindow.Show();
                void Press(System.Windows.Input.Key key) => micWindow.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(micWindow)!,
                    Environment.TickCount, key)
                    { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
                void F8() => Press(System.Windows.Input.Key.F8);
                F8();
                Check(asks == 1 && permission == MicrophoneConsent.Allowed && fakeCalls.Count == 0,
                    "first F8 asks permission but never opens the microphone");
                F8();
                Check(fakeCalls.Any(c => c.StartsWith("record ", StringComparison.Ordinal)), "second explicit F8 starts recording only after permission");
                micAccess.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(permission == MicrophoneConsent.Denied && fakeCalls.Last().StartsWith("close ", StringComparison.Ordinal),
                    "revocation closes and discards an in-progress recording");
                int callsAfterRevoke = fakeCalls.Count;
                F8();
                Check(fakeCalls.Count == callsAfterRevoke && asks == 1, "denied microphone access blocks recording without repeated prompts");
                held = true;
                shortcut!();
                Check(fakeCalls.Count == callsAfterRevoke, "desktop shortcut cannot bypass microphone denial");
                permission = MicrophoneConsent.Allowed;
                held = false;
                shortcut!();
                Check(fakeCalls.Count == callsAfterRevoke, "a released desktop shortcut cannot start recording");
                held = true;
                micWindow.Activate();
                await Task.Delay(120);
                shortcut!();
                Check(fakeCalls.Count > callsAfterRevoke && fakeCalls.Last().StartsWith("record "), "held shortcut starts the foreground chat recorder with consent");
                discard!();
                Check(fakeCalls.Last().StartsWith("close "), "session lock can discard shortcut recording immediately");
                selectedMicKey = "F9";
                refreshMic();
                int beforeAlternate = fakeCalls.Count;
                F8();
                Check(fakeCalls.Count == beforeAlternate && micStatus.Text.Contains("F9"), "old key no longer records after changing the shortcut");
                Press(System.Windows.Input.Key.F9);
                Check(fakeCalls.Last().StartsWith("record ") && fakeCalls.Count > beforeAlternate, "new shortcut records only through the fixture");
                selectedMicKey = "Off";
                refreshMic();
                Check(fakeCalls.Last().StartsWith("close ") && micStatus.Text.Contains("disabled"), "turning shortcut off discards the recording");
                int beforeOff = fakeCalls.Count;
                Press(System.Windows.Input.Key.F9);
                shortcut!();
                Check(fakeCalls.Count == beforeOff, "off disables both local key and desktop shortcut");
                micWindow.Close();
                Check(!settings.DictationKeyBox.IsEnabled && (string)settings.DictationKeyBox.SelectedItem == "F8", "selected key is primary-only and defaults to F8");
                Check(!settings.SpeechEnabledBox.IsEnabled && settings.SpeechEnabledBox.IsChecked == true, "master dialogue is a shared primary-only control");
                Check(!settings.AddressStyleBox.IsEnabled && !settings.CustomAddressBox.IsEnabled && settings.AddressStyleBox.SelectedIndex == 0,
                    "address preferences are shared and old profiles select their remembered nickname");
                Check(settings.FindName("VoiceFallbackBox") is CheckBox { IsChecked: true } &&
                    settings.FindName("VoiceCheckButton") is Button, "voice diagnostics and optional Windows fallback");
                Check(settings.FindName("QuietAppsBox") is TextBox { IsEnabled: false } &&
                    settings.FindName("QuietCpuSlider") is Slider { IsEnabled: false } &&
                    settings.FindName("AutoGpuQuietBox") is CheckBox { IsEnabled: false } &&
                    settings.FindName("QuietGpuSlider") is Slider { IsEnabled: false } &&
                    settings.FindName("QuietRunningAppsBox") is TextBox { IsEnabled: false }, "quiet application rules are primary settings only");
                Check(!settings.LedgesBox.IsEnabled && !settings.ServicePortsBox.IsEnabled &&
                    !settings.FullscreenBox.IsEnabled && settings.Pages.Items.Count == 6, "screen sampling is primary-only and settings are grouped");
                Check(settings.PokeBox.IsChecked == true && settings.SwitchBox.IsChecked == false && !settings.SwitchBox.IsEnabled,
                    "window change detection starts off while physical reactions are available");
                settings.WindowCommentsBox.IsChecked = true;
                settings.SwitchBox.IsChecked = true;
                settings.ExcludeBox.Text = "private project";
                settings.TopicSlider.Value = 40;
                Check(!settings.SongOffersBox.IsEnabled && settings.SongSwayBox.IsEnabled &&
                    settings.GlowSticksBox.IsChecked == true && settings.ShowLampsBox.IsChecked == true,
                    "shared song suggestions and individual stage preferences");
                settings.SongSwayBox.IsChecked = settings.EncoreCardBox.IsChecked = settings.MovingLightsBox.IsChecked = false;
                Check(settings.VoiceVolumeSlider.Value == 80 && !settings.NeoVoiceNames.IsEnabled, "dialogue slider defaults to 80 and NeoTTS names are disabled for Windows");
                settings.EngineBox.SelectedIndex = 2;
                Check(settings.NeoVoiceNames.IsEnabled, "NeoTTS enables the character voice names");
                settings.VoiceVolumeSlider.Value = 35;
                Check(settings.TutelSqueakBox.IsChecked == true, "Tutel squeaks default on when voice is enabled");
                settings.TutelSqueakBox.IsChecked = false;
                settings.NeoNeuronBox.Text = " neuro-test ";
                settings.NeoEvilBox.Text = "evil-test";
                settings.Pages.SelectedIndex = 2;
                settings.CaptionBox.IsChecked = true;
                settings.TextSize.Value = 21;
                settings.TextWidth.Value = 280;
                settings.TextColor.Text = "#FFEEDD";
                settings.FrameModeBox.SelectedIndex = 2;
                settings.SaveSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!preferences.TutelSqueak && preferences.VoiceVolume == 35 && preferences.VoiceEngine == "NeoTTS" && preferences.NeoTtsVoiceNeuron == "neuro-test" && preferences.NeoTtsVoiceEviling == "evil-test", "dialogue volume and custom names saved from Voice settings");
                Check(preferences.WindowComments && preferences.SwitchReactions && preferences.TopicChance == 40 &&
                    preferences.ExcludedTitles == "private project", "window comment opt-in and exclusions round trip");
                Check(!preferences.SongSway && !preferences.EncoreCard && !preferences.MovingLights && preferences.ShowLamps,
                    "separate song, encore card and fixture controls persist");
                Check(preferences.CaptionStyle && preferences.Frames == FrameMode.Original && preferences.BubbleFontSize == 21 &&
                    preferences.TextColor == "#FFEEDD", "save caption and original frame preferences");
                var caption = new PetCaption { Text = "A caption that wraps to more than one line." };
                var frame = new Border { Child = caption };
                caption.Configure(frame, preferences, "Eviling");
                frame.Measure(new Size(360, 320));
                frame.Arrange(new Rect(frame.DesiredSize));
                var captionImage = new RenderTargetBitmap(360, 320, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                captionImage.Render(frame);
                byte[] colors = new byte[360 * 320 * 4];
                captionImage.CopyPixels(colors, 360 * 4, 0);
                Check(frame.Background == System.Windows.Media.Brushes.Transparent && caption.ActualHeight > 35 &&
                    colors.Any(b => b != 0), "wrapped outlined captions draw real pixels over a transparent click target");
                var customSettings = new SettingsWindow(new PetSettings(), new[] { "Eviling" }, _ => { });
                customSettings.Show();
                customSettings.PersonaText.Text = "A friendly detective";
                customSettings.ExamplesText.Text = "Case closed? => Not quite!";
                customSettings.PersonaRole.SelectedItem = "Neuron";
                Check(customSettings.PersonaText.Text == "", "editing a second character uses an independent profile");
                customSettings.PersonaRole.SelectedItem = "Eviling";
                Check(customSettings.PersonaText.Text == "A friendly detective" &&
                    customSettings.ExamplesText.Text.Contains("Not quite!"), "switching roles preserves pending example edits");
                Check(customSettings.SoloBox.IsChecked == false && customSettings.SoloInterval.Value == 45 &&
                    customSettings.WeatherBox.IsChecked == false && customSettings.ScreenBox.Items.Count > 1 &&
                    customSettings.BirthdayCake.IsChecked == true, "shared desktop, celebration and song defaults");
                Check(customSettings.LifeOptions.IsEnabled && customSettings.MaxClonesSlider.Value == 3 &&
                    customSettings.CloneSecondsSlider.Value == 60, "primary behavior controls retain clone defaults");
                customSettings.Close();
                var addPet = Sub(Sub(window.ContextMenu, "Pets"), "Add pet");
                Choose(addPet, "Neuron");
                var neuro = app.Windows.OfType<MainWindow>().Single(w => w != window);
                chatItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var namedChat = app.Windows.OfType<OfflineChatWindow>().Single();
                var namedPanel = (DockPanel)namedChat.Content;
                var namedInput = namedPanel.Children.OfType<DockPanel>().Single();
                void NamedSend(string message)
                {
                    namedInput.Children.OfType<TextBox>().Single().Text = message;
                    namedInput.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                NamedSend("Neuro, follow me");
                Check(neuro.IsFollowingCursor && !window.IsFollowingCursor &&
                    namedPanel.Children.OfType<TextBox>().Single().Text.Contains("Neuron: I'll follow the cursor."),
                    "addressed offline command affects and credits only named pet");
                NamedSend("Neuro, stop following");
                NamedSend("Everyone, follow me");
                Check(neuro.IsFollowingCursor && window.IsFollowingCursor, "explicit group follow targets both pets");
                NamedSend("Everyone, stop following");
                NamedSend("Tutel, dance");
                Check(!neuro.IsFollowingCursor && !window.IsFollowingCursor &&
                    namedPanel.Children.OfType<TextBox>().Single().Text.Contains("Tuteling isn't on the desktop."),
                    "missing named pet is reported without switching targets");
                var namedHistory = namedPanel.Children.OfType<TextBox>().Single();
                NamedSend("Hey, Nuero go to sleep!");
                NamedSend("What's Neuro doing?");
                Check(neuro.Actor.IsAsleep && !window.Actor.IsAsleep && namedHistory.Text.Contains("Neuron: I'm asleep. Zzz..."),
                    "address by typo, then an activity answer from the sleeping pet");
                NamedSend("What are you two doing?");
                Check(namedHistory.Text.Contains("Everyone:") && namedHistory.Text.TrimEnd().EndsWith("Neuron: I'm asleep. Zzz..."),
                    "group activity answer reports both pets without waking them");
                NamedSend("Wake up, Neuro!");
                Check(!neuro.Actor.IsAsleep, "trailing name wakes only that pet");
                NamedSend("Evil wear a party hat");
                Check(PetSettings.Load().Accessory == "party", "chat wardrobe shares the primary accessory setting");
                NamedSend("Everyone, use automatic accessories");
                Check(PetSettings.Load().Accessory == "auto", "group wardrobe restores automatic accessories");
                int eatenBefore = MainWindow.FinishedCookies;
                NamedSend("Everyone, have a cookie");
                Check(window.MealBites == 0 && neuro.MealBites == 0 && MainWindow.FinishedCookies == eatenBefore,
                    "group feeding starts separate meals without counting them early");
                NamedSend("Everyone, sit");
                await Task.Delay(150);
                var dropped = app.Windows.OfType<CookieWindow>().ToList();
                Check(dropped.Count == 2 && dropped.All(c => c.Bites == 0) && MainWindow.FinishedCookies == eatenBefore,
                    "interrupting a group meal drops both untouched cookies without counting them");
                foreach (var piece in dropped) piece.Close();
                void ReadyForCookie(MainWindow pet, double offset)
                {
                    var bounds = window.Actor.WorkArea;
                    pet.Actor.WorkArea = bounds;
                    pet.Actor.Anchor = new Point(bounds.Left + bounds.Width / 2 + offset, bounds.Bottom);
                    pet.Actor.WaitForSnack(bounds.Left + bounds.Width / 2);
                }
                ReadyForCookie(window, -85);
                ReadyForCookie(neuro, 85);
                await Task.Delay(100);
                NamedSend("Neuro, have a cookie");
                NamedSend("Evil, steal Neuro's cookie");
                for (int i = 0; i < 30 && window.MealBites < 0; i++) await Task.Delay(100);
                Check(window.MealBites >= 0 && neuro.MealBites < 0 && MainWindow.FinishedCookies == eatenBefore,
                    "Evil runs to Neuro and takes over her unfinished cookie");
                NamedSend("Evil, sit");
                await Task.Delay(120);
                foreach (var piece in app.Windows.OfType<CookieWindow>().ToList()) piece.Close();
                ReadyForCookie(window, -85);
                ReadyForCookie(neuro, 85);
                NamedSend("Neuro, share your cookie");
                for (int i = 0; i < 60 && window.MealBites < 0; i++) await Task.Delay(100);
                Check(window.MealBites >= 2 && neuro.MealBites >= 2, "shared half flies to its intended recipient");
                for (int i = 0; i < 100 && (window.MealBites >= 0 || neuro.MealBites >= 0); i++) await Task.Delay(100);
                Check(MainWindow.FinishedCookies == eatenBefore + 2, "each completed portion counted exactly once");
                namedChat.Close();
                Check(window.SeekPartner("AskForHugs", false), "asking for hugs starts a two-pet approach");
                Choose(neuro.ContextMenu, "Pause animation");
                Check(window.Sprite.IsVisible && neuro.Sprite.IsVisible, "pausing the approaching pet leaves both visible");
                Choose(neuro.ContextMenu, "Resume animation");
                Choose(rps, "Pets play for cookies");
                Check(window.HasPendingRps && neuro.HasPendingRps, "two pets share the active RPS wager");
                Choose(neuro.ContextMenu, "Pause animation");
                Check(!window.HasPendingRps && !neuro.HasPendingRps, "pausing either player cancels both sides of a wager");
                Choose(neuro.ContextMenu, "Resume animation");
                var otherPlay = Sub(neuro.ContextMenu, "Play");
                var photoDir = Path.Combine(AppContext.BaseDirectory, "photos");
                var beforeClips = Directory.GetFiles(photoDir, "Replay-*.gif").ToHashSet();
                Choose(controls, "Performance mode");
                Choose(controls, "Performance mode"); // clear all earlier frames
                Choose(otherPlay, "Hug");
                for (int i = 0; i < 600 && window.Sprite.IsVisible; i++) await Task.Delay(40);
                await Task.Delay(360);
                Check(!window.Sprite.IsVisible && neuro.Sprite.IsVisible, "secondary pet owns the shared pose");
                window.TrayMenu!.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                    .Single(item => item.Text == "Tools").DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>()
                    .Single(item => item.Text == "Save replay GIF").PerformClick();
                Choose(otherPlay, "Dance");
                string? clipPath = null;
                for (int i = 0; i < 80 && clipPath == null; i++)
                {
                    await Task.Delay(50);
                    clipPath = Directory.GetFiles(photoDir, "Replay-*.gif").FirstOrDefault(p => !beforeClips.Contains(p));
                }
                Check(clipPath != null, "tray saves replay when primary pet is hidden in a paired animation");
                await Task.Delay(120);
                using (var clipStream = File.OpenRead(clipPath!))
                    Check(new GifBitmapDecoder(clipStream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Count >= 2,
                        "paired replay includes multiple animation frames");
                File.Delete(clipPath!);
                Choose(play, "Hug");
                for (int i = 0; i < 600 && neuro.Sprite.IsVisible; i++) await Task.Delay(40);
                Check(neuro.Sprite.Visibility == Visibility.Hidden && window.Sprite.IsVisible, "paired hug uses shared artwork after approach");
                Choose(play, "Dance");
                await Task.Delay(250);
                Check(((Canvas)neuro.FindName("Sprite")).Visibility == Visibility.Visible, "interrupted hug restores partner");
                Choose(Sub(otherPlay, "Solo actions"), "Transform");
                var originalMenu = neuro.ContextMenu;
                await OpenPetMenu(neuro);
                for (int attempt = 0; attempt < 30 && !PetSettings.Load().AdditionalCharacters.Contains("Weuron"); attempt++) await Task.Delay(100);
                Check(neuro.ContextMenu == originalMenu && originalMenu.IsOpen, "transformation preserves the active menu");
                Check(PetSettings.Load().AdditionalCharacters.Contains("Weuron"), "transformation commits before menu status check");
                Check(((MenuItem)originalMenu.Items[0]).Header as string == "Weuron", "live status follows the transformation");
                originalMenu.IsOpen = false;
                Check(PetSettings.Load().AdditionalCharacters.Contains("Weuron"), "native Neuron to Weuron switch");
                Choose(Sub(neuro.ContextMenu, "Pets"), "Remove this pet");
                Choose(addPet, "Neuron Classic");
                var classic = app.Windows.OfType<MainWindow>().Single(w => w != window);
                var reactionNow = DateTimeOffset.Now.AddSeconds(60);
                Check(window.TryQueueInterjection("Hello!", true, reactionNow, 0, .5) &&
                    window.HasQueuedInterjection && classic.HasQueuedInterjection,
                    "a sister queues an authored interjection after the first line");
                MainWindow.AdvanceInterjection(reactionNow.AddSeconds(1));
                Check(classic.HasQueuedInterjection, "interjection waits for the first line");
                MainWindow.AdvanceInterjection(reactionNow.AddSeconds(6));
                Check(!classic.HasQueuedInterjection && ((System.Windows.FrameworkElement)classic.FindName("Bubble")).Visibility == Visibility.Visible,
                    "sister displays the scheduled local reply");
                Choose(Sub(play, "Play together"), "Neuro and Evil banter");
                Check(window.HasConversation && classic.HasConversation, "Classic Neuron can banter with Evil");
                await Task.Delay(1250);
                Check(window.HasConversation && classic.HasConversation, "variant conversation remains active after first dialogue tick");
                window.ApplySpeechPreference(false);
                Check(!window.HasConversation && !classic.HasConversation && !window.HasQueuedInterjection && !classic.HasQueuedInterjection, "master speech stops active conversations for every pet");
                Check(!window.TryQueueInterjection("Hello!", true, reactionNow.AddMinutes(2), 0, .5), "disabled speech blocks new unsolicited interjections");
                Choose(Sub(play, "Play together"), "Neuro and Evil banter");
                Check(!window.HasConversation && !classic.HasConversation, "disabled speech prevents a new conversation");
                window.ApplySpeechPreference(true);
                Check(new PetSettings().DialogueBubbles, "restoring master speech does not require changing individual caption settings");
                window.ApplyLifePreference(false);
                Check(!window.LifeEnabled && !classic.LifeEnabled, "life master applies across all pets");
                Choose(Sub(play, "Play together"), "Neuro and Evil banter");
                Check(window.HasConversation && classic.HasConversation, "life off preserves manually requested dialogue");
                window.ApplySpeechPreference(false);
                window.ApplySpeechPreference(true);
                window.ApplyLifePreference(true);
                Check(window.LifeEnabled && classic.LifeEnabled, "life master restores every pet");
                window.ApplyRenderingPreference(false);
                Check(window.RenderIntervalMilliseconds == 40 && classic.RenderIntervalMilliseconds == 40,
                    "smooth renderer off uses 25 fps for primary and extra pets");
                window.ApplyRenderingPreference(true);
                Check(window.RenderIntervalMilliseconds == 16 && classic.RenderIntervalMilliseconds == 16,
                    "restoring smooth renderer updates every pet");
                Choose(Sub(window.ContextMenu, "Pets"), "Manage pets...");
                var savedRoster = app.Windows.OfType<Window>().Single(w => w.Title == "Manage pets");
                var savedPanel = (DockPanel)savedRoster.Content;
                var savedList = savedPanel.Children.OfType<ListBox>().Single();
                savedList.SelectedIndex = 1;
                savedPanel.Children.OfType<WrapPanel>().Single().Children.OfType<Button>()
                    .Single(b => (string)b.Content == "Remove selected").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!PetSettings.Load().AdditionalCharacters.Contains("Neuron Classic") && app.Windows.OfType<MainWindow>().Count() == 1,
                    "roster manager persists removal of a saved extra pet");
                savedRoster.Close();
                if (Environment.GetCommandLineArgs().Contains("--menu-latency"))
                {
                    Choose(Sub(Sub(window.ContextMenu, "Pets"), "Character"), "Eviling Classic");
                    await Task.Delay(400);
                    await TestMenuLatency(window);
                }
                Choose(window.ContextMenu, "Chat and commands");
                var workChat = app.Windows.OfType<OfflineChatWindow>().Single();
                var workForm = ((DockPanel)workChat.Content).Children.OfType<DockPanel>().Single();
                workForm.Children.OfType<TextBox>().Single().Text = "focus for 1 second";
                workForm.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; i < 45 && !app.Windows.OfType<Window>().Any(w => w.Title == "Evil Pet reminder"); i++)
                    await Task.Delay(100);
                var focusCard = app.Windows.OfType<Window>().Single(w => w.Title == "Evil Pet reminder");
                var options = ((StackPanel)focusCard.Content).Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ToArray();
                Check(!focusCard.ShowActivated && options.Select(b => b.Content).SequenceEqual(new[] { "Break 5 min", "Another round", "Done" }),
                    "focus completion presents break, repeat and finish without stealing focus");
                options[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!focusCard.IsVisible && Companion.Load().BreakUntil > DateTimeOffset.Now,
                    "break button closes the card and persists a five-minute break");
                workChat.Close();
                finished = true;
            }
            catch (Exception ex) { uiFailure = ex; Console.WriteLine($"Desktop failure: {ex}"); }
            finally
            {
                window.ContextMenu.IsOpen = false;
                window.TrayMenu?.Close();
                await Dispatcher.Yield(DispatcherPriority.Background);
                app.Shutdown();
            }
        };
        timer.Start();
        app.Run();
        if (concert != null) Check(!window.PollingSong && BeamCache.Bytes == 0, "shutdown during playback releases the player and stage");
        if (uiFailure != null) throw new InvalidOperationException("WPF checks failed.", uiFailure);
        Check(finished, "all UI checks reached completion");
    }
}
