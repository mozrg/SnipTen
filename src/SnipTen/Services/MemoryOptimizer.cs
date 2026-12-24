using System.Diagnostics;
using System.Runtime;
using SnipTen.Native;

namespace SnipTen.Services;

public static class MemoryOptimizer
{
    private static long _lastTrimTick;

    public static void TrimMemory(bool aggressive = false)
    {
        long now = Environment.TickCount64;
        if (!aggressive && now - _lastTrimTick < 1500)
            return;
        _lastTrimTick = now;

        try
        {
            AnnotationRenderer.ClearCache();

            if (aggressive)
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            }
            else
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
            }

            using var proc = Process.GetCurrentProcess();
            NativeMethods.SetProcessWorkingSetSize(proc.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // Best-effort memory trim
        }
    }

    public static void TrimMemoryDelayed(int delayMs = 600, bool aggressive = true)
    {
        Task.Run(async () =>
        {
            await Task.Delay(delayMs);
            TrimMemory(aggressive);
        });
    }
}
