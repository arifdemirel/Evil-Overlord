using System.Buffers.Binary;
using System.IO;

namespace NeuroPet.App;

// 16 kHz, mono, signed PCM. Keep only a short pre-roll and one bounded utterance.
internal sealed class VoiceActivityBuffer
{
    internal const int SampleRate = 16000;
    internal const int FrameBytes = 1600; // 50 ms
    private const int PreRollFrames = 6, EndQuietFrames = 14, MaxFrames = 400;
    private readonly Queue<byte[]> _pre = new();
    private readonly List<byte[]> _speech = new();
    private double _noise = 120;
    private int _hot, _quiet, _voiced;
    internal bool InSpeech => _speech.Count > 0;

    internal void Reset()
    {
        _pre.Clear(); _speech.Clear(); _hot = _quiet = _voiced = 0;
    }

    internal byte[]? Push(byte[] pcm)
    {
        if (pcm.Length < 2 || pcm.Length % 2 != 0) return null;
        double sum = 0, squares = 0;
        for (int i = 0; i < pcm.Length; i += 2)
        {
            double sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i, 2));
            sum += sample; squares += sample * sample;
        }
        int samples = pcm.Length / 2;
        double rms = Math.Sqrt(Math.Max(0, squares / samples - Math.Pow(sum / samples, 2)));
        bool active = rms >= Math.Max(450, _noise * 3);
        if (!InSpeech)
        {
            if (!active)
            {
                _noise = Math.Clamp(_noise * .97 + rms * .03, 60, 1500);
                _hot = 0;
            }
            else _hot++;
            _pre.Enqueue(pcm);
            while (_pre.Count > PreRollFrames) _pre.Dequeue();
            if (_hot < 2) return null;
            _speech.AddRange(_pre);
            _voiced = _hot; _quiet = 0; _pre.Clear();
            return null;
        }
        _speech.Add(pcm);
        if (active) { _quiet = 0; _voiced++; } else _quiet++;
        if (_quiet < EndQuietFrames && _speech.Count < MaxFrames) return null;
        byte[]? wave = _voiced >= 5 ? Wave(_speech.Take(Math.Max(1, _speech.Count - Math.Max(0, _quiet - 4)))) : null;
        Reset();
        return wave;
    }

    private static byte[] Wave(IEnumerable<byte[]> frames)
    {
        var chunks = frames.ToArray();
        int count = chunks.Sum(x => x.Length);
        using var output = new MemoryStream(count + 44);
        using var writer = new BinaryWriter(output);
        writer.Write("RIFF"u8); writer.Write(36 + count); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((ushort)1); writer.Write((ushort)1);
        writer.Write(SampleRate); writer.Write(SampleRate * 2); writer.Write((ushort)2); writer.Write((ushort)16);
        writer.Write("data"u8); writer.Write(count);
        foreach (var frame in chunks) writer.Write(frame);
        return output.ToArray();
    }
}
