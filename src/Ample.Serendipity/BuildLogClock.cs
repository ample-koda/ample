using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>The clock that reads the Build Log for the window while a build runs: it goes from <see cref="Start"/> until a read says that nothing runs.</summary>
internal sealed class BuildLogClock
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Func<bool> pull;

    /// <summary>Initializes a new instance of the <see cref="BuildLogClock"/> class.</summary>
    /// <param name="pull">Shows the new lines and the progress; false when no build runs any more.</param>
    public BuildLogClock(Func<bool> pull)
    {
        this.pull = pull;
        timer.Tick += (_, _) => Read();
    }

    /// <summary>Gets a value indicating whether it goes.</summary>
    public bool Goes => timer.IsEnabled;

    /// <summary>A run was opened: reads now, and again until nothing runs.</summary>
    public void Start()
    {
        timer.Start();
        Read();
    }

    /// <summary>Reads once, as the clock does.</summary>
    internal void Read()
    {
        if (!pull()) timer.Stop();
    }
}
