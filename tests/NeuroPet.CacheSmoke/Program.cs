using System.IO;
using NeuroPet.Core.Image;
using System.Runtime.CompilerServices;

[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference<FrameSet> CreateWeak(string dir) { return new(FrameSet.Load(dir, "weak")!); }

var root = Path.Combine(Path.GetTempPath(), "NeuroPet.CacheSmoke-" + Guid.NewGuid());
var a = Path.Combine(root, "a");
var b = Path.Combine(root, "b");
Directory.CreateDirectory(a);
Directory.CreateDirectory(b);
try
{
    File.WriteAllText(Path.Combine(a, "walk_01.png"), "");
    File.WriteAllText(Path.Combine(b, "walk_01.png"), "");
    File.WriteAllText(Path.Combine(a, "weak_01.png"), "");
    var first = FrameSet.Load(a, "walk")!;
    var same = FrameSet.Load(a, "walk")!;
    if (!ReferenceEquals(first, same)) throw new Exception("Same asset set was not shared");
    if (!ReferenceEquals(first.Named("walk_01"), first.Frames[0])) throw new Exception("Named frame mismatch");
    if (ReferenceEquals(first, FrameSet.Load(b, "walk"))) throw new Exception("Different directories shared a set");
    File.WriteAllText(Path.Combine(a, "walk_02.png"), "");
    var changed = FrameSet.Load(a, "walk")!;
    if (ReferenceEquals(first, changed) || changed.Frames.Count != 2) throw new Exception("Changed file list not reloaded");
    var weak = CreateWeak(a);
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    if (weak.TryGetTarget(out _)) throw new Exception("Cache retained an unused set");
    for (int i = 0; i < 64; i++) { var name = "sweep" + i; File.WriteAllText(Path.Combine(a, name + "_01.png"), ""); FrameSet.Load(a, name); }
    var cache = (Dictionary<string, WeakReference<FrameSet>>)typeof(FrameSet).GetField("Cache", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    if (cache.Keys.Any(key => key.StartsWith("weak\0", StringComparison.Ordinal))) throw new Exception("Dead cache key was not pruned");
    if (!ReferenceEquals(changed, FrameSet.Load(a, "walk"))) throw new Exception("Live cache entry was pruned");
    var falling = new NeuroPet.Core.Actions.FallAction(null); if (!falling.HasNext(0)) throw new Exception("Fall depends on another pet's ground state");
    Console.WriteLine("Cache smoke tests passed");

}
finally { Directory.Delete(root, true); }