using System.Buffers.Binary;
using System.IO;
using System.Text;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    private static void TestHandsFree()
    {
        Check(new PetSettings().MicMode == MicrophoneMode.PushToTalk &&
            new PetSettings().MicrophoneAccess == MicrophoneConsent.Ask,
            "continuous mic is disabled by default and needs consent");
        var path = Path.Combine(Path.GetTempPath(), "handsfree-mode-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            foreach (var mode in Enum.GetValues<MicrophoneMode>())
            {
                var settings = new PetSettings { MicMode = mode };
                settings.Save(path);
                Check(PetSettings.Load(path).MicMode == mode, "microphone mode persists: " + mode);
            }
        }
        finally { File.Delete(path); }

        Check(ChatInput.MayAutoSend(true, true, true, true) &&
            !ChatInput.MayAutoSend(false, true, true, true) &&
            !ChatInput.MayAutoSend(true, false, true, true) &&
            !ChatInput.MayAutoSend(true, true, false, true) &&
            !ChatInput.MayAutoSend(true, true, true, false),
            "hands-free auto-send requires selected mode, foreground chat, empty draft and enabled send");

        byte[] Frame(int amplitude)
        {
            var pcm = new byte[VoiceActivityBuffer.FrameBytes];
            for (int i = 0; i < pcm.Length / 2; i++)
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), (short)(i % 2 == 0 ? amplitude : -amplitude));
            return pcm;
        }
        var detector = new VoiceActivityBuffer();
        var silence = Frame(0); var speech = Frame(2500);
        Check(Enumerable.Range(0, 20).All(_ => detector.Push(silence) == null),
            "silence creates no utterance or audio file");
        detector.Push(speech); detector.Push(speech);
        Check(Enumerable.Range(0, 20).All(_ => detector.Push(silence) == null), "short noise burst does not transcribe");
        for (int i = 0; i < 12; i++) Check(detector.Push(speech) == null, "speech frame waits for end");
        byte[]? wav = null;
        for (int i = 0; i < 20 && wav == null; i++) wav = detector.Push(silence);
        Check(wav != null && wav.Length > 44 && Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" &&
            BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24, 4)) == 16000 &&
            !detector.InSpeech, "speech segmentation emits valid 16 kHz PCM WAV after silence");
        for (int i = 0; i < 10; i++) detector.Push(speech);
        detector.Reset();
        Check(Enumerable.Range(0, 20).All(_ => detector.Push(silence) == null),
            "discarded speech is never emitted after stopping");
        byte[]? bounded = null;
        for (int i = 0; i < 410 && bounded == null; i++) bounded = detector.Push(speech);
        Check(bounded != null && bounded.Length <= 44 + VoiceActivityBuffer.FrameBytes * 400,
            "continuous speech is capped to a bounded utterance");
    }
}
