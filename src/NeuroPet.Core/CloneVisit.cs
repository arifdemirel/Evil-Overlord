namespace NeuroPet.Core;

public sealed class SplitRequest(string move, string character, CloneMode mode, long started)
{
    public string Move => move;
    private long _next = started + 300;
    public bool Expired(long now, string current, CloneMode currentMode) =>
        now - started >= 18000 || character != current || mode != currentMode;
    public bool Due(long now)
    {
        if (now < _next) return false;
        _next = now + 300;
        return true;
    }
}

public enum CloneMode { Disabled, Temporary, Saved, AlreadyClone, Full }

// Temporary pets finish contact and speech before leaving. A catch during
// the fade restores the pet, but never renews its lifetime.
public sealed class CloneVisit(DateTimeOffset born, int seconds, bool greet, bool sayGoodbye, int startingAffinity = 50)
{
    public static CloneMode Mode(PetSettings settings, bool isClone, int temporary, int additional)
    {
        if (isClone) return CloneMode.AlreadyClone;
        if (!settings.TemporaryClones && !settings.KeepSplits) return CloneMode.Disabled;
        int count = settings.TemporaryClones ? temporary : additional;
        if (count >= Math.Clamp(settings.MaxClones, 1, 12)) return CloneMode.Full;
        return settings.TemporaryClones ? CloneMode.Temporary : CloneMode.Saved;
    }

    public static string? BlockReason(CloneMode mode) => mode switch
    {
        CloneMode.Full => "Split limit reached. Check the limit under Settings → Pet.",
        CloneMode.Disabled => "Enable temporary clones or saved splits under Settings → Pet.",
        CloneMode.AlreadyClone => "A temporary clone can't split again.",
        _ => null
    };

    public int Affinity { get; private set; } = Math.Clamp(startingAffinity, 0, 100);
    private bool _transferred;
    public void AdjustAffinity(int delta) => Affinity = Math.Clamp(Affinity + delta, 0, 100);
    public int TransferGain()
    {
        if (_transferred || Opacity > 0) return 0;
        _transferred = true;
        return Math.Max(0, Affinity - Math.Clamp(startingAffinity, 0, 100));
    }

    private DateTimeOffset? _recalled;
    public void UpdateLifetime(int duration)
    {
        var due = born.AddSeconds(Math.Clamp(duration, 1, 600));
        Expires = _recalled is { } recalled && recalled < due ? recalled : due;
    }

    public DateTimeOffset Expires { get; private set; } = born.AddSeconds(Math.Clamp(seconds, 1, 600));
    private bool _greet = greet;
    private bool _goodbye = sayGoodbye;
    private long? _waiting, _fading;
    public bool Leaving => _waiting != null || _fading != null;
    public double Opacity { get; private set; } = 1;

    public void Recall(DateTimeOffset now)
    {
        if (_recalled == null || now < _recalled) _recalled = now;
        if (Expires > now) Expires = now;
    }

    public bool GreetingDue(DateTimeOffset now)
    {
        if (!_greet || now >= Expires || now < born.AddMilliseconds(2200)) return false;
        if (now > born.AddMilliseconds(12200)) return false;
        return true;
    }

    public void Greeted() => _greet = false;

    public bool BeginExit(long ms, bool canSpeak)
    {
        if (Leaving) return false;
        if (_goodbye && canSpeak)
        {
            _goodbye = false;
            _waiting = ms;
            return true;
        }
        _fading = ms;
        return false;
    }

    public bool FinishExit(long ms, bool interrupted, bool speaking)
    {
        if (interrupted)
        {
            _waiting = _fading = null;
            Opacity = 1;
            return false;
        }
        if (_waiting is long start)
        {
            if (ms - start < 1600 || speaking && ms - start < 9000) return false;
            _waiting = null;
            _fading = ms;
        }
        if (_fading is not long fade) return false;
        double t = Math.Clamp((ms - fade) / 1000d, 0, 1);
        Opacity = (1 - t) * ((int)(t * 10) % 2 == 0 ? 1 : .55);
        return t >= 1;
    }
}
