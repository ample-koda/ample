namespace Ample.Audio.Streaming;

/// <summary>
/// Whether a heavy SoundFont part sums the voices of a block on several threads (plan/pulse/heavy-branches.md A): only on a thread that may wait for others
/// and allocate (a worker of a live tree), never on the audio thread, and only from <see cref="At"/> voices on. The samples are those of one thread.
/// </summary>
public static class VoiceSplit
{
    /// <summary>The voices each group gets at least.</summary>
    public const int PerGroup = 12;

    /// <summary>The most groups of one block.</summary>
    public const int MaxGroups = 4;

    private static long splits;

    /// <summary>Gets the blocks split so far (a count for tests).</summary>
    public static long Splits => Interlocked.Read(ref splits);

    /// <summary>Counts a split block.</summary>
    internal static void Counted() => Interlocked.Increment(ref splits);

    [ThreadStatic]
    private static bool may;

    /// <summary>Gets or sets whether this thread may split a block (the live tree's workers set it).</summary>
    public static bool MayOnThisThread
    {
        get => may;
        set => may = value;
    }

    /// <summary>Gets or sets the voices from which a block is split.</summary>
    public static int At { get; set; } = 24;
}
