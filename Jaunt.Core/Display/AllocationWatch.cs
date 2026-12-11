using System;

namespace Jaunt.Core.Display;

/// <summary>
/// What a window's <c>Draw</c> allocated on its last frame, for the self-test that checks steady
/// frames allocate nothing; see "Per-frame code" in CONTRIBUTING.md. A frame that worked something
/// out for a cache (<see cref="Filled"/>) may allocate, so it isn't measured. Nor is a frame the
/// garbage collector paused: a background GC counts the unused rest of the thread's allocation buffer
/// (up to 8 KB) as allocated, at a pause that leaves the GC counts unchanged (ebd d4c2f846). Use from
/// the draw thread only.
/// </summary>
public sealed class AllocationWatch
{
    // Bumped by each cache that draw code fills
    private static int Fills;

    private long bytesBefore;
    private int fillsBefore;
    private TimeSpan pausedBefore;

    /// <summary>Frames drawn.</summary>
    public int Frames { get; private set; }

    /// <summary>Bytes the last frame allocated, or null if it filled a cache or the GC paused it.</summary>
    public long? Last { get; private set; }

    /// <summary>Call when draw code works out a value it keeps, as that frame may allocate.</summary>
    public static void Filled() => Fills++;

    // The pause total is read outside the bytes, so a pause between the two reads still counts
    public void Start()
    {
        fillsBefore = Fills;
        pausedBefore = GC.GetTotalPauseDuration();
        bytesBefore = GC.GetAllocatedBytesForCurrentThread();
    }

    public void Stop()
    {
        var bytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        Last = Fills == fillsBefore && GC.GetTotalPauseDuration() == pausedBefore ? bytes : null;
        Frames++;
    }
}
