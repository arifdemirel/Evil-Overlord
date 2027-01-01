using System.IO;
using System.Runtime.InteropServices;

namespace NeuroPet.App;

// Synchronous Media Foundation reader used only on the import worker. Process one
// PCM buffer at a time so memory use does not scale with the decoded file size.
internal static class RecordingDecoder
{
    [DllImport("mfplat.dll")] private static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out nint type);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MFCreateSourceReaderFromURL(string file, nint attributes, out nint reader);

    private const int Audio = -3; // MF_SOURCE_READER_FIRST_AUDIO_STREAM
    private delegate int SetGuid(nint type, in Guid key, in Guid value);
    private delegate int GetInt(nint type, in Guid key, out int value);
    private delegate int SetType(nint reader, int index, nint reserved, nint type);
    private delegate int GetTypeAt(nint reader, int index, out nint type);
    private delegate int ReadSample(nint reader, int index, int control, nint actual, out int flags, nint stamp, out nint sample);
    private delegate int Contiguous(nint sample, out nint buffer);
    private delegate int Lock(nint buffer, out nint data, nint capacity, out int length);
    private delegate int Unlock(nint buffer);

    private static T Method<T>(nint obj, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));
    private static void Check(int result)
    {
        if (result < 0) throw new IOException($"Media Foundation error 0x{result:X8}");
    }

    private static (int rate, int channels, int bits) Format(nint reader)
    {
        Check(Method<GetTypeAt>(reader, 6)(reader, Audio, out var type));
        try
        {
            var read = Method<GetInt>(type, 7);
            Check(read(type, new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), out int rate));
            Check(read(type, new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), out int channels));
            Check(read(type, new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), out int bits));
            if (rate is < 8000 or > 192000 || channels is < 1 or > 8 || bits is not (16 or 24))
                throw new InvalidDataException();
            return (rate, channels, bits);
        }
        finally { Marshal.Release(type); }
    }

    internal static void Read(string file, RecordingScore score, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(file) || !File.Exists(file)) throw new FileNotFoundException();
        Check(MFStartup(0x20070, 1));
        nint reader = 0, type = 0;
        try
        {
            Check(MFCreateSourceReaderFromURL(file, 0, out reader));
            Check(MFCreateMediaType(out type));
            var set = Method<SetGuid>(type, 24);
            Check(set(type, new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), new Guid("73647561-0000-0010-8000-00aa00389b71")));
            Check(set(type, new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), new Guid("00000001-0000-0010-8000-00aa00389b71")));
            Check(Method<SetType>(reader, 7)(reader, Audio, 0, type));
            var read = Method<ReadSample>(reader, 9);
            byte[] bytes = [];
            int rate = 0, channels = 0, bits = 0;
            for (int blocks = 0; blocks < 250000; blocks++)
            {
                token.ThrowIfCancellationRequested();
                Check(read(reader, Audio, 0, 0, out int flags, 0, out var sample));
                if (sample != 0)
                {
                    try
                    {
                        if (rate == 0 || (flags & 0x20) != 0) (rate, channels, bits) = Format(reader);
                        Check(Method<Contiguous>(sample, 41)(sample, out var buffer));
                        try
                        {
                            Check(Method<Lock>(buffer, 3)(buffer, out var data, 0, out int length));
                            try
                            {
                                if (length is < 0 or > 4_194_304) throw new InvalidDataException();
                                if (bytes.Length < length) bytes = new byte[length];
                                Marshal.Copy(data, bytes, 0, length);
                            }
                            finally { Check(Method<Unlock>(buffer, 4)(buffer)); }
                            score.Add(bytes.AsSpan(0, length), rate, channels, bits);
                        }
                        finally { Marshal.Release(buffer); }
                    }
                    finally { Marshal.Release(sample); }
                }
                if ((flags & 1) != 0) throw new InvalidDataException();
                if ((flags & 2) != 0) return;
            }
            throw new InvalidDataException();
        }
        finally
        {
            if (type != 0) Marshal.Release(type);
            if (reader != 0) Marshal.Release(reader);
            MFShutdown();
        }
    }
}
