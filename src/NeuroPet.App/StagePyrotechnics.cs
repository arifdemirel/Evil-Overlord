namespace NeuroPet.App;

internal enum PyroPattern { Inferno, AerialBurst, CrossComets, Shockwave, EmberRain, Lightning, Finale }
internal enum EvilSurprise { Hellfire, SmokeBomb, Skull, Bats, DarkMagic }

internal readonly record struct PyroAccent(double Progress, double Intensity, EvilSurprise Kind, int Seed)
{
    internal bool Active => Intensity > 0 && Progress is > 0 and < 1;
}

// Deterministic, song-timed visual choreography. No audio, global flashes or real pyrotechnics.
internal readonly record struct StagePyrotechnics(double Progress, double Intensity, PyroPattern Pattern, int Cycle, PyroAccent Accent = default)
{
    internal bool MainActive => Intensity > 0 && Progress is > 0 and < 1;
    internal bool Active => MainActive || Accent.Active;
    internal static StagePyrotechnics At(double seconds, double beat, bool enabled, bool loud, bool singing, bool nearEnd = false)
    {
        if (!enabled || !singing || !double.IsFinite(seconds) || !double.IsFinite(beat) || seconds < .25) return default;
        // Six beats per main cue. Some gaps contain a single little surprise, others remain quiet.
        double clock = beat > 0 ? beat / 2 : seconds;
        double period = beat > 0 ? 3 : 3.8;
        double duration = beat > 0 ? 1.95 : 2.4;
        double phase = clock % period;
        int cycle = (int)(Math.Floor(clock / period) % 6000);
        var pattern = nearEnd ? PyroPattern.Finale : (PyroPattern)(cycle % 7);
        if (phase > 0 && phase < duration)
            return new(phase / duration, loud ? 1 : .82, pattern, cycle);
        // Never place surprises over a main effect. Alternate sides/height deterministically,
        // and reserve a little space on both ends so accents do not become constant flashing.
        double start = duration + .13, span = period - start - .13;
        if (cycle % 3 == 1 || phase <= start || phase >= start + span) return default;
        var kind = (EvilSurprise)((cycle * 3 + 1) % 5);
        return new(0, 0, pattern, cycle, new((phase - start) / span, loud ? 1 : .8, kind, cycle));
    }
}
