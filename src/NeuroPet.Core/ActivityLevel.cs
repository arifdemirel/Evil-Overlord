namespace NeuroPet.Core;

public enum ActivityLevel { Calm, Normal, Active }

// Activity controls autonomous choices and resting time. It never retimes
// movement, user gestures, lyrics or synchronized group animation.
public static class ActivityRules
{
    private static bool Sitting(string? name) => name is "SitDown" or "SitWhileDanglingLegs" or
        "LieDown" or "SitAndFaceMouse" or "WalkLeftAlongFloorAndSit" or "WalkRightAlongFloorAndSit" or
        "WalkLeftAndSit" or "WalkRightAndSit" or "WalkLeftAlongIEAndSit" or "WalkRightAlongIEAndSit";

    private static bool Idle(string name) => Sitting(name) || name.EndsWith("Blush", StringComparison.Ordinal) ||
        name is "StandUp" or "SitOnTheLeftEdgeOfIE" or "SitOnTheRightEdgeOfIE" or
            "HoldOntoWall" or "HoldOntoCeiling" or "HoldOntoIEWall";

    private static double Pick(this ActivityLevel level, double calm, double normal, double active) =>
        level switch { ActivityLevel.Calm => calm, ActivityLevel.Active => active, _ => normal };

    public static int StayTicks(this ActivityLevel level, int ticks) =>
        ticks <= 0 || ticks == int.MaxValue ? ticks :
            (int)Math.Clamp(Math.Round(ticks * level.Pick(1.5, 1, .5), MidpointRounding.AwayFromZero), 1, int.MaxValue);

    public static double Weight(this ActivityLevel level, string name, int frequency, string? previous, bool invited = false)
    {
        if (frequency <= 0) return 0;
        // A partner offer replaces the XML frequency. The caller supplies
        // only roles that are available on the current surface.
        switch (name)
        {
            case "HugEvil": case "HugNeuro": return invited ? 2500 : level.Pick(30, 60, 100);
            case "HurlEvil": return invited ? 600 : level.Pick(10, 25, 40);
            case "AskForHugs": return level.Pick(40, 70, 110);
            case "NoticeFallingTutel": return level.Pick(150, 250, 400);
            case "ThrowTutel": return invited ? 400 : level.Pick(15, 30, 50);
            case "AskToBeThrown": return level.Pick(20, 40, 60);
            case "TransformIntoWeuron": return level.Pick(8, 15, 25);
            case "TransformIntoNeuro": return level.Pick(40, 70, 100);
        }
        double weight = name == "SitAndFaceMouse" ? 8 : frequency;
        if (Idle(name)) weight *= level.Pick(1.6, 1, .5);
        double repeat = level.Pick(.6, .4, .35);
        if (previous == name) weight *= repeat;
        else if (Sitting(previous) && Sitting(name)) weight *= (1 + repeat) / 2;
        return weight;
    }

    public static bool CanChangeBack(long elapsedMs) => elapsedMs >= 45000;
}
