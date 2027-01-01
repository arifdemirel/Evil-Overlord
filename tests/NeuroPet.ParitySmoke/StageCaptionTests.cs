using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    static void TestStageCaptions()
    {
        var dir = Directory.CreateTempSubdirectory("pet-text-");
        try
        {
            string path = Path.Combine(dir.FullName, "timing.wav");
            TimedCaptions Load(string text)
            {
                File.WriteAllText(Path.ChangeExtension(path, ".lrc"), text);
                return TimedCaptions.Load(path);
            }
            var enhanced = Load("[00:0:25]First\n[offset: +500 ]\n[00:01:50][00:03.50]<00:01.50>Test <00:02.1>line\n[00:05]End");
            Check(enhanced.At(.24) == "" && enhanced.At(.25) == "First" && enhanced.At(1) == "Test line" &&
                enhanced.Cue(3)?.Start == 3, "caption offsets affect subsequent lines and inline word times stay invisible");
            File.WriteAllText(Path.ChangeExtension(path, ".sing"), "lead=1.75");
            var shifted = TimedCaptions.Load(path, SingScore.Load(path).CaptionLead);
            Check(shifted.At(1.99) == "" && shifted.At(2) == "First" && shifted.At(2.75) == "Test line",
                "the instrumental lead shifts the caption timeline after the LRC offset");
            var lines = Load("[00:00]Example A\n[00:01](Aside)\n[00:02]Example B\n[00:02.75]\n[00:04]Example C\n[00:16]End");
            Check(lines.At(1.25) == "Example A" && lines.Cue(1.25, true)?.Text == "(Aside)" &&
                lines.At(2.5) == "Example B" && lines.Cue(2.5,true) != null,
                "backing text overlaps the next lead without replacing it");
            Check(lines.Cue(2.75) == null && lines.Cue(2.75, true)?.Text == "(Aside)" &&
                lines.Cue(2.751, true) == null, "an empty lead clears immediately and backing lasts through the endpoint");
            Check(lines.At(14) == "Example C" && lines.At(14.001) == "" &&
                lines.At(22) == "End" && lines.At(22.001) == "", "gap and final caption endpoints are inclusive");
            var fractional = Load("[00:00]A\n[00:01.37](B)\n[00:02]C\n[00:02.75]");
            Check(fractional.Cue(1.4, true)?.RevealSeconds == .965,
                "caption reveal duration truncates to whole milliseconds");
            Check(lines.Cue(0) is { RevealSeconds: .7 } cue && cue.Progress(.35) == .5 &&
                cue.Progress(-1) == 0 && cue.Progress(2) == 1, "backing entrance sets the first line's typing duration");
            Check(lines.Cue(4) is { End: 14, RevealSeconds: 4 } && lines.At(15) == "" &&
                lines.At(21.9) == "End" && lines.At(22.1) == "", "long gaps and final captions expire independently");
            var brackets = Load("[00:01](First)\n[00:02](Second)\n[00:03]Third");
            Check(brackets.Cue(1,true) == null && brackets.At(1) == "(First)", "bracket-heavy files keep their lead text");
            var simultaneous = Load("[00:01]One\n[00:01](Two)\n[00:02]Three");
            Check(simultaneous.At(1) == "One" && simultaneous.Cue(1,true)?.Text == "(Two)",
                "matching timestamps keep the lead and backing rows");
            var settings = new PetSettings { Character = "Eviling", RoleColors = false,
                AccentColor = "#102233", TextColor = "#0D1012", BubbleFontSize = 24 };
            Check(PetCaption.Accent(settings,"Eviling",null).ToString() == "#FF102233",
                "older preferences retain the shared border color");
            var editor = new SettingsWindow(settings, ["Eviling"], _ => {}, false);
            TextBox Box(string name) => (TextBox)editor.FindName(name);
            Check(Box("BubbleInk").Text == settings.TextColor && Box("BubbleBorder").Text == settings.AccentColor,
                "opening Captions carries forward existing colors");
            Box("BubbleBorder").Text = "#445566";
            Box("BubbleInk").Text = "#112233";
            Box("EvilAccent").Text = "#ABCDEF";
            Box("NeuroAccent").Text = "#223344";
            Box("TutelAccent").Text = "#717172";
            ((Button)editor.FindName("SaveSettings")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            string profile = Path.Combine(dir.FullName, "profile.json");
            settings.Save(profile);
            settings = PetSettings.Load(profile);
            settings.CaptionStyle = false;
            Check(settings.BubbleInk == "#112233" && settings.TextColor == "#0D1012" &&
                PetCaption.Accent(settings,"Neuron",null).ToString() == "#FF445566", "bubble colors save independently of captions");
            settings.CaptionStyle = true;
            Check(PetCaption.Accent(settings,"Neuron","Eviling").ToString() == "#FF102233",
                "shared caption color wins when character accents are off");
            settings.RoleColors = true;
            Check(PetCaption.Accent(settings,"Neuron","Eviling") is LinearGradientBrush brush &&
                brush.GradientStops[0].Color.ToString() == "#FF223344" && brush.GradientStops[1].Color.ToString() == "#FFABCDEF" &&
                brush.StartPoint.X == .35 && brush.EndPoint.X == .65, "duet outlines blend across the center of the line");
            Check(PetCaption.Accent(settings,"Tuteling",null).ToString() == "#FF717172", "rider accent survives a restart");

            File.WriteAllText(Path.ChangeExtension(path, ".sing"), "mouth=1111111111\nneuro=1111100000\nevil=1100011111\nhim=00000000001111");
            var score = SingScore.Load(path);
            (string, string?) Voices(double start, double end) =>
                score.Speakers(new(start, end, 1, "Test"), "Neuron", "Eviling", true);
            Check(Voices(0,.2) == ("Neuron","Eviling") && Voices(0,.16) == ("Neuron","Eviling") &&
                Voices(.04,.2) == ("Neuron",null), "duet threshold is forty percent of the most active mouth");
            Check(Voices(.2,.4) == ("Eviling",null) && Voices(.4,.56) == ("Tuteling",null) &&
                Voices(2,4) == ("Neuron",null), "single partner, seated rider and silent fallback select the right accent");
            using var player = new SongPlayer();
            settings.Typewriter = true;
            var words = new StageWords(player, settings, "Eviling", null, false, lines.Cue(0), lines.Cue(1,true));
            var front = new StageLine();
            var back = new StageLine();
            void Measure()
            {
                front.Update(words,false);
                back.Update(words,true);
                front.Measure(new Size(500,300));
                back.Measure(new Size(500,300));
            }
            Measure();
            Check(front.Label.VisibleCount > 0 && front.Label.VisibleCount < front.Label.ElementCount &&
                back.DesiredSize.Height < front.DesiredSize.Height, "separate smaller backing row with timed reveal");
            var size = front.DesiredSize;
            settings.Typewriter = false;
            Measure();
            Check(front.Label.VisibleCount == front.Label.ElementCount && front.DesiredSize == size,
                "revealing the rest of the stage text preserves layout");
            front.Update(default,false);
            Check(front.Visibility == Visibility.Collapsed, "ending captions removes the row even while lamps are active");
        }
        finally { dir.Delete(true); }
    }
}
