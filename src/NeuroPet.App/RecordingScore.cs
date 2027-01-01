using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using NeuroPet.Core;

namespace NeuroPet.App;

// Retain only loudness and a voice-band envelope. No decoded audio is cached.
internal sealed class RecordingScore
{
    private readonly DesktopRhythm _rhythm = new();
    private readonly List<PulseEstimate> _pulses = [];
    private readonly List<double> _voice = [];
    private int _rate, _peakCount;
    private long _frames;
    private double _low, _high, _power, _peak;

    internal void Add(ReadOnlySpan<byte> pcm, int rate, int channels, int bits)
    {
        if (_rate != 0 && _rate != rate) throw new InvalidDataException();
        _rate = rate;
        int width = bits / 8, stride = width * channels;
        double bass = 1 - Math.Exp(-2 * Math.PI * 180 / rate);
        double treble = 1 - Math.Exp(-2 * Math.PI * 3500 / rate);
        for (int frame = 0; frame <= pcm.Length - stride; frame += stride)
        {
            int i = frame + width - 2; // High 16 bits of a little-endian PCM sample.
            int left = BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]);
            int right = channels == 1 ? left : BinaryPrimitives.ReadInt16LittleEndian(pcm[(i + width)..]);
            double center = (left + right) / 65536d;
            _low += bass * (center - _low);
            _high += treble * (center - _high);
            _power += (_high - _low) * (_high - _low);
            _peak = Math.Max(_peak, Math.Abs(center));
            _frames++;
            if (_frames > 1200L * rate) throw new InvalidDataException();
            if (_frames * 25 >= (_voice.Count + 1L) * rate)
            {
                _voice.Add(Math.Sqrt(_power * 25 / rate));
                _power = 0;
            }
            if (_frames * 60 < (_peakCount + 1L) * rate) continue;
            _rhythm.Read(_peakCount++ / 60d, (float)_peak);
            _peak = 0;
            if (_peakCount % 240 != 0) continue;
            _rhythm.Evaluate(PlaybackKind.Player, 0);
            if (_rhythm.Pulse is { Confidence: > .06 } pulse) _pulses.Add(pulse);
        }
    }

    private string? Build(TimedCaptions captions)
    {
        if (_rate == 0 || _frames < 5L * _rate || _voice.Count == 0) return null;
        double duration = (double)_frames / _rate;
        var sorted = _voice.Order().ToArray();
        double loud = Math.Max(.0005, sorted[(int)(sorted.Length * .9)]);
        bool timed = Enumerable.Range(0, _voice.Count).Any(i => captions.Cue(i / 25d) != null);
        var mouth = new StringBuilder(_voice.Count);
        for (int i = 0; i < _voice.Count; i++)
        {
            double t = i / 25d;
            bool gap = timed && captions.Cue(t) == null && captions.Cue(t, true) == null;
            mouth.Append(gap || _voice[i] < .12 * loud ? '0' : _voice[i] < .61 * loud ? '1' : '2');
        }

        var beats = new List<double>();
        // Follow tempo changes in each overlapping eight-second window without
        // jumping backwards or inserting an extra beat at a window boundary.
        double time = 0;
        int window = 0;
        while (time < duration)
        {
            while (window + 1 < _pulses.Count && _pulses[window + 1].Origin + 4 <= time) window++;
            var pulse = _pulses.Count == 0 ? new PulseEstimate(.55, 0, 0) : _pulses[window];
            double offset = Math.IEEERemainder(pulse.Origin - time, pulse.Period);
            if (beats.Count == 0) time = offset < 0 ? offset + pulse.Period : offset;
            else time += Math.Clamp(offset, -.04, .04);
            if (time >= duration) break;
            beats.Add(time);
            time += pulse.Period;
        }
        var big = new StringBuilder();
        for (int i = 0; i < beats.Count; i += 2)
        {
            int from = (int)(beats[i] * 25);
            int to = i + 2 < beats.Count ? Math.Min(_voice.Count, (int)(beats[i + 2] * 25)) : _voice.Count;
            double sum = 0;
            for (int j = from; j < to; j++) sum += _voice[j];
            big.Append(to > from && sum > loud * .62 * (to - from) ? '1' : '0');
        }
        var starts = string.Join(' ', beats.Select(b => b.ToString("F3", CultureInfo.InvariantCulture)));
        return FormattableString.Invariant($"seconds={duration:F3}\nbeats={starts}\nbig={big}\nmouth={mouth}\n");
    }

    // Only called on files in the private temporary download folder.
    internal static void TryCreate(string file, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var score = new RecordingScore();
            RecordingDecoder.Read(file, score, token);
            if (score.Build(TimedCaptions.Load(file)) is not { } text) return;
            token.ThrowIfCancellationRequested();
            using var stream = new FileStream(Path.ChangeExtension(file, ".sing"), FileMode.CreateNew);
            stream.Write(Encoding.UTF8.GetBytes(text));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidDataException or
            IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Windows N and unsupported formats can still use the standard animation.
        }
    }
}
