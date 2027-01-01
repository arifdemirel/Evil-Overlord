using System.IO;
using System.Media;

namespace NeuroPet.App;

// Generated cork pop from NeuroPet's Props.java, using Java's seeded random sequence.
internal static class ReferenceCork
{
    private static readonly byte[] Original = CreateWave();
    private static SoundPlayer? _player;
    private static MemoryStream? _stream;

    internal static void Play(int volume)
    {
        if (volume <= 0) return;
        byte[] wave = (byte[])Original.Clone();
        WaveVolume.Scale(wave, volume);
        _player?.Dispose();
        _stream?.Dispose();
        _stream = new MemoryStream(wave, writable: false);
        _player = new SoundPlayer(_stream);
        _player.Play();
    }

    internal static byte[] CreateWave()
    {
        const int rate = 22050, samples = 3528;
        const ulong multiplier = 0x5DEECE66D, mask = (1UL << 48) - 1;
        ulong seed = (5UL ^ multiplier) & mask;
        int Next(int bits) { seed = (seed * multiplier + 11) & mask; return (int)(seed >> (48 - bits)); }
        double NextDouble() => ((long)Next(26) << 27 | (uint)Next(27)) / (double)(1L << 53);
        using var output = new MemoryStream(44 + samples * 2);
        using var writer = new BinaryWriter(output);
        writer.Write("RIFF"u8); writer.Write(36 + samples * 2); writer.Write("WAVE"u8);
        writer.Write("fmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(samples * 2);
        double phase = 0;
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / rate, frequency = 240 + 620 * Math.Min(1, t / 0.045);
            phase += 2 * Math.PI * frequency / rate;
            double signal = Math.Sin(phase) * Math.Min(1, t / 0.002) * Math.Exp(-t * 34) * 0.75 +
                (NextDouble() - 0.5) * Math.Exp(-t * 420) * 0.6;
            writer.Write((short)(Math.Clamp(signal * 0.6, -1, 1) * 32000));
        }
        return output.ToArray();
    }
}
