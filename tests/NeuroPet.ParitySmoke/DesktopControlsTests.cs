using System.IO;
using System.Windows;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static void TestDesktopControls(string root)
    {
        var settings = new PetSettings();
        Check(!settings.ClickThrough && !settings.SitInWindows && settings.RemindersEnabled &&
            settings.CanChime(false) && !settings.CanChime(true), "desktop defaults preserve mouse access and gate alert sounds");
        settings.Muted = true;
        Check(!settings.CanChime(false), "global mute takes precedence over reminder sounds");
        settings.Muted = false;
        settings.ChoosePetsOnStartup = settings.GameMode = settings.SmoothScaling = true;
        settings.Character = "Removed";
        settings.AdditionalCharacters = ["neuron", "Eviling", "Neuron"];
        Check(settings.StartupRoster(["Eviling", "Neuron"]).SequenceEqual(["Neuron", "Eviling", "Neuron"]),
            "startup chooser preserves duplicates, skips missing artwork and restores pack capitalization");
        Check(settings.StartupRoster(["Tuteling"]).SequenceEqual(["Tuteling"]) && settings.StartupRoster([]).Count == 0,
            "startup chooser falls back only to installed characters");
        settings.ClickThrough = settings.SitInWindows = true;
        settings.RemindersEnabled = settings.RemindSound = false;
        var file = Path.GetTempFileName();
        try
        {
            var legacy = new PetSettings { Character = "Vedaling", AdditionalCharacters = ["Neuron", "vedaling", "Weuron"] };
            legacy.Places = [new("Vedaling", "", .1, .5, "auto", true), new("Neuron", "", .2, .5, "auto", true),
                new("vedaling", "", .3, .5, "auto", true), new("Weuron", "", .4, .5, "auto", true)];
            legacy.Save(file);
            var restored = PetSettings.Load(file);
            Check(restored.Character == "Eviling" && restored.AdditionalCharacters.SequenceEqual(["Neuron", "Weuron"]) &&
                restored.Places.Select(p => p.Character).SequenceEqual(["Eviling", "Neuron", "Weuron"]) &&
                restored.Places.Select(p => p.X).SequenceEqual([.1, .2, .4]),
                "older profiles replace the retired primary and preserve the other pets' positions");
            settings.Save(file);
            settings = PetSettings.Load(file);
            Check(settings.ChoosePetsOnStartup && settings.GameMode && settings.SmoothScaling,
                "chooser, game mode and scaling filter persist");
            Check(settings.ClickThrough && settings.SitInWindows && !settings.SitOnUi && !settings.RemindersEnabled &&
                !settings.CanChime(false), "desktop preferences round trip independently");
        }
        finally { File.Delete(file); }

        var dialog = new SettingsWindow(settings, ["Eviling", "Neuron"], _ => { });
        try
        {
            Check(dialog.CatalogBox.IsEnabled && dialog.CatalogBox.IsChecked == false && dialog.CleanupBox.IsEnabled,
                "primary music settings offer optional catalog lookup and local copy cleanup");
            Check(dialog.OllamaGroup.IsEnabled && dialog.TextMinutesBox.Text == "3" && dialog.VisionMinutesBox.Text == "1" &&
                dialog.TextGpuBox.IsChecked == false && dialog.VisionGpuBox.IsChecked == true && dialog.OllamaPort.Text == "",
                "primary Ollama controls preserve Java resource defaults and automatic local port");
            Check(!dialog.IsVisible && dialog.ChoosePetsBox.IsChecked == true && dialog.SmoothScaleBox.SelectedIndex == 1 &&
                dialog.RemindersBox.IsChecked == false && dialog.ChimeBox.IsChecked == false,
                "offscreen WPF settings reflect persisted startup, render and reminder controls");
            Check(dialog.WindowEdgesBox.IsChecked == true && dialog.LedgesBox.IsChecked == false,
                "windowed ledge preference does not enable foreground sampling");
        }
        finally { dialog.Close(); }
        var secondary = new SettingsWindow(settings, ["Eviling", "Neuron"], _ => { }, false);
        try
        {
            Check(!secondary.CatalogBox.IsEnabled && !secondary.CleanupBox.IsEnabled,
                "only the primary pet can change catalog and automatic cleanup preferences");
            Check(!secondary.OllamaGroup.IsEnabled, "secondary pet cannot change shared model resource settings");
            Check(!secondary.ChoosePetsBox.IsEnabled && !secondary.WindowEdgesBox.IsEnabled &&
                !secondary.RemindersBox.IsEnabled && !secondary.ChimeBox.IsEnabled && !secondary.DetectBusyBox.IsEnabled &&
                !secondary.CheckAppsBox.IsEnabled && !secondary.CheckPortsBox.IsEnabled && secondary.SmoothScaleBox.IsEnabled,
                "secondary pet cannot change shared settings or expand capture permissions");
        }
        finally { secondary.Close(); }

        settings.QuietRunningApplications = "Render.exe, blender";
        settings.QuietApplications = "OBS64, render";
        settings.IgnoredBusyApps = "RENDER.EXE";
        settings.QuietServicePorts = "8188";
        Check(QuietRules.EnabledApps(settings, false).SequenceEqual(["blender"]) &&
            QuietRules.EnabledApps(settings, true).SequenceEqual(["OBS64"]), "per-app quiet exclusions apply to both lists");
        settings.CheckBusyApps = false;
        Check(QuietRules.EnabledApps(settings, true).Length == 0 && QuietRules.EnabledPorts(settings).Single() == 8188,
            "app quiet rules can be disabled independently of service ports");
        settings.CheckBusyApps = true;
        settings.CheckBusyPorts = false;
        Check(QuietRules.EnabledPorts(settings).Length == 0 && QuietRules.EnabledApps(settings, false).Length == 1,
            "disabled service rule leaves the app list intact");
        settings.CheckBusyPorts = true;
        settings.DetectBusy = false;
        Check(QuietRules.EnabledPorts(settings).Length == 0 && QuietRules.EnabledApps(settings, false).Length == 0 &&
            settings.QuietServicePorts == "8188" && settings.QuietRunningApplications.Contains("Render"),
            "master quiet rule switch suspends checks without losing preferences");

        var now = DateTimeOffset.Now;
        var memory = new Companion();
        Check(memory.Interpret("remind me in 10 minutes to stretch", now, profile: settings)?.Argument.Contains("Settings") == true &&
            memory.Reminders.Count == 0, "disabled reminder requests explain where to re-enable");
        memory.Reminders.Add(new(now, "once"));
        memory.Reminders.Add(new(now, "repeat", "interval", 600));
        int fired = 0;
        Check(!memory.TakeDue(now, _ => fired++, remindersEnabled: false).Any() && fired == 0 &&
            memory.Reminders.Single().Due == now.AddMinutes(10) && !memory.CanSnooze(now),
            "disabled reminders skip once and advance series without a snooze");
        Check(memory.TakeDue(now.AddMinutes(10), _ => fired++).Count() == 1 && fired == 1,
            "re-enabling reminders delivers the next recurring occurrence once");
        memory.Interpret("focus for 5 minutes", now, profile: settings);
        Check(memory.TakeDue(now.AddMinutes(5), remindersEnabled: false).Count() == 1 && memory.FocusPrompt == "work",
            "focus remains available without scheduled reminders");
        memory.Interpret("focus for 25 minutes", now);
        memory.QuietUntil = now.AddHours(1);
        memory.Interpret("you can talk again", now.AddMinutes(3));
        Check(memory.FocusUntil == null && !memory.Silent(now) && memory.FocusPrompt == "",
            "permission to speak ends quiet and focus together");
        var hide = memory.Interpret("play hide and seek", now);
        Check(hide?.HideTogether(false) == true && !hide.HideTogether(true) &&
            Companion.GroupAction("go hide")?.HideTogether(true) == true, "hide defaults to all pets unless addressed");

        var work = new Rect(-1280, 0, 1280, 900);
        bool Accept(string title, Rect box, string cls = "Chrome_WidgetWin_1") =>
            LedgeDetector.EligibleSmallWindow(title, cls, box, work);
        var frame = new Rect(-1100, 50, 750, 450);
        Check(Accept("Videos - Google Chrome", frame) && Accept("News - Mozilla Firefox", frame, "MozillaWindowClass"),
            "eligible visible browsers on a left monitor");
        Check(!Accept("Banking - Google Chrome", frame) && !Accept("Videos - Google Chrome", frame, "Notepad") &&
            !Accept("Document - Code", frame) && !Accept("Discord", new Rect(-1200, 0, 419, 300)) &&
            !Accept("Discord", new Rect(-380, 0, 420, 300)), "small windows reject private, work, tiny and clipped frames");
        Check(!LedgeDetector.EligibleSmallWindow("Game", "UnityWndClass", frame, work) &&
            LedgeDetector.EligibleSmallWindow("Game", "UnityWndClass", frame, work, null, true) &&
            LedgeDetector.EligibleSmallWindow("Player", "Other", frame, work, "desktop.video") &&
            !LedgeDetector.EligibleSmallWindow("Password", "UnityWndClass", frame, work, "desktop.video", true),
            "games require separate permission and private titles override app categories");
        var pet = new Mascot(work, Path.Combine(root, "img", "Eviling Classic")) { ScanWindows = false };
        pet.SetLedges([new Rect(-950, 200, 270, 135)]);
        Check(pet.JumpToLedge(), "jump to a left monitor ledge");
        for (int i = 0; i < 25; i++) pet.Tick(.04);
        var before = pet.Anchor;
        pet.SetLedges([new Rect(-620, 420, 270, 135)], new Vector(330, 250));
        Check(pet.IsOnLedge && pet.Anchor == before + new Vector(330, 220),
            "perched pet tracks a window move and page scroll in the same sample");
        pet.SetLedges(null);
        pet.Tick(.05);
        Check(!pet.IsOnLedge && !pet.CurrentOnGround, "perch disappears on loss of window eligibility");
    }
}
