// Temporary Windows executable used only inside the updater smoke fixture.
using System;
using System.IO;
using System.Threading;

internal static class StartupProbe
{
    public static int Main()
    {
        var token = Environment.GetEnvironmentVariable("EVILPET_STARTUP_CHECK");
        if (String.IsNullOrEmpty(token)) return 2;
        if (File.Exists("fail.txt")) return 1;
        bool stall = File.Exists("stall.txt");
        using (var pulse = EventWaitHandle.OpenExisting(@"Local\EvilPet.Startup." + token))
        {
            pulse.Set();
            for (int i = 0; i < 52; i++)
            {
                Thread.Sleep(250);
                if (!stall) pulse.Set();
            }
        }
        return 0;
    }
}
