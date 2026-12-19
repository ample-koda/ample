namespace Ample.Plugins.Standard;

/// <summary>
/// How far ahead of the audio clock a live plugin runs, in blocks: it starts at three, grows by one after an underrun and shrinks by one after ten quiet
/// seconds, always inside two to sixteen blocks. It is used by the pump thread only; the clock is a parameter so a test can set it.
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

    private readonly TimeProvider clock;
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

    /// <summary>The audio thread found the ring empty: one block more lead.</summary>
    internal void Underrun()
    {
        Volatile.Write(ref blocks, Math.Min(MaxBlocks, Blocks + 1));
        changedAt = clock.GetTimestamp();
    }

    /// <summary>Called by the pump now and then: one block less lead after ten seconds without a change.</summary>
    internal void Tick()
    {
        if (Blocks > MinBlocks && clock.GetElapsedTime(changedAt) >= Quiet)
        {
            Volatile.Write(ref blocks, Blocks - 1);
            changedAt = clock.GetTimestamp();
        }
    }
}
