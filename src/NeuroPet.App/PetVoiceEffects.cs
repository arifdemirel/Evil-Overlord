using System.IO;

namespace NeuroPet.App;

// A short, non-musical turtle squeak. Generated locally, without a voice service or asset.
internal static class PetVoiceEffects
{
    internal static byte[] TurtleSqueak(int count, Random random)
    {
        count = Math.Clamp(count, 1, 3);
        const int rate = 22050;
        const int length = 2205;
        const int gap = 1323;
        int frames = count * length + (count - 1) * gap;
        using var stream = new MemoryStream(44 + frames * 2);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8); writer.Write(36 + frames * 2); writer.Write("WAVE"u8);
        writer.Write("fmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(frames * 2);
        for (int c = 0; c < count; c++)
        {
            double frequency = random.Next(950, 1601), direction = random.Next(2) == 0 ? -1 : 1;
            double phase = 0;
            for (int i = 0; i < length; i++)
            {
                double t = i / (double)(length - 1);
                double envelope = Math.Sin(Math.PI * t);
                phase += 2 * Math.PI * frequency * (1 + direction * .22 * t) / rate;
                writer.Write((short)(Math.Sin(phase) * envelope * 9000));
            }
            if (c < count - 1) for (int i = 0; i < gap; i++) writer.Write((short)0);
        }
        return stream.ToArray();
    }
}
