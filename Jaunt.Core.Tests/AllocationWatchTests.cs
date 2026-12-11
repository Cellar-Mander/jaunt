using Jaunt.Core.Display;

namespace Jaunt.Core.Tests;

/// <summary>
/// The watch behind the in-game self-test that steady frames allocate nothing. Other tests' GCs can
/// pause a frame here, which the watch rightly leaves unmeasured, so frames that must be measured are
/// drawn until one is.
/// </summary>
public class AllocationWatchTests
{
    private const int Tries = 100;

    private static object? kept;

    [Fact]
    public void AFrameThatAllocatesNothingReadsZero()
    {
        var watch = new AllocationWatch();
        Assert.Equal(0, Measured(watch, () => { }));
    }

    [Fact]
    public void AFrameThatAllocatesReadsItsBytes()
    {
        var watch = new AllocationWatch();
        Assert.True(Measured(watch, () => kept = new byte[100]) >= 100);
    }

    [Fact]
    public void AFrameThatFillsACacheIsNotMeasured()
    {
        var watch = new AllocationWatch();
        Draw(watch, () =>
        {
            kept = new byte[100];
            AllocationWatch.Filled();
        });
        Assert.Null(watch.Last);
    }

    // A blocking GC here stands in for the background GC that adds bytes to a frame in the game
    [Fact]
    public void AFrameTheGcPausedIsNotMeasured()
    {
        var watch = new AllocationWatch();
        Draw(watch, GC.Collect);
        Assert.Null(watch.Last);
    }

    // Any thread's GC pauses the draw thread, as the game's and other plugins' do
    [Fact]
    public void AFrameAnotherThreadsGcPausedIsNotMeasured()
    {
        var watch = new AllocationWatch();
        Draw(watch, () =>
        {
            var collector = new Thread(GC.Collect);
            collector.Start();
            collector.Join();
        });
        Assert.Null(watch.Last);
    }

    // A frame left out doesn't leave out the frames after it
    [Fact]
    public void TheFrameAfterOneLeftOutIsMeasured()
    {
        var watch = new AllocationWatch();
        Draw(watch, AllocationWatch.Filled);
        Draw(watch, GC.Collect);
        Assert.Equal(0, Measured(watch, () => { }));
    }

    [Fact]
    public void FramesCountsEveryFrameDrawn()
    {
        var watch = new AllocationWatch();
        Draw(watch, () => { });
        Draw(watch, AllocationWatch.Filled);
        Draw(watch, GC.Collect);
        Assert.Equal(3, watch.Frames);
    }

    private static void Draw(AllocationWatch watch, Action frame)
    {
        watch.Start();
        frame();
        watch.Stop();
    }

    private static long Measured(AllocationWatch watch, Action frame)
    {
        // The first run allocates while the JIT compiles it
        Draw(watch, frame);
        for (var i = 0; i < Tries; i++)
        {
            Draw(watch, frame);
            if (watch.Last is { } bytes)
                return bytes;
        }

        throw new InvalidOperationException($"no frame of {Tries} was measured");
    }
}
