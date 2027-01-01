using NeuroPet.Core.Deployment;

// Run the application updater against the actual files without contacting GitHub.
internal sealed class CandidateCheck(string folder, string version, string repo) : HttpMessageHandler
{
    private int downloads;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        string root = $"https://github.com/{repo}/releases/";
        string file;
        if (request.RequestUri?.AbsoluteUri == root + "latest/download/" + AppRelease.ManifestName)
            file = AppRelease.ManifestName;
        else if (request.RequestUri?.AbsoluteUri == root + $"download/v{version}/" + AppRelease.UpdateName)
        {
            downloads++;
            file = AppRelease.UpdateName;
        }
        else throw new InvalidDataException("Unexpected release URL.");
        return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(folder, file))) });
    }

    public static async Task Verify(string folder, string version, string repo)
    {
        string key = File.ReadAllText("installer/update-public-key.txt").Trim();
        foreach (bool standalone in new[] { false, true })
        {
            using var handler = new CandidateCheck(folder, version, repo);
            using var client = new HttpClient(handler);
            var temp = Directory.CreateTempSubdirectory();
            try
            {
                string app = temp.CreateSubdirectory("app").FullName;
                var current = new AppRelease(repo, key, version, app, client, standalone);
                var previous = new AppRelease(repo, key, "1.0.0", app, client, standalone);
                if (await current.FindLatest(default) != null || (await previous.FindLatest(default))?.Version != version ||
                    handler.downloads != 0 || previous.Pending)
                    throw new InvalidDataException("Expected a manual download offer only.");
                if (await previous.CheckAndStage(default, version) != version || !previous.Pending || handler.downloads != 1)
                    throw new InvalidDataException("Update staging failed.");
                var files = Directory.GetFiles(AppRelease.UpdateDirectory(app, standalone)).Select(Path.GetFileName).ToHashSet();
                IEnumerable<string> expected = standalone ? ["NeuroPet.App.dll", "NeuroPet.Core.dll"] : AppRelease.Files;
                if (!files.SetEquals(expected.Concat(["sha256.json", "ready.txt", "update.lock"])))
                    throw new InvalidDataException("Wrong staged files.");
                Console.WriteLine($"Verified manual offer, signed package and staging for {(standalone ? "standalone" : "portable")} v{version}.");
            }
            finally { temp.Delete(true); }
        }
    }
}
