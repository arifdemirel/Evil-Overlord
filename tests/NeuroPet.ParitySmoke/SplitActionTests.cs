using System.IO;
using System.Windows;
using NeuroPet.Core;
using NeuroPet.Core.Actions;
using NeuroPet.Core.Image;

static partial class Program
{
    private static void TestSplitActions(string root)
    {
        TestEffectPack(root);
        var node = System.Xml.Linq.XElement.Parse("<Action Class='com.group_finity.mascot.action.Breed' BornTransient='true' BornBehavior='Walk' BornX='20' BornY='-10'/>");
        var effect = TransientBirth.Read(node);
        Check(effect != null && CloneBirth.Read(node) == null &&
            effect.Position(new Point(200, 300), true, 1.5) == new Point(170, 285) &&
            effect.Position(new Point(200, 300), false, 1.5) == new Point(230, 285),
            "transient effects mirror the pack offset without creating a roster entry");
        var animation = effect!.Resolve(Path.Combine(root, "img", "Eviling"), FrameMode.Smooth);
        Check(animation is { Seconds: > 0 } && animation.At(0).ReadyFrame(false) != null,
            "temporary pack effect resolves and decodes a local XML action");
        var script = System.Xml.Linq.XElement.Parse("""
            <ActionList>
                <Action Name="Spark" Type="Sequence">
                    <ActionReference Name="Fly" Duration="5"/>
                    <Action Type="Select">
                        <ActionReference Name="Fly" Condition="${mascot.lookRight}"/>
                        <ActionReference Name="Stay"/>
                    </Action>
                </Action>
                <Action Name="Fly"><Animation>
                    <Pose Image="/shime1.png" Duration="2" Velocity="2,-1" ImageAnchor="10,20"/>
                </Animation></Action>
                <Action Name="Stay"><Animation>
                    <Pose Image="/shime1.png" Duration="3" ImageAnchor="7,18"/>
                </Animation></Action>
                <Action Name="Loop" Type="Sequence"><ActionReference Name="Loop"/></Action>
                <Action Name="Long" Type="Sequence"><ActionReference Name="Fly" Duration="2147483647"/></Action>
            </ActionList>
            """).Elements().ToDictionary(x => x.Attribute("Name")!.Value);
        TransientClip? Clip(string name, bool right = false) =>
            TransientClip.Compile(Path.Combine(root, "img", "Eviling"), script, name, right);
        var left = Clip("Spark");
        var right = Clip("Spark", true);
        Check(left?.Seconds == 8 / 25d && right?.Seconds == 7 / 25d,
            "effect references repeat to duration and select the facing branch");
        Check(left!.TopLeft(new Point(50,100), .20, false, 2, 128, 128) == new Point(56,54) &&
            right!.TopLeft(new Point(50,100), .20, true, 1, 128, 128) == new Point(-78,75),
            "effect motion and mirrored image anchors carry across sequence boundaries");
        Check(Clip("Loop") == null && Clip("Long")?.Seconds == 30,
            "circular and overlong effect scripts are bounded");
        node.SetAttributeValue("BornMascot", "../Other");
        Check(TransientBirth.Read(node) == null, "pack effect cannot select a parent path");
        node.SetAttributeValue("BornMascot", "Neuron");
        node.SetAttributeValue("BornTransient", "false");
        Check(TransientBirth.Read(node) == null, "regular births cannot become effects");
        var temp = Directory.CreateTempSubdirectory("EvilPet-effect-");
        var config = temp.CreateSubdirectory("conf");
        string xml = Path.Combine(config.FullName, "actions.xml");
        string sprite = Path.Combine(temp.FullName, "shime1.png");
        try
        {
            File.Copy(Path.Combine(root, "img", "Eviling", "shime1.png"), sprite);
            File.WriteAllText(xml, """
                <Mascot><ActionList>
                    <Action Name="Cue" Class="com.group_finity.mascot.action.Breed" BornBehavior="Spark" BornTransient="true">
                        <Animation><Pose Image="/shime1.png" Duration="3"/></Animation>
                    </Action>
                    <Action Name="Spark" Type="Sequence"><ActionReference Name="Flash" Duration="5"/></Action>
                    <Action Name="Flash"><Animation><Pose Image="/shime1.png" Duration="2"/></Animation></Action>
                </ActionList></Mascot>
                """);
            var cue = FrameSet.LoadActions(temp.FullName, "Cue")["Cue"];
            var actor = Make("Eviling");
            actor.Speed = 1;
            var cues = new List<TransientBirth>();
            actor.EmitEffect = cues.Add;
            var performance = new PerformAction(cue, 1);
            performance.Tick(.08, actor, actor);
            Check(cues.Count == 0 && cue.Birth == null, "an unfinished transient cue never creates a pet");
            performance.Tick(.08, actor, actor);
            performance.Tick(.20, actor, actor);
            var clip = cues.Single().Resolve(temp.FullName, FrameMode.Smooth);
            Check(clip?.Seconds == .2 && clip.At(.16).ReadyFrame(true) != null,
                "an XML performance emits one decoded transient sequence across skipped frames");
        }
        finally
        {
            File.Delete(xml);
            File.Delete(sprite);
            config.Delete();
            temp.Delete();
        }
        var now = DateTimeOffset.UnixEpoch;
        var settings = new PetSettings();
        Check(CloneVisit.Mode(settings, false, 2, 5) == CloneMode.Temporary &&
            CloneVisit.Mode(settings, false, 3, 5) == CloneMode.Full &&
            CloneVisit.Mode(settings, true, 1, 2) == CloneMode.AlreadyClone, "temporary limits count only visits and prohibit recursive splits");
        settings.TemporaryClones = false;
        Check(CloneVisit.Mode(settings, false, 0, 0) == CloneMode.Disabled, "turning temporary clones off does not silently save new pets");
        settings.KeepSplits = true;
        Check(CloneVisit.Mode(settings, false, 0, 1) == CloneMode.Saved && CloneVisit.Mode(settings, false, 0, 3) == CloneMode.Full,
            "opt-in saved split mode counts existing additional pets");
        settings.TemporaryClones = true;
        Check(CloneVisit.Mode(settings, false, 0, 3) == CloneMode.Temporary, "temporary mode takes precedence");
        var visit = new CloneVisit(now, 60, true, false);
        visit.UpdateLifetime(30);
        Check(visit.Expires == now.AddSeconds(30), "editing a visit lifetime uses the original birth time");
        visit.Recall(now.AddSeconds(8));
        visit.UpdateLifetime(500);
        Check(visit.Expires == now.AddSeconds(8), "longer lifetime cannot undo a recall");
        var friendly = new CloneVisit(now, 60, false, false, 98);
        friendly.AdjustAffinity(4);
        Check(friendly.Affinity == 100 && friendly.TransferGain() == 0, "clone affection starts at the original value and stays local during a visit");
        friendly.BeginExit(0, false);
        friendly.FinishExit(450, true, false);
        Check(friendly.TransferGain() == 0, "an interrupted goodbye keeps the reward with the clone");
        friendly.BeginExit(600, false);
        Check(friendly.FinishExit(1600, false, false) && friendly.TransferGain() == 2 && friendly.TransferGain() == 0,
            "completed fade returns only the capped gain once");
        var grumpy = new CloneVisit(now, 60, false, false, 40);
        grumpy.AdjustAffinity(-2);
        grumpy.BeginExit(1000,false);
        Check(grumpy.FinishExit(2000,false,false) && grumpy.Affinity == 38 && grumpy.TransferGain() == 0,
            "a negative visit never reduces the original's affection");
        var chat = new Companion();
        PetCommand? Ask(string text) => chat.Interpret(text, now);
        Check(Ask("fake split please") == new PetCommand("skit","NewClone") &&
            Ask("please pull up a clone") == new PetCommand("skit","PullUpShimeji") &&
            Ask("taunt and fake split")?.Argument == "FrickOffAndDisappear" &&
            Ask("clone invasion")?.Argument == "SacrificeForInvasion", "English solo tricks and clone moves have separate commands");
        Check(Companion.GroupAction("clone")?.Action == "clone" && Companion.GroupAction("recall clones")?.Action == "recall" &&
            Ask("do not clone")?.Action != "clone", "group requests select a split once and respect negation");
        Mascot Make(string name, FrameMode mode = FrameMode.Smooth) =>
            new(new Rect(-1200, -300, 1200, 1000), Path.Combine(root, "img", name), mode)
                { ScanWindows = false, Anchor = new Point(-600,700), LookRight = true };
        static void Finish(Mascot pet)
        {
            for (int i = 0; i < 1000 && pet.Skit != null; i++) pet.Tick(.02);
            Check(pet.Skit == null, pet.CharacterName + " sequence finishes without needing a window callback");
        }
        var births = new List<CloneBirth>();
        foreach (var mode in Enum.GetValues<FrameMode>())
        {
            var evil = Make("Eviling", mode);
            Check(!evil.CreatesClone("Divide1") && evil.CreatesClone("PullUpShimeji1") &&
                evil.CreatesClone("TheUltimateDivide") && evil.CreatesClone("BeginDivides"), mode + " distinguishes Breed and Animate from XML");
            Check(evil.BeginSkit("FrickOffAndDisappear","FrickYouAction",1,births.Add), "taunt can begin with no clone slots");
            evil.CancelSplit();
            Check(evil.Skit == "FrickOffAndDisappear", "recall leaves solo tricks alone");
            Finish(evil);
            Check(births.Count == 0 && !evil.LookRight && evil.Anchor.X == -584, mode + " fake split turns without creating a second pet");
        }
        foreach (var (name, move, clip, x, y) in new[]
        {
            ("Neuron","SplitIntoTwo","Divide1",-16,0), ("Weuron","SplitIntoTwo","Divide1",64,0),
            ("Neuron","Gymbag","PullUpShimeji1",32,32), ("Weuron","Potion","PullUpShimeji1",-32,32),
            ("Eviling","PullUpShimeji","PullUpShimeji1",32,32)
        })
        {
            births.Clear();
            var pet = Make(name);
            Check(!pet.BeginSkit(move,clip,1,null) && pet.BeginSkit(move,clip,1,births.Add), name + " reserves a real spawn callback for " + move);
            pet.Tick(.2);
            Check(births.Count == 0 && pet.Skit == move, "no birth before the spawning pose finishes");
            Finish(pet);
            Check(births.SequenceEqual([new CloneBirth(x,y,y != 0)]), name + " produces exactly one " + move + " child from the XML offset");
        }
        births.Clear();
        var parent = Make("Eviling");
        parent.BeginSkit("PullUpShimeji","PullUpShimeji1",1,births.Add);
        parent.Tick(.1);
        parent.DragTo(new Point(-200,400));
        parent.Tick(10);
        Check(births.Count == 0 && parent.Skit == null && parent.Anchor.Y == 400, "dragging drops pending birth and movement");
        var burst = Make("Eviling");
        burst.BeginSkit("SacrificeForInvasion","TheUltimateDivide",1,births.Add);
        Finish(burst);
        Check(births.Count == 9 && births.All(b => b == new CloneBirth(-16,-96,false)) &&
            burst.Anchor == new Point(-616,604), "the nine distinct invasion beats finish with one offset");
        births.Clear();
        burst = Make("Eviling");
        burst.BeginSkit("SacrificeForInvasion","TheUltimateDivide",1,births.Add);
        for (int i = 0; i < 150 && births.Count < 2; i++) burst.Tick(.04);
        burst.CancelSplit();
        burst.Tick(.1);
        Check(births.Count == 2 && burst.IsFree && burst.Anchor == new Point(-600,700), "recall cancels remaining invasion births and offset");
        var pending = new SplitRequest("PullUpShimeji", "Eviling", CloneMode.Temporary, 500);
        Check(!pending.Due(799) && pending.Due(800) && !pending.Due(810) && pending.Due(1100),
            "deferred splits retry at 300 millisecond intervals");
        Check(!pending.Expired(18499, "Eviling", CloneMode.Temporary) && pending.Expired(18500,"Eviling",CloneMode.Temporary) &&
            pending.Expired(1000,"Neuron",CloneMode.Temporary) && pending.Expired(1000,"Eviling",CloneMode.Saved) &&
            pending.Expired(1000,"Eviling",CloneMode.Full), "a timeout, transformation, mode change or full roster ends a deferred split");
        var shelf = Make("Eviling");
        shelf.SetLedges([new Rect(-900,200,600,140)]);
        shelf.Anchor = new Point(-700,200);
        Check(shelf.DescendForSplit(true) && shelf.Anchor.Y > 200, "pull-up request starts a descent from a window");
        for (int i=0; i<160 && shelf.Anchor.Y < 700; i++) shelf.Tick(.04);
        Check(shelf.Anchor.Y == 700 && shelf.CheckLanding() == Mascot.DropResult.Pending,
            "a split descent lands without registering a throw");
        var ledge = Make("Neuron");
        ledge.SetLedges([new Rect(-900,200,600,140)]);
        ledge.Anchor = new Point(-700,200);
        Check(!ledge.BeginSkit("Gymbag","PullUpShimeji1",1,births.Add) &&
            ledge.BeginSkit("SplitIntoTwo","Divide1",1,births.Add), "pull-ups require the desktop floor while ordinary splits allow window tops");
        ledge.SetLedges([new Rect(-895,225,600,140)]);
        ledge.Tick(.04);
        Check(ledge.Skit != null && ledge.Anchor == new Point(-695,225), "a split follows a scrolling ledge with a small lateral correction");
        ledge.SetLedges([]);
        ledge.Tick(.04);
        Check(ledge.Skit == null && births.Count == 2, "lost ledge cancels a pending split");
        var shifted = Make("Neuron");
        shifted.SetLedges([new Rect(-900,200,600,140)]);
        shifted.Anchor = new Point(-700,200);
        shifted.BeginSkit("SplitIntoTwo","Divide1",1,births.Add);
        shifted.SetLedges([new Rect(-850,225,600,140)]);
        shifted.Tick(.04);
        Check(shifted.Skit == null && shifted.Anchor.X == -700 && births.Count == 2,
            "a replacement panel must not pull a splitting pet across the desktop");
        var jump = Make("Eviling");
        jump.LookRight = false;
        jump.SurpriseJump();
        jump.Tick(.12);
        Check(jump.Anchor == new Point(-600,625) && !jump.LookRight, "surprise jump keeps facing and climbs vertically");
        jump.Tick(.12);
        Check(jump.Anchor == new Point(-600,550), "surprise jump reaches the XML target without overshoot");
        for(int i=0; i<100 && jump.Anchor.Y < 700; i++) jump.Tick(.04);
        Check(jump.Anchor.Y == 700, "surprise jump lands with pack gravity");
    }
}
