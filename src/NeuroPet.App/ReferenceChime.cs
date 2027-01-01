using System.IO;
using System.Media;

namespace NeuroPet.App;

// Bell used by the original pet for reminders and hide-and-seek discoveries.
internal static class ReferenceChime
{
    private static readonly (double Start, double Frequency)[] Notes = [(0, 1318.5), (0.17, 1760)];
    private static readonly byte[] Wave = CreateWave();
    private static readonly MemoryStream Stream = new(Wave, writable: false);
    private static readonly SoundPlayer Player = new(Stream);

    internal static void Play() => Player.Play();

    internal static byte[] CreateWave()
    {
        const int rate = 22050;
        int samples = (int)(rate * 1.15);
        using var output = new MemoryStream(44 + samples * 2);
        using var writer = new BinaryWriter(output);
        writer.Write("RIFF"u8); writer.Write(36 + samples * 2); writer.Write("WAVE"u8);
        writer.Write("fmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(samples * 2);
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / rate, sum = 0;
            foreach (var (start, frequency) in Notes)
            {
                if (t < start) continue;
                double x = t - start, envelope = Math.Min(1, x / 0.004) * Math.Exp(-x * 5.5);
                sum += envelope * (Math.Sin(2 * Math.PI * frequency * x) +
                    0.35 * Math.Exp(-x * 6) * Math.Sin(2 * Math.PI * frequency * 2.01 * x) +
                    0.12 * Math.Exp(-x * 12) * Math.Sin(2 * Math.PI * frequency * 3.98 * x)) * 0.2;
            }
            writer.Write((short)(Math.Clamp(sum * Math.Min(1, (samples - i) / (rate * 0.05)), -1, 1) * 32767));
        }
        return output.ToArray();
    }
}
