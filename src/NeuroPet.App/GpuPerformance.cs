using System.Runtime.InteropServices;
using NeuroPet.Core;

namespace NeuroPet.App;

/// <summary>Optional Windows GPU Engine performance counters; never collects app content.</summary>
internal static class GpuPerformance
{
    private const uint DoubleFormat = 0x200;
    private const uint MoreData = 0x800007d2;
    [StructLayout(LayoutKind.Sequential)] private struct CounterValue { public uint Status; public double Number; }
    [StructLayout(LayoutKind.Sequential)] private struct CounterItem { public IntPtr Name; public CounterValue Value; }

    [DllImport("pdh.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? source, UIntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, UIntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bytes, out uint count, IntPtr array);
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCloseQuery(IntPtr query);

    public static double? Sample()
    {
        IntPtr query = IntPtr.Zero, buffer = IntPtr.Zero;
        try
        {
            if (PdhOpenQueryW(null, UIntPtr.Zero, out query) != 0 ||
                PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", UIntPtr.Zero, out var counter) != 0 ||
                PdhCollectQueryData(query) != 0) return null;
            Thread.Sleep(350); // Called on a worker, never the WPF dispatcher.
            if (PdhCollectQueryData(query) != 0) return null;
            uint bytes = 0;
            if (PdhGetFormattedCounterArrayW(counter, DoubleFormat, ref bytes, out _, IntPtr.Zero) != MoreData ||
                bytes == 0 || bytes > 8 * 1024 * 1024) return null;
            uint capacity = bytes;
            buffer = Marshal.AllocHGlobal((int)capacity);
            if (PdhGetFormattedCounterArrayW(counter, DoubleFormat, ref bytes, out uint count, buffer) != 0)
                return null;
            int stride = Marshal.SizeOf<CounterItem>();
            if (count > capacity / (uint)stride) return null;
            var samples = new List<(string Instance, double Percent)>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<CounterItem>(IntPtr.Add(buffer, i * stride));
                if (item.Value.Status is 0 or 1 && Marshal.PtrToStringUni(item.Name) is string name)
                    samples.Add((name, item.Value.Number));
            }
            return GpuLoad.Peak(samples);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or ExternalException or UnauthorizedAccessException)
        { return null; }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            if (query != IntPtr.Zero) PdhCloseQuery(query);
        }
    }
}