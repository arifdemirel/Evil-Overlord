namespace NeuroPet.Core;

// Require a release after activation so a pre-existing key press cannot enable the microphone.
public sealed class ShortcutHold
{
    private bool _armed;
    private long? _pressed;
    public void Reset() { _armed = false; _pressed = null; }
    public bool Update(bool down, long now)
    {
        if (!down) { _pressed = null; _armed = true; return false; }
        if (!_armed) return false;
        _pressed ??= now;
        if (now - _pressed < 120) return false;
        Reset();
        return true;
    }
}
