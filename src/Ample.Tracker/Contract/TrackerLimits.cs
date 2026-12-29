namespace Ample.Tracker;

/// <summary>What a module may cost. Every reader, parser, edit and render checks against these before it allocates.</summary>
public sealed record TrackerLimits
{
    /// <summary>The limits of a desktop program and the command line.</summary>
    public static TrackerLimits Default { get; } = new();

    /// <summary>The limits of an upload, the web and a phone: a quarter of the memory.</summary>
    public static TrackerLimits Server { get; } = new()
    {
        MaxFileBytes = 64L << 20,
        MaxSampleBytes = 128L << 20,
        MaxStateBytes = 16L << 20,
    };

    /// <summary>The largest file that is read, in bytes.</summary>
    public long MaxFileBytes { get; init; } = 256L << 20;
    /// <summary>The decoded samples together, in bytes.</summary>
    public long MaxSampleBytes { get; init; } = 512L << 20;
    /// <summary>Rows times channels, summed over all patterns.</summary>
    public long MaxCells { get; init; } = 16_777_216;
    /// <summary>Voices that sound at once, 1 to 1024.</summary>
    public int MaxVoices { get; init; } = 256;
    /// <summary>Ticks of one scan or render. A module of a few KB can ask for tens of millions of them. A million is 5.5 hours at 125 bpm
    /// and 2.7 hours at 255 bpm, the fastest tempo of MOD, S3M and XM: longer than the frames that a block plays.</summary>
    public long MaxTicks { get; init; } = 1_000_000;
    /// <summary>One saved state, in bytes.</summary>
    public long MaxStateBytes { get; init; } = 64L << 20;
    /// <summary>Copied sample pages of one player (inverted loops), in bytes.</summary>
    public long MaxMutatedBytes { get; init; } = 32L << 20;
    /// <summary>Issues of one call; one more says that there were more.</summary>
    public int MaxIssues { get; init; } = 200;
}
