using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace NeuroPet.App;

// The updater's first launch after installing a release supplies an event identifier.
// An input-priority tick confirms that the main window can actually process messages.
internal static class StartupCheck
{
    internal const string Variable = "EVILPET_STARTUP_CHECK";
    internal static string EventName(Guid id) => @"Local\EvilPet.Startup." + id.ToString("N");

    internal static void Attach(Window window)
    {
        string? token = Environment.GetEnvironmentVariable(Variable);
        if (token == null) return;
        Environment.SetEnvironmentVariable(Variable, null);
        if (!Guid.TryParseExact(token, "N", out var id)) return;
        EventWaitHandle signal;
        try { signal = EventWaitHandle.OpenExisting(EventName(id)); }
        catch (Exception e) when (e is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or System.IO.IOException)
        { return; }

        var elapsed = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Input, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
        void Close(object? sender, EventArgs args)
        {
            timer.Stop();
            window.Closed -= Close;
            signal.Dispose();
        }
        timer.Tick += (_, _) =>
        {
            if (elapsed.Elapsed.TotalSeconds > 15) Close(null, EventArgs.Empty);
            else if (window.IsLoaded) signal.Set();
        };
        window.Closed += Close;
        timer.Start();
    }
}
