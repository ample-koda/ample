namespace Ample.Serendipity.Playback;

/// <summary>Where a chain is read in its tree: how many of the frames it gave are not heard yet, so its meters show what is heard and not what was just rendered.</summary>
public sealed partial class FuseChainVoice
{
    private const int DeepestTree = 64;

    private Above? above;

    // who pulls this chain, the ring in between when it is rendered ahead, and for a shared branch how far its reader is behind it
    private sealed record Above(FuseChainVoice Reader, FuseBranch? Ring, Func<long>? Behind);

    /// <summary>Gets the frames this chain gave that are not heard yet: what the rings between it and the output hold (any thread; no lock, no allocation).</summary>
    /// <returns>The frames; 0 for a chain that is pulled on the audio thread.</returns>
    public long AheadOfHeard()
    {
        long sum = 0;
        Above? at = Volatile.Read(ref above);
        for (int depth = 0; at is not null && depth < DeepestTree; depth++)
        {
            sum += Math.Max(0, at.Ring?.HeldFrames ?? 0) + Math.Max(0, at.Behind?.Invoke() ?? 0);
            at = Volatile.Read(ref at.Reader.above);
        }

        return sum;
    }

    /// <summary>Says who pulls this chain (when the tree is made, off the audio thread).</summary>
    /// <param name="reader">The chain that pulls it.</param>
    /// <param name="ring">The ring that renders it ahead, or null when it is pulled directly.</param>
    /// <param name="behind">For a branch that several places read: the frames its reader is behind it.</param>
    internal void ReadBy(FuseChainVoice reader, FuseBranch? ring, Func<long>? behind = null) => Volatile.Write(ref above, new Above(reader, ring, behind));

    /// <summary>Takes the place of another chain in the tree (a Pulse branch that comes in for its stand-in).</summary>
    /// <param name="old">The chain that was read there.</param>
    internal void ReadAs(FuseChainVoice old) => Volatile.Write(ref above, Volatile.Read(ref old.above));

    // the chains this one pulls learn who reads them, and its meters whose they are (the end of the constructor)
    private void ReadUnder()
    {
        IFuseInput bottom = input is PlacedInput placed ? placed.Inner : input;
        IReadOnlyList<FuseChainVoice> under = bottom switch
        {
            MixSource m => m.Voices,
            SendSource s => s.Voices,
            JoinSource j => j.Voices,
            CutSource c => c.Voices,
            TimeSource t => t.Voices,
            SwapInput w => [w.Current],
            _ => [],
        };
        IReadOnlyList<FuseBranch?> rings = bottom switch { MixSource m => m.Rings, SendSource s => s.Rings, JoinSource j => j.Rings, CutSource c => c.Rings, _ => [] };
        for (int i = 0; i < under.Count; i++) under[i].ReadBy(this, i < rings.Count ? rings[i] : null);
        SharedBranch.ReadBy(this);
        (bottom as MixSource)?.MeteredBy(this);
        foreach (Stage stage in stages)
        {
            stage.Meter.Chain = this;
            stage.Key?.ReadBy(this, stage.KeyAhead);
        }
    }
}
