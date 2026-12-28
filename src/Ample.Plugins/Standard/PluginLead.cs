namespace Ample.Plugins.Standard;

/// <summary>
/// How far ahead of the audio clock a live plugin runs, in blocks: it starts at three, grows by one after an underrun and shrinks by one after ten quiet
/// seconds, always inside two to sixteen blocks. It is used by the pump thread only; the clock is a parameter so a test can set it.
/// The short one (a setting for the keys, <see cref="PluginSharedKeys.ShortDelay"/>) has blocks of 64 frames, so it starts at half of the delay. It grows by the same
/// number of frames, and when a shorter lead fails again it waits twice as long before it tries the next time: a device that needs more has no gap every ten seconds.
/// </summary>
internal sealed class PluginLead
{
    /// <summary>The fewest blocks of lead.</summary>
    internal const int MinBlocks = 2;

    /// <summary>The most blocks of lead.</summary>
    internal const int MaxBlocks = 16;

    /// <summary>The blocks of lead at the start.</summary>
    internal const int StartBlocks = 3;

    /// <summary>How long without an underrun before the lead shrinks by one block.</summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);

    /// <summary>The frames of a block of the short lead.</summary>
    internal const int ShortBlock = 64;

    /// <summary>The longest wait before the short lead tries a block less.</summary>
    internal static readonly TimeSpan LongestQuiet = TimeSpan.FromMinutes(10);

    private readonly TimeProvider clock;
    private readonly int most = MaxBlocks, step = 1;
    private TimeSpan quiet = Quiet;
    private bool shrunk;
    private long changedAt;
    private int blocks = StartBlocks;

    /// <summary>Initializes a new instance of the <see cref="PluginLead"/> class.</summary>
    /// <param name="blockFrames">The frames of one block.</param>
    /// <param name="clock">The clock.</param>
    internal PluginLead(int blockFrames, TimeProvider clock)
    {
        BlockFrames = blockFrames;
        this.clock = clock;
        changedAt = clock.GetTimestamp();
    }

    private PluginLead(TimeProvider clock)
        : this(ShortBlock, clock)
    {
        IsShort = true;
        (most, step) = (MaxBlocks * 128 / ShortBlock, 128 / ShortBlock);
    }

    /// <summary>Gets a value indicating whether it is the short lead.</summary>
    internal bool IsShort { get; }

    /// <summary>Gets the frames of one block.</summary>
    internal int BlockFrames { get; }

    /// <summary>Gets the blocks of lead now.</summary>
    internal int Blocks => Volatile.Read(ref blocks);

    /// <summary>Gets the frames of lead now.</summary>
    internal int LeadFrames => Blocks * BlockFrames;

    /// <summary>The block size for a device buffer: 128 frames for a small buffer, else 256.</summary>
    /// <param name="deviceBufferFrames">The frames of one buffer of the output device.</param>
    /// <returns>The frames of one block.</returns>
    internal static int BlockFor(int deviceBufferFrames) => deviceBufferFrames <= 256 ? 128 : 256;

    /// <summary>The lead of the keys.</summary>
    /// <param name="deviceBufferFrames">The frames of one buffer of the output device.</param>
    /// <param name="small">Whether the short one is wanted.</param>
    /// <param name="clock">The clock.</param>
    /// <returns>The lead.</returns>
    internal static PluginLead OfKeys(int deviceBufferFrames, bool small, TimeProvider clock) => small ? new(clock) : new(BlockFor(deviceBufferFrames), clock);

    /// <summary>The audio thread found the ring empty: one block more lead (128 frames more of the short one).</summary>
    internal void Underrun()
    {
        if (IsShort && shrunk) quiet = quiet * 2 < LongestQuiet ? quiet * 2 : LongestQuiet;
        shrunk = false;
        Volatile.Write(ref blocks, Math.Min(most, Blocks + step));
        changedAt = clock.GetTimestamp();
    }

    /// <summary>Called by the pump now and then: one block less lead after ten seconds without a change.</summary>
    internal void Tick()
    {
        if (Blocks > MinBlocks && clock.GetElapsedTime(changedAt) >= quiet)
        {
            shrunk = true;
            Volatile.Write(ref blocks, Blocks - 1);
            changedAt = clock.GetTimestamp();
        }
    }
}
