using Ample.Audio.Engine;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The bars of a sound that a placed effect reads (<see cref="FusePlan.Cut"/>, BuildEngine.InputCut): an effect <c>at 5 for 2</c> hears bars 5 and 6 of its input as a sound of two bars.
/// The input is a live chain of its own, on its own time; frame 0 here is the first bar of the effect, silence where the input has no frames, and after the last bar the next frame is
/// frame 0 again. The chain is moved to that bar by a seek with a warm-up before it, as a jump in the song does, on the worker that renders it ahead.
/// </summary>
public sealed class CutSource : IFuseInput, IBranched
{
    private const int Gap = 4096;   // the longest run of silence given at once
    private const int DropAtOnce = 16384;   // the most frames of the warm-up dropped per call
    private readonly FuseChainVoice[] voice;
    private readonly FuseBranch?[] ring;
    private readonly long skip;
    private readonly long inputFrames;
    private readonly int warm;
    private readonly bool floats;
    private readonly int[] unheard;
    private bool givesFloat;
    private long at;   // the frame of the window the next pull starts at
    private long drop;   // the frames of the warm-up that are still to be dropped

    /// <summary>Initializes a new instance of the <see cref="CutSource"/> class.</summary>
    /// <param name="input">The chain of the sound that is cut; from now on only this source pulls it.</param>
    /// <param name="skip">The frame of the input at frame 0 of the window; below 0 when the window starts before the input.</param>
    /// <param name="length">The frames of the window.</param>
    /// <param name="inputFrames">The frames the input lasts, or <see cref="long.MaxValue"/> when it is silent after its end by itself.</param>
    /// <param name="warm">The frames the live blocks of the input run unheard before the place.</param>
    /// <param name="workers">The pool that renders it ahead, or null.</param>
    public CutSource(FuseChainVoice input, long skip, long length, long inputFrames, int warm, FuseWorkers? workers)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        this.skip = skip;
        TotalFrames = length;
        this.inputFrames = inputFrames;
        this.warm = input.StageCount > 0 || input.Input is IBranched ? Math.Max(0, warm) : 0;   // a plain take or instrument has nothing that rings before the place
        floats = input.GiveFloat();   // before the ring fills: it carries what the chain gives
        Channels = input.Channels;
        unheard = new int[Gap * Channels];
        voice = [input];
        // an instrument plays up to a place it is moved to: never on the audio thread
        ring = [FuseBranch.For(input, workers, input.Input is InstrumentInput ? FuseBranch.CrowdInputs : 1)];
        ring[0]?.KeepWhole();   // its frames are counted
        SeekTo(0);
    }

    /// <summary>Gets the frames of the window: its lap.</summary>
    public long TotalFrames { get; }

    /// <inheritdoc/>
    public IReadOnlyList<FuseChainVoice> Voices => voice;

    /// <inheritdoc/>
    public IReadOnlyList<FuseBranch?> Rings => ring;

    /// <inheritdoc/>
    public int Channels { get; }

    /// <inheritdoc/>
    public TakeStream? FirstTake => null;   // the length of the take of the input is not the length of the window

    /// <inheritdoc/>
    public int SampleRate => voice[0].Input.SampleRate;

    // the frames of the window that hold frames of the input
    private long From => Math.Min(TotalFrames, Math.Max(0, -skip));

    private long To => inputFrames >= long.MaxValue - Math.Abs(skip) ? TotalFrames : Math.Clamp(inputFrames - skip, From, TotalFrames);

    /// <inheritdoc/>
    public bool Ready() => at < From || at >= To || (Warmed() && (ring[0]?.Ready() ?? voice[0].Ready()));

    /// <inheritdoc/>
    public int Contiguous()
    {
        if (at < From) return (int)Math.Min(Gap, From - at);
        if (at >= To) return (int)Math.Min(Gap, TotalFrames - at);
        if (!Warmed()) return 0;
        int ready = Available();
        return ready <= 0 ? 0 : (int)Math.Min(ready, To - at);
    }

    // an empty ring would count its whole size: what reads it here waits, so no frame of the window is lost
    private int Available() => ring[0] is { } ahead ? ahead.Ready() ? ahead.Contiguous() : 0 : voice[0].Contiguous();

    // drops what the warm-up gives, as far as it is there; true when the next frame of the input is the one that is heard
    private bool Warmed()
    {
        // a ring that is still on its way gives silence, and that is neither the warm-up nor the window: counted as such the whole window came late
        if (FuseWorkers.MayWait && ring[0] is { Seeking: true } behind && !behind.Settle()) return false;
        for (int left = DropAtOnce; drop > 0 && left > 0;)
        {
            if (!(ring[0]?.Ready() ?? voice[0].Ready())) return false;
            int n = (int)Math.Min(Math.Min(drop, Gap), Math.Min(left, Available()));
            int got = n <= 0 ? 0 : ring[0] is { } ahead ? ahead.Read(unheard, n) : voice[0].Pull(unheard, n);
            if (got <= 0) return false;
            drop -= got;
            left -= got;
        }

        return drop == 0;
    }

    /// <inheritdoc/>
    public long NextFrame() => at >= From && at < To && !Ready() ? -1 : at;

    /// <inheritdoc/>
    public bool GiveFloat() => givesFloat = floats;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        int n;
        if (at < From || at >= To)
        {
            n = (int)Math.Min(frames, (at < From ? From : TotalFrames) - at);
            into[..(n * Channels)].Clear();
        }
        else
        {
            if (!Warmed()) return 0;
            n = (int)Math.Min(frames, To - at);
            Span<int> run = into[..(n * Channels)];
            n = ring[0] is { } ahead ? ahead.Read(run, n) : voice[0].Pull(run, n);
            if (n <= 0) return 0;
            if (floats && !givesFloat) FloatBits.Round(run[..(n * Channels)]);
        }

        at += n;
        if (at >= TotalFrames) SeekTo(0);   // the next lap: the worker moves the chain; whoever placed this source is silent until then
        return n;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
        if (ring[0] is null) voice[0].Input.ReadyNow();   // a ring's worker takes its seeks itself
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
        if (ring[0] is { } ahead) ahead.RetireAll();
        else voice[0].RetireAll();
    }

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        at = ((frame % TotalFrames) + TotalFrames) % TotalFrames;
        long heard = Math.Max(0, skip + at);   // before the input starts: ready at its start
        if (heard >= inputFrames) heard = 0;   // the input is over: nothing of it is heard any more in this lap
        drop = Math.Min(warm, heard);
        if (ring[0] is { } ahead) ahead.SeekTo(heard - drop);
        else voice[0].SeekTo(heard - drop);
    }
}
