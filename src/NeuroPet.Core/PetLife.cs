namespace NeuroPet.Core;

// Session state follows the default mood, loneliness and throw thresholds in Brain.java and NeuroCfg.java.
public sealed class PetLife
{
    private readonly Queue<DateTimeOffset> _pokes = new();
    private readonly Queue<DateTimeOffset> _throws = new();
    private DateTimeOffset _lastPat = DateTimeOffset.MinValue;
    public double Mood { get; private set; } = 60;
    public int BoredSeconds { get; private set; }
    public DateTimeOffset SulkUntil { get; private set; }
    public bool Sulking(DateTimeOffset now) => now < SulkUntil;

    public void Tick(int affinity, bool focusing, int lonelySeconds = 600, bool lifeEnabled = true)
    {
        if (!lifeEnabled) return;
        BoredSeconds = Math.Min(focusing ? Math.Min(90, lonelySeconds) : lonelySeconds, BoredSeconds + 1);
        double target = 55 + (affinity - 50) * 0.3;
        Mood += (target - Mood) * 0.004;
    }

    public void LimitBoredom(int seconds, int percent) =>
        BoredSeconds = Math.Min(BoredSeconds, seconds * Math.Clamp(percent, 0, 100) / 100);

    public void Touch(double change = 0)
    {
        BoredSeconds = 0;
        Mood = Math.Clamp(Mood + change, 0, 100);
    }

    public bool Pat(DateTimeOffset now)
    {
        BoredSeconds = 0;
        if ((now - _lastPat).TotalSeconds < 2.5) return false;
        _lastPat = now;
        Touch(6);
        if (Sulking(now)) SulkUntil = SulkUntil.AddSeconds(-20);
        return true;
    }

    public void ResetPokes() => _pokes.Clear();

    public void ClearSulk()
    {
        SulkUntil = default;
        BoredSeconds = 0;
        _throws.Clear();
        _pokes.Clear();
    }

    private int _affectionTenths;

    public bool EarnPokeAffection()
    {
        _affectionTenths += 3;
        if (_affectionTenths < 10) return false;
        _affectionTenths -= 10;
        return true;
    }

    public int RegisterPoke(DateTimeOffset now)
    {
        while (_pokes.TryPeek(out var when) && now - when > TimeSpan.FromSeconds(6)) _pokes.Dequeue();
        _pokes.Enqueue(now);
        return _pokes.Count;
    }

    public string Poke(DateTimeOffset now, int count = 1, bool lifeEnabled = true)
    {
        for (int i = 0; i < Math.Clamp(count, 0, 5); i++) RegisterPoke(now);
        while (_pokes.TryPeek(out var when) && now - when > TimeSpan.FromSeconds(6)) _pokes.Dequeue();
        if (_pokes.Count >= 5)
        {
            ResetPokes();
            Touch(-6);
            if (lifeEnabled && SulkUntil < now.AddSeconds(25)) SulkUntil = now.AddSeconds(25);
            return "poke.angry";
        }
        if (_pokes.Count >= 3) { Touch(-2); return "poke.annoyed"; }
        bool sulking = Sulking(now);
        Touch(sulking ? 0 : 1.5);
        return sulking ? "sulk" : "poke";
    }

    public string Thrown(DateTimeOffset now, PetSettings? settings = null)
    {
        Touch(-8);
        if (settings?.LifeEnabled == false) { _throws.Clear(); return "thrown"; }
        _throws.Enqueue(now);
        while (_throws.Count > 0 && (now - _throws.Peek()).TotalSeconds > Math.Clamp(settings?.SulkWindowSeconds ?? 120, 5, 600)) _throws.Dequeue();
        if (_throws.Count < Math.Clamp(settings?.SulkThrows ?? 3, 1, 12)) return "thrown";
        _throws.Clear();
        if (settings?.SulkSeconds == 0) return "thrown";
        SulkUntil = now.AddSeconds(Math.Clamp(settings?.SulkSeconds ?? 90, 0, 300));
        Touch(-15);
        return "sulk";
    }

    public string Category(DateTimeOffset now, double roll) => Sulking(now) ? "sulk"
        : Mood < 35 ? "sad" : Mood > 75 && roll < 0.4 ? "happy" : "idle";
}
