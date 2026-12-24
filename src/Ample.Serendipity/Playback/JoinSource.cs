using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The join block as a live source: its inputs one after the other (in1, then in2, ...) with a gap between them, as Build's <c>JoinRenderer</c> places them. Every input is its own live
/// chain on its own time: it is pulled only while its part of the join sounds (it starts at its frame 0 where the part starts, and silence plays in the gaps), so nothing is added up
/// and the frames are the input's own, in 16 bits and as floats (ample 3). A part's start is the sum of the lengths of the parts before it and a gap each, which the lengths of the chains
/// give (<see cref="Create"/>); the join is longer than the song, its lap is all its parts.
/// </summary>
public sealed class JoinSource : IFuseInput, IBranched
{
    private const int Gap = 4096;   // the longest run of silence given at once
    private readonly FuseChainVoice[] inputs;
    private readonly FuseBranch?[] rings;
    private readonly long[] starts;   // the first frame of each part; the last item is the length of the whole
    private readonly long[] lengths;
    private readonly bool floats;
    private readonly bool[] inputFloats = [];
    private readonly bool mono;
    private bool givesFloat;
    private long at;   // the frame of the join the next pull starts at (the audio thread's)

    private JoinSource(FuseChainVoice[] inputs, long[] lengths, long[] starts, bool floats, bool mono, FuseWorkers? workers)
    {
        this.inputs = inputs;
        this.lengths = lengths;
        this.starts = starts;
        this.floats = floats;
        this.mono = mono;
        if (floats) inputFloats = [.. inputs.Select(v => v.GiveFloat())];   // before the rings fill: a ring carries what its chain gives
        rings = [.. inputs.Select(v => FuseBranch.For(v, workers))];
        Channels = inputs[0].Channels;
    }

    /// <summary>
    /// Makes the source of a join from the chains of its inputs, or says why it cannot be live: a part whose length the chain does not know (a sum, whose take the build measures) puts every
    /// later part at a frame that would be a guess.
    /// </summary>
    /// <param name="join">The join block.</param>
    /// <param name="value">Its values (its own, else the template's).</param>
    /// <param name="voices">The chain of each input, by its port (in1 to in8).</param>
    /// <param name="timing">The song's clock.</param>
    /// <param name="floats">The build writes a float take for this join (ample 3): the parts are float.</param>
    /// <param name="mono">The channel mode of the join is mono.</param>
    /// <param name="workers">The pool that renders the heavy inputs ahead, or null.</param>
    /// <returns>The source, or null with the reason (a sentence part after the block name).</returns>
    public static (JoinSource? Source, string Reason) Create(
        BlockNode join, Func<string, string> value, IReadOnlyDictionary<string, FuseChainVoice> voices, Ample.Audio.Streaming.StreamTiming timing, bool floats, bool mono,
        FuseWorkers? workers = null)
    {
        ArgumentNullException.ThrowIfNull(join);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(voices);
        ArgumentNullException.ThrowIfNull(timing);
        List<FuseChainVoice> chosen = [];
        List<long> lengths = [];
        for (int k = 1; k <= 8; k++)
        {
            if (!voices.TryGetValue("in" + k, out FuseChainVoice? voice)) continue;
            if (voice.Input is MixSource or SendSource or PlacedInput)
            {
                return (null, $"has a sum or a placed sound on in{k}, whose length is only known from its take: it plays from its take.");
            }

            long length = voice.LoopFrames;
            if (length <= 0) return (null, $"cannot tell how long the sound on in{k} lasts before it plays: it plays from its take.");
            chosen.Add(voice);
            lengths.Add(length);
        }

        if (chosen.Count == 0) return (null, "has no sound coming in: it plays from its take.");
        long gap = JoinTiming.Gap(value, chosen[0].Input.SampleRate, timing.SamplesPerBar, timing.BeatsPerBar);
        long[] starts = JoinTiming.Starts(lengths, gap);
        if (starts[^1] > (long)JoinTiming.MaxSeconds * chosen[0].Input.SampleRate) return (null, "would last longer than ten minutes: it plays from its take.");
        return (new JoinSource([.. chosen], [.. lengths], starts, floats, mono, workers), string.Empty);
    }

    /// <inheritdoc/>
    public int Channels { get; }

    /// <inheritdoc/>
    public TakeStream? FirstTake => inputs[0].Source;

    /// <inheritdoc/>
    public int SampleRate => inputs[0].Input.SampleRate;

    /// <summary>Gets the length of the whole join in frames: its lap.</summary>
    public long TotalFrames => starts[^1];

    /// <summary>Gets the ring of each input that is rendered ahead (W10), or null for one pulled here.</summary>
    public IReadOnlyList<FuseBranch?> Rings => rings;

    /// <summary>Gets the chains of the inputs, in the order of their ports.</summary>
    public IReadOnlyList<FuseChainVoice> Voices => inputs;

    // the part that holds a frame of the join, or -1 in a gap
    private int PartAt(long frame)
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (frame >= starts[k] && frame < starts[k] + lengths[k]) return k;
        }

        return -1;
    }

    // the frame where the part after a gap starts (the end of the join when none is left)
    private long NextStart(long frame)
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (starts[k] > frame) return starts[k];
        }

        return starts[^1];
    }

    /// <inheritdoc/>
    public int Contiguous()
    {
        int k = PartAt(at);
        if (k < 0) return (int)Math.Max(1, Math.Min(Gap, NextStart(at) - at));
        int ready = rings[k]?.Contiguous() ?? inputs[k].Input.Contiguous();
        return ready <= 0 ? 0 : (int)Math.Min(ready, starts[k] + lengths[k] - at);
    }

    /// <inheritdoc/>
    public long NextFrame() => PartAt(at) is var k and >= 0 && (rings[k]?.NextFrame() ?? inputs[k].Input.NextFrame()) < 0 ? -1 : at;

    /// <summary>Gets whether the chain of the part that sounds now has frames ready (a gap always has).</summary>
    /// <returns>True when a pull would find frames.</returns>
    public bool Ready() => PartAt(at) is var k and >= 0 ? rings[k]?.Ready() ?? inputs[k].Ready() : true;

    /// <inheritdoc/>
    public bool GiveFloat() => givesFloat = floats;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        int c = Channels, k = PartAt(at);
        int n;
        if (k < 0)
        {
            n = (int)Math.Min(frames, Math.Max(1, NextStart(at) - at));
            into[..(n * c)].Clear();
        }
        else
        {
            n = (int)Math.Min(frames, starts[k] + lengths[k] - at);
            Span<int> part = into[..(n * c)];
            part.Clear();
            int got = rings[k] is { } ring ? ring.Read(part, n) : inputs[k].Pull(part, n);
            if (got <= 0) return 0;
            n = Math.Min(n, got);
            Finish(into[..(n * c)], inputFloats.Length > 0 && inputFloats[k]);
        }

        at += n;
        if (at >= starts[^1]) at = 0;
        return n;
    }

    // the run as the reader above wants it: the floats of a float join (a 16-bit part is its steps / 32768, as the build decodes it), the channel mode, then 16-bit steps again for a reader of steps
    private void Finish(Span<int> run, bool partIsFloat)
    {
        if (!floats)
        {
            if (mono && Channels == 2) MeanSteps(run);
            return;
        }

        Span<float> asFloat = FloatBits.As(run);
        if (!partIsFloat)
        {
            for (int i = 0; i < run.Length; i++) asFloat[i] = run[i] / 32768f;
        }

        if (mono && Channels == 2)
        {
            for (int i = 0; i + 1 < asFloat.Length; i += 2) asFloat[i] = asFloat[i + 1] = (float)((asFloat[i] + (double)asFloat[i + 1]) / 2);
        }

        if (!givesFloat)
        {
            for (int i = 0; i < run.Length; i++) run[i] = FloatTake.Round(asFloat[i]);
        }
    }

    // Build's channel mode on 16-bit steps: both sides become their mean (integer division)
    private static void MeanSteps(Span<int> run)
    {
        for (int i = 0; i + 1 < run.Length; i += 2) run[i] = run[i + 1] = (short)((run[i] + run[i + 1]) / 2);
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (rings[k] is null) inputs[k].Input.ReadyNow();   // a ring's worker takes its seeks itself
        }
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
        for (int k = 0; k < inputs.Length; k++)
        {
            if (rings[k] is { } ring) ring.RetireAll();
            else inputs[k].RetireAll();
        }
    }

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        long whole = starts[^1];
        at = whole > 0 ? ((frame % whole) + whole) % whole : 0;
        for (int k = 0; k < inputs.Length; k++)
        {
            long own = at - starts[k];
            long target = own > 0 && own < lengths[k] ? own : 0;   // before its part, or after it: ready at its start
            if (rings[k] is { } ring) ring.SeekTo(target);
            else inputs[k].SeekTo(target);
        }
    }
}
