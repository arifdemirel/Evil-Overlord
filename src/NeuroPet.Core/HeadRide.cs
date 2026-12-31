using System.Windows;

namespace NeuroPet.Core;

// One timeline for both windows. The approach is measured in 40 ms
// steps, followed by a slower two-beat sway once the rider has landed.
public sealed class HeadRide
{
    public readonly record struct Pose(string Carrier, string? Rider, Point Position, bool Right, bool Attached);
    public static Point Seat(string name, Point feet, bool right, double scale) =>
        new(feet.X + (right ? 1 : -1) * (name == "Weuron" ? 4 : 1) * scale,
            feet.Y - (name switch { "Eviling" => 97, "Weuron" => 123, _ => 99 }) * scale);

    public static bool Prepare(Mascot pet)
    {
        if (pet.IsOnGround(pet.Anchor)) return true;
        // Drop from a wall or ceiling once. A pet already falling keeps its velocity.
        if (pet.BorderPhase != null) pet.ReleaseDrag();
        return false;
    }

    private readonly Point _from;
    private readonly int _flight;
    public int LandingMs => (8 + 6 + _flight) * 40;
    public int SeatedMs => LandingMs + 480;
    public int LeaveMs { get; }

    public HeadRide(Point from, Point seat, double durationRoll)
    {
        _from = from;
        _flight = Math.Clamp((int)((from - seat).Length / 16), 15, 38);
        LeaveMs = SeatedMs + 9800 + (int)(11200 * Math.Clamp(durationRoll, 0, 1));
    }

    public Pose Sample(long ms, Point seat, bool right, FrameMode mode)
    {
        int tick = (int)(Math.Clamp(ms, 0, LeaveMs) / 40);
        bool toward = seat.X > _from.X;
        if (tick < 8) return new($"carry_i{tick:00}", null, _from, toward, false);
        int step = tick - 8;
        int Index(int i) => mode == FrameMode.Smooth ? i : i - i % 6;
        if (ms < LandingMs)
        {
            int phase = Index(24 * step / (6 + _flight));
            string carry = $"carry_a{phase:00}";
            if (step < 6) return new(carry, $"ride_j{step:00}", _from, toward, false);
            double progress = (step - 6d) / _flight;
            double height = 46 + .12 * Math.Abs(seat.X - _from.X);
            Point pos = _from + (seat - _from) * progress;
            pos.Y -= 4 * height * progress * (1 - progress);
            return new(carry, $"ride_f{Math.Min(23, (int)(progress * 24)):00}", pos,
                progress > .5 ? right : toward, false);
        }
        if (ms < SeatedMs)
        {
            int landing = Index((int)((ms - LandingMs) / 40));
            return new($"carry_l{landing:00}", null, seat, right, true);
        }
        int sway = Index((int)((ms - SeatedMs) % 1900 * 24 / 1900));
        return new($"carry_a{sway:00}", null, seat, right, true);
    }

    // A singing carrier has already raised the microphone. Start directly
    // with the crouch and hold a neutral pose after the shared landing.
    public Pose ForStage(long elapsed, Point seat, bool right, FrameMode mode)
    {
        long ms = Math.Clamp(elapsed, 0, SeatedMs - 320) + 320;
        var pose = Sample(ms, seat, right, mode);
        string suffix = pose.Carrier[6..];
        return pose with { Carrier = "sing_" + suffix + (suffix[0] == 'l' ? "" : "_0") };
    }

    public static string RiderPhase(string singer, int mouth)
    {
        string phase = singer[5..];
        return phase.Length == 5 && phase[3] == '_' ? phase[..4] + Math.Clamp(mouth, 0, 2) : phase;
    }

    public static Point ExitGoal(Rect area, Point from, double floor, bool right, double scale)
    {
        double far = Math.Min(area.Width / 3, 112 * scale);
        if (right ? from.X + far > area.Right - far : from.X - far < area.Left + far) right = !right;
        return new(Math.Clamp(from.X + (right ? far : -far), area.Left + far, area.Right - far), floor);
    }
}
