using System.Runtime;

namespace OcarinaNotes;

public static class MemoryTrim
{
    static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);
    static readonly object Lock = new();
    static System.Threading.Timer? _timer;

    public static void Soon()
    {
        lock (Lock)
        {
            _timer ??= new System.Threading.Timer(_ => Run(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(Settle, Timeout.InfiniteTimeSpan);
        }
    }

    static void Run()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
    }
}
