namespace Ample.Serendipity.Playback;

/// <summary>
/// Says in the Build Log that a block is being measured when that takes long: the takes are made then and the bar of the build is gone, but the block is not
/// heard yet. Its run is open until the measuring is done, so the status bar shows it too.
/// </summary>
internal sealed class MeasuringLine : IDisposable
{
    /// <summary>A measuring that is shorter says nothing.</summary>
    public static readonly TimeSpan After = TimeSpan.FromMilliseconds(500);

    private readonly Lock gate = new();
    private readonly string block, type;
    private readonly Timer timer;
    private BuildRun? run;
    private bool done;

    /// <summary>Initializes a new instance of the <see cref="MeasuringLine"/> class: the measuring starts.</summary>
    /// <param name="block">The block.</param>
    /// <param name="type">Its type.</param>
    public MeasuringLine(string block, string type)
    {
        (this.block, this.type) = (block, type);
        timer = new Timer(_ => Say(), null, After, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The measuring is done, or failed.</summary>
    public void Dispose()
    {
        timer.Dispose();
        lock (gate)
        {
            done = true;
            run?.Close();
        }
    }

    // on a pool thread. The window opens the run on its own thread, so nothing is locked meanwhile: a measuring on that thread would wait for itself
    private void Say()
    {
        lock (gate) if (done) return;
        if (FuseChainHost.OpenLog?.Invoke(block, "Fuse") is not { } opened) return;
        opened.Note("info", $"{block} ({type}): measuring the sound before it", block);
        lock (gate)
        {
            run = opened;
            if (done) opened.Close();
        }
    }
}
