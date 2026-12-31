using System.IO;
using System.Windows;
using System.Xml.Linq;
using NeuroPet.Core;
using NeuroPet.Core.Actions;

static partial class Program
{
    private static void TestEffectPack(string root)
    {
        var scene = new EffectScene(new Point(100, 700), new Point(80, 200), new Rect(0,0,1200,700), new Rect(350,100,420,320));
        Check(scene.Value("${mascot.environment.floor.isOn(mascot.anchor) && !mascot.lookRight}", false) == 1 &&
            scene.Value("#{mascot.environment.cursor.y < mascot.environment.screen.height/2}", true) == 1,
            "pack conditions see the floor, facing direction, cursor and work area");
        Check(scene.Value("${Math.min(12, Math.abs(-5)*2)+1}", true) == 11 &&
            scene.Value("${1 / 0}", false) == null && scene.Value("#{unrecognized()}", true) == null &&
            scene.Value(new string('!', 40) + "1", true) == null,
            "pack arithmetic rejects invalid numbers, unknown methods and excessive recursion");

        var folder = Path.Combine(root, "img", "Tuteling");
        foreach (var mode in Enum.GetValues<FrameMode>())
        {
            var actor = new Mascot(scene.Work, folder, mode)
            {
                ScanWindows = false, Anchor = scene.Anchor, ActiveWindow = scene.Window, Speed = 1
            };
            string file = mode == FrameMode.Smooth ? "actions.xml" : "actions_original.xml";
            var cues = XDocument.Load(Path.Combine(folder, "conf", file)).Descendants()
                .Where(e => (string?)e.Attribute("BornTransient") == "true").Select(e => (string)e.Attribute("Name")!).ToArray();
            Check(cues.Length == 4 && cues.All(actor.HasEffect), $"all four Tuteling effect cues loaded in {mode}");
            foreach (string cue in cues)
            {
                bool left = cue.EndsWith("Left");
                actor.Anchor = left ? scene.Anchor : new Point(1000, 700);
                actor.LookRight = !left;
                var events = new List<TransientBirth>();
                actor.EmitEffect = events.Add;
                Check(actor.Perform(cue), $"start {cue} in {mode}");
                actor.Tick(.04);
                var birth = events.Single();
                var clip = birth.Resolve(folder, mode, !left, actor.EffectScene(actor.Anchor));
                Check(clip != null && clip.Seconds is >= 2 and < 4 && clip.FacesRight(0, !left) == left &&
                    clip.At(0).ReadyFrame(left) != null, $"conditional Look and randomized Stand in {mode} {cue}");
            }
        }
        var actions = XElement.Parse("""
            <ActionList>
                <Action Name="Turn" Class="com.group_finity.mascot.action.Look"/>
                <Action Name="Shift" Class="com.group_finity.mascot.action.Offset"/>
                <Action Name="Stop" Class="com.group_finity.mascot.action.SelfDestruct"/>
                <Action Name="Pose"><Animation><Pose Image="/shime1.png" ImageAnchor="10,20" Duration="2"/></Animation></Action>
                <Action Name="Effect" Type="Sequence">
                    <ActionReference Name="Pose"/>
                    <ActionReference Name="Turn"/>
                    <ActionReference Name="Shift" X="8" Y="-4"/>
                    <ActionReference Name="Pose" Duration="${3*2}"/>
                    <ActionReference Name="Stop"/>
                    <ActionReference Name="Pose"/>
                </Action>
            </ActionList>
            """).Elements().ToDictionary(e => (string)e.Attribute("Name")!);
        var timeline = TransientClip.Compile(folder, actions, "Effect", false, scene);
        Check(timeline?.Seconds == .32 && !timeline.FacesRight(0, false) && timeline.FacesRight(.12, false) &&
            timeline.TopLeft(scene.Anchor, .12, false, 1, 128, 128) == new Point(-10,676),
            "mid-sequence offset, turn and immediate effect disposal preserve earlier poses");
    }
}
