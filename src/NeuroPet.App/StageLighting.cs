namespace NeuroPet.App;

internal readonly record struct StageLighting(double Level, double Travel, double Kick)
{
    // Two alternating lamps, with a short attack and a longer decay. Keep
    // brightness independent from the switch for mechanical movement.
    public static StageLighting At(double beat, int lamp, bool loud, bool singing, bool moving)
    {
        static double Smooth(double n)
        {
            n = Math.Clamp(n, 0, 1);
            return n * n * (3 - 2 * n);
        }

        double phase = ((beat - lamp) % 2 + 2) % 2;
        double attack = phase < .12
            ? Math.Max(phase / .12, Math.Exp(-1.88 * 1.5) * (1 - phase / .12))
            : Math.Exp(-1.5 * (phase - .12));
        double low = loud ? .34 : .22;
        double level = (low + (1 - low) * attack) * (singing ? 1 : .45);
        if (!moving) return new(level, 0, 0);
        double away = phase < .3 ? 1 - Smooth(phase / .3) : Smooth((phase - .6) / 1.35);
        double kick = phase < .1 ? phase / .1 : Math.Exp(-3 * (phase - .1));
        int step = (int)Math.Floor(away * (loud ? 1 : .75) * 14 + .5);
        return new(level, 116 * step / 14, Math.Floor(kick * (loud ? 1 : .6) * 5 + .5) / 5);
    }
}
