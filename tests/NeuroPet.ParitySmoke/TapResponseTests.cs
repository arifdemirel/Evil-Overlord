using System.IO;
using System.Windows;
using System.Windows.Controls;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static void TestTapResponses(string root)
    {
        var now = DateTimeOffset.UnixEpoch;
        var settings = new PetSettings();
        var memory = new Companion();
        memory.Interpret("quiet", now);
        Check(memory.QuietUntil == now.AddMinutes(30), "quiet defaults to half an hour");
        var editor = new SettingsWindow(settings, ["Eviling"], _ => {}, false);
        Check(((Slider)editor.FindName("QuietMinutes")).Value == 30 && ((Slider)editor.FindName("DismissSeconds")).Value == 30,
            "default quiet minutes and individual cooldown seconds are separate controls");
        editor.Close();
        settings.QuietDefaultMinutes = 45;
        memory.Interpret("I'm in a meeting", now, profile: settings);
        Check(memory.QuietUntil == now.AddMinutes(45), "indirect quiet requests use the configured duration");
        memory.Interpret("quiet for 5 minutes", now, profile: settings);
        Check(memory.QuietUntil == now.AddMinutes(5), "explicit quiet duration overrides preferences");
        settings.QuietDefaultMinutes = 900;
        memory.Interpret("shut up", now, profile: settings);
        Check(memory.QuietUntil == now.AddMinutes(600), "invalid quiet settings are bounded");
        var life = new PetLife();
        Check(life.RegisterPoke(now) == 1 && life.RegisterPoke(now) == 2 && life.Mood == 60,
            "two taps pending chat do not alter mood");
        life.ResetPokes();
        Check(life.RegisterPoke(now) == 1 && life.RegisterPoke(now.AddSeconds(6)) == 2 &&
            life.RegisterPoke(now.AddSeconds(6.01)) == 2, "tap history follows the release time of each tap");
        life.RegisterPoke(now.AddSeconds(6.02));
        Check(life.Poke(now.AddSeconds(6.02),0) == "poke.annoyed" && life.Mood == 58,
            "third poke reacts once without counting a second batch");
        life.RegisterPoke(now.AddSeconds(6.03));
        life.RegisterPoke(now.AddSeconds(6.04));
        Check(life.Poke(now.AddSeconds(6.04),0) == "poke.angry" && life.Mood == 52 &&
            life.RegisterPoke(now.AddSeconds(6.05)) == 1, "fifth poke resets the burst immediately");
        Check(Enumerable.Range(0,10).Count(_ => life.EarnPokeAffection()) == 3,
            "ten friendly poke rewards earn three full affection points");
        Mascot Make(string name) => new(new Rect(-1200,0,1200,800), Path.Combine(root,"img",name))
            { ScanWindows = false, Anchor = new Point(-600,800) };
        var neuro = Make("Neuron");
        Check(neuro.ReactToPoke("poke",true,.39) && neuro.Performing == "Wink", "friendly poke can trigger Neuro's wink");
        neuro.FacePoint(new Point(-1100,690));
        Check(neuro.ReactToPoke("look",true,.1) && !neuro.LookRight && neuro.Activity == "sit", "opening chat starts seated cursor tracking");
        neuro.Tick(.04);
        neuro.FacePoint(new Point(-80,690));
        for (int i=0;i<25;i++) neuro.Tick(.04);
        Check(neuro.LookRight, "seated eyes update after the pointer crosses the pet");
        var evil = Make("Eviling");
        Check(evil.ReactToPoke("poke.angry",true,.49) && evil.Performing == "FrickYouAction", "angry Evil can taunt");
        var away = Make("Eviling");
        Check(away.ReactToPoke("poke.angry",true,.5), "angry pet can start the walk-away sequence");
        for(int i=0;i<1200 && away.Activity != "sit";i++) away.Tick(.04);
        Check(away.Anchor.X <= -800 && away.Anchor.X >= -1100 && away.LookRight && away.Activity == "sit",
            "angry pet walks away, turns and sits at the XML inset");
        var head = Make("Neuron");
        var hand = new HeadStroke(default,new Rect(0,0,100,100),Rect.Empty,0);
        head.BeginStroke(hand,'S');
        hand.Release();
        head.AfterHeadTap(.1);
        head.Tick(.4);
        Check(head.Activity == "petted", "a short head tap leaves the pat visible");
        for(int i=0;i<16;i++) head.Tick(.04);
        Check(head.Performing == "HeartHeartHeartAction", "heart pose follows a finished pat");
        hand = new HeadStroke(default,new Rect(0,0,100,100),Rect.Empty,0);
        head.BeginStroke(hand,'S');
        hand.Release();
        head.AfterHeadTap(.1);
        head.DragTo(new Point(-700,300));
        head.Tick(2);
        Check(head.Activity == "dragged" && !head.ReactToPoke("poke",true,0), "picking up the pet cancels delayed hearts");
        var turtle = Make("Tuteling");
        Check(!turtle.ReactToPoke("look",true,0), "Tutel has no seated eye tracking");
    }
}
