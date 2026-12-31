using System.Buffers.Binary;
using System.IO;

namespace NeuroPet.App;

// Scale standard PCM locally; generated speech remains in memory and the system volume is untouched.
internal static class WaveVolume
{
    // Return seconds from frame counts, excluding headers, metadata and padding.
    internal static double Scale(byte[] bytes, int volume)
    {
        volume = Math.Clamp(volume, 0, 100);
        var data = bytes.AsSpan();
        if (data.Length < 12 || !data[..4].SequenceEqual("RIFF"u8) || !data.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Invalid WAV header.");
        int bits = 0, block = 0, channels = 0;
        uint rate = 0;
        var samples = new List<(int Start, int Length)>();
        for (int pos = 12; pos <= data.Length - 8;)
        {
            var id = data.Slice(pos, 4);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos + 4, 4));
            int start = pos + 8;
            if (length > data.Length - start) throw new InvalidDataException("Truncated WAV chunk.");
            int size = (int)length;
            var chunk = data.Slice(start, size);
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || BinaryPrimitives.ReadUInt16LittleEndian(chunk) != 1)
                    throw new InvalidDataException("Voice service must return PCM WAV.");
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
                rate = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
                block = BinaryPrimitives.ReadUInt16LittleEndian(chunk[12..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
            }
            else if (id.SequenceEqual("data"u8)) samples.Add((start, size));
            long next = (long)start + size + (size & 1);
            if (next > data.Length) throw new InvalidDataException("Invalid WAV padding.");
            pos = (int)next;
        }
        if (bits is not (8 or 16 or 24 or 32) || channels == 0 || rate == 0 || block != channels * (bits / 8) || samples.Count == 0 ||
            samples.Any(s => s.Length % block != 0))
            throw new InvalidDataException("Unsupported PCM WAV.");
        double seconds = samples.Sum(s => s.Length / block) / (double)rate;
        if (volume == 100) return seconds;
        int width = bits / 8;
        foreach (var (start, length) in samples)
            for (int p = start; p < start + length; p += width)
            {
                var sample = data.Slice(p, width);
                int value = bits switch
                {
                    8 => sample[0] - 128,
                    16 => BinaryPrimitives.ReadInt16LittleEndian(sample),
                    24 => (sample[0] << 8 | sample[1] << 16 | sample[2] << 24) >> 8,
                    _ => BinaryPrimitives.ReadInt32LittleEndian(sample)
                };
                int scaled = (int)((long)value * volume / 100);
                switch (bits)
                {
                    case 8: sample[0] = (byte)(scaled + 128); break;
                    case 16: BinaryPrimitives.WriteInt16LittleEndian(sample, (short)scaled); break;
                    case 24: sample[0] = (byte)scaled; sample[1] = (byte)(scaled >> 8); sample[2] = (byte)(scaled >> 16); break;
                    case 32: BinaryPrimitives.WriteInt32LittleEndian(sample, scaled); break;
                }
            }
        return seconds;
    }
}
