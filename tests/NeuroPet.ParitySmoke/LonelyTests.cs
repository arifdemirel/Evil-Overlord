using System.IO;
using System.Windows;
using NeuroPet.Core;

static partial class Program
{
    private sealed class Dancer(string root, string name, double x) : ILonelyDancer
    {
        public Mascot Pet { get; } = new(new Rect(0, 0, 1200, 800), Path.Combine(root, "img", name))
            { Anchor = new Point(x, 800), ScanWindows = false };
        public bool Available { get; set; } = true;
        public bool Speaking { get; set; }
        public List<string> Lines { get; } = new();
        public string? Picture => Pet.CurrentFramePair()?.Name;
        public int Rewards { get; private set; }
        public void Say(string category) => Lines.Add(category);
        public void Reward() => Rewards++;
    }

    private static void TestLonely(string root)
    {
        var chat = new Companion();
        string? Ask(string text) => chat.Interpret(text, DateTimeOffset.Now)?.Action;
        Check(Ask("Do the lonely dance!") == "lonely" && Ask("lonely dancing") == "lonely" &&
            Companion.GroupAction("please do the lonely dance")?.Action == "lonely", "English Lonely requests include groups");
        Check(Ask("Someone tell Vedal") == "tellVedal" && Ask("There's a problem with my AI") == "tellVedal" &&
            Ask("Why lonely dance?") != "lonely" && Ask("Don't do the lonely dance") != "lonely" &&
            Ask("sing lonely dance") != "lonely", "Vedal cue and protected song, negative and question prompts");
        var a = new Dancer(root, "Neuron", 600);
        var b = new Dancer(root, "Eviling", 728);
        var t = new Dancer(root, "Tuteling", 496);
        var duplicate = new Dancer(root, "Neuron", 601);
        Dancer[] cast = [a, duplicate, t, b];
        a.Pet.Speed = .5;
        b.Pet.Speed = 2;
        var dance = new LonelyRoutine(a, 1, 0, true);
        bool At(long ms) => dance.Advance(ms, cast);
        Check(At(0) && a.Picture == "lonely_i00" && At(319) && a.Picture == "lonely_i07" &&
            At(320) && a.Picture == "lonely_l00" && At(1279) && a.Picture == "lonely_l23" &&
            At(1280) && a.Picture == "lonely_l00", "eight raised poses then a 24-frame 40 ms turn");
        Check(At(1500) && a.Lines.SequenceEqual(["lonely.vedal"]) && At(6699) && !b.Pet.IsLonely &&
            At(6700) && b.Pet.IsLonely && !t.Pet.IsLonely && !duplicate.Pet.IsLonely,
            "invite the opposite sister after the opening line");
        b.Speaking = true;
        Check(At(6701) && At(7200) && b.Lines.Count == 0 && At(7201) && b.Lines.SequenceEqual(["lonely.what"]) &&
            At(8701) && At(10801) && At(11050) && b.Lines.Count == 1 && At(11051) && b.Lines.Last() == "lonely.join",
            "partner waits for speech with bounded timeout and pause");
        Check(At(11052) && t.Lines.SequenceEqual(["lonely.join"]) && t.Pet.IsLonely &&
            At(11519) && b.Picture?.StartsWith("lonely") == false && At(11520) && b.Picture == "lonely_i00" && t.Picture == "dance_i04",
            "nearby turtle joins and late entrants wait for the next turn");
        Check(At(11840) && a.Picture == "lonely_l00" && b.Picture == a.Picture &&
            At(15847) && b.Picture == a.Picture && t.Picture == "dance_a04" && !a.Pet.LookRight && !b.Pet.LookRight,
            "unequal speeds and dropped frames keep partners in step");
        b.Pet.Frames = FrameMode.Original;
        Check(At(15847) && a.Picture == "lonely_l04" && b.Picture == "lonely_l03", "reduced mode samples every third pose");
        Check(At(20052) && At(20479) && a.Picture == "lonely_l23" && At(20480) && a.Picture == "lonely_i07" &&
            At(20799) && a.Picture == "lonely_i00" && At(20800) && !b.Pet.IsLonely && !t.Pet.IsLonely &&
            !At(20950) && !a.Pet.IsLonely && a.Rewards == 1 && b.Rewards == 1 && t.Rewards == 0,
            "finish the turn, lower together and reward both sisters once");
        b.Pet.Anchor = new Point(40, 600);
        dance = new LonelyRoutine(b, 1, 0, false);
        for (int i = 0; i < 100; i++) b.Pet.Tick(.02);
        Check(At(2000) && b.Pet.Anchor == new Point(90, 800) && At(3500) && b.Lines.Last() == "lonely.start",
            "walk down to a safe floor mark near the monitor edge");
        a.Available = false;
        duplicate.Available = false;
        Check(At(8700) && At(12900) && b.Pet.IsLonely && !At(15000) && !b.Pet.IsLonely && b.Rewards == 1,
            "no available sister completes a solo without a pair bonus");
        a.Available = true;
        dance = new LonelyRoutine(a, 1, 0, false);
        Check(At(0) && At(1500) && At(6700) && b.Pet.IsLonely, "second performance recruits a returning partner");
        b.Pet.DragTo(new Point(440, 440));
        Check(!At(6710) && a.Pet.IsFree && !b.Pet.IsFree && !b.Pet.IsLonely && b.Pet.Anchor == new Point(440, 440),
            "drag cancels the pair without overwriting the new action");
        var classic = new Dancer(root, "Eviling Classic", 400);
        dance = new LonelyRoutine(classic, 1, 0, true);
        Check(At(0) && At(520) && classic.Picture != null && classic.Pet.IsLonely &&
            !dance.Advance(530, cast, true) && classic.Pet.IsFree, "Classic dance fallback and quiet-mode cancellation");
        var runner = new Dancer(root, "Eviling", 100);
        runner.Pet.GatherForPhoto(320);
        runner.Pet.Tick(.04);
        Check(runner.Pet.Anchor.X == 106 && runner.Pet.LookRight, "long photo approach runs by the XML velocity");
        runner.Pet.Tick(.44);
        runner.Pet.Tick(.04);
        Check(runner.Pet.Anchor.X == 174, "group approach switches to walking inside 150 pixels");
        runner.Pet.EndPhoto();
        t.Pet.GatherForPhoto(596);
        t.Pet.Tick(.04);
        Check(t.Pet.Anchor.X == 499, "Tutel takes three steps while catching up");
        t.Pet.EndPhoto();
        var narrow = new Dancer(root, "Neuron", 80);
        narrow.Pet.WorkArea = new Rect(0, 0, 160, 800);
        dance = new LonelyRoutine(narrow, 2, 0, false);
        Check(At(0) && At(1500) && At(6700) && At(10900) && !At(13000) && narrow.Pet.IsFree,
            "oversized characters can finish alone on narrow screens");
        var missed = new Dancer(root, "Neuron", 0);
        dance = new LonelyRoutine(missed, 1, 0, false);
        Check(!At(20001) && missed.Pet.IsFree, "stalled gather releases its actor at timeout");
        var optionPath = Path.GetTempFileName();
        try
        {
            new PetSettings { AutoLonelyDance = false }.Save(optionPath);
            var settings = PetSettings.Load(optionPath);
            Check(!settings.AutoLonelyDance && settings.AutoPlay && settings.AutoSkits,
                "automatic Lonely dance preference saves independently");
        }
        finally { File.Delete(optionPath); }
        var life = new PetLife();
        for (int i = 0; i < 100; i++) life.Tick(50, false, 100);
        life.LimitBoredom(100, 92);
        life.LimitBoredom(100, 48);
        life.LimitBoredom(100, 63);
        Check(life.BoredSeconds == 48 && new PetSettings().AutoLonelyDance, "boredom reductions only lower the meter and spontaneous dance defaults on");
    }
}
