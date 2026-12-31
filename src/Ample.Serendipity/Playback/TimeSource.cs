using Ample.Audio.Streaming;

namespace Ample.Serendipity.Playback;

/// <summary>
/// A block that plays its input in another order (reverse, rewind, chop, trim, cut) as a live source: which frames of the input a run is made of says its <see cref="TimeMap"/>,
/// and the chain of the input is played ahead in pages (<see cref="PagedChain"/>), so a block before it can be turned while it plays. A worker plays it ahead, as every
/// sum; when a page is not there yet the source has nothing ready, and the reader above waits. Its time is its own: frame 0 is the start of the block.
/// </summary>
public sealed class TimeSource : IFuseInput, IBranched
{
    /// <summary>The frames of a run.</summary>
    private const int Run = TakeStream.ChunkFrames;

    private const int Window = 4096;   // the frames of the output looked at in one time, to see what comes next
    private const int Ahead = 10 * PagedChain.PageFrames;   // how far ahead the pages are made
    private const int Work = 16 * Run;   // the frames of the input played per run: the pages that come next, a part at a time
    private const int Hurry = 32 * Run;   // and while the reader waits
    private readonly PagedChain[] chains;
    private readonly FuseChainVoice[] voices;
    private readonly FuseBranch?[] rings;
    private readonly TimeMap map;
    private bool stuck;   // the last look made nothing: no page worked on, no frame further
    private readonly bool floats;
    private readonly bool mono;
    private readonly Frames frames;
    private readonly double[] sound = new double[Run];
    private readonly double[] renewed = new double[Run];
    private readonly List<(int Input, long From, long To)> ranges = [];
    private readonly List<(int Input, long From, long To)> next = [];
    private readonly bool[] fades;
    private bool givesFloat;
    private long at;   // the frame the next pull starts at
    private long lap;   // one more each time it begins again or is moved
    private long looked;   // how many frames from there on have their pages

    /// <summary>Initializes a new instance of the <see cref="TimeSource"/> class.</summary>
    /// <param name="map">What the block plays of its inputs.</param>
    /// <param name="inputs">The chain of each input with the frames of its take and its warm-up: the sound, and the scratch sample of a rewind.</param>
    /// <param name="floats">Whether the build writes a float take for the block.</param>
    /// <param name="mono">Whether the channel mode of the block is mono.</param>
    public TimeSource(TimeMap map, IReadOnlyList<(FuseChainVoice Voice, long Length, int Warm)> inputs, bool floats, bool mono)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentOutOfRangeException.ThrowIfZero(inputs.Count);
        this.map = map;
        this.floats = floats;
        this.mono = mono;
        chains = [.. inputs.Select(i => new PagedChain(i.Voice, i.Length, i.Warm, floats))];
        voices = [.. inputs.Select(i => i.Voice)];
        rings = new FuseBranch?[voices.Length];   // the worker of the ring above plays them
        fades = new bool[voices.Length];
        frames = new Frames(chains);
        Channels = voices[0].Channels;
    }

    /// <summary>Gets the frames of the block: its lap.</summary>
    public long TotalFrames => map.Length;

    /// <inheritdoc/>
    public int Channels { get; }

    /// <inheritdoc/>
    public TakeStream? FirstTake => null;   // the time of a take under it is not the time of the block

    /// <inheritdoc/>
    public int SampleRate => voices[0].Input.SampleRate;

    /// <inheritdoc/>
    public IReadOnlyList<FuseChainVoice> Voices => voices;

    /// <inheritdoc/>
    public IReadOnlyList<FuseBranch?> Rings => rings;

    /// <summary>Says that a block has other values (any thread): when it is under this source, what was played ahead is played again.</summary>
    /// <param name="block">The block.</param>
    internal void Changed(string block)
    {
        foreach (PagedChain chain in chains)
        {
            if (chain.Voice.Tree().Any(v => v.SourceBlock == block || v.Makers.ContainsKey(block))) chain.Changed();
        }
    }

    /// <inheritdoc/>
    public bool Ready() => Prepare(Hurry);

    /// <inheritdoc/>
    public int Contiguous() => (int)Math.Min(Run, TotalFrames - at);

    /// <inheritdoc/>
    public long NextFrame() => at;

    /// <inheritdoc/>
    public bool GiveFloat() => givesFloat = floats;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        int n = Math.Min(frames, Contiguous());
        long end = 0;
        while (!Prepare(Work))
        {
            if (!FuseWorkers.MayWait || Array.Exists(chains, c => c.Moving) || !voices.All(v => v.Ready())) return 0;   // a worker looks again; nobody waits here on the audio thread

            // every voice says it is ready and nothing came of this look (a swap that leaves its branch to the writer above, a ring that waits for one under it):
            // no longer than this thread waits, then its caller looks again
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!stuck) end = 0;
            else if (end == 0) end = now + FuseWorkers.Patience;
            else if (now >= end) return 0;
            else Thread.Yield();
        }

        ranges.Clear();
        map.Reads(at, n, ranges);
        for (int i = 0; i < chains.Length; i++)
        {
            chains[i].Hear(ranges, i);
            fades[i] = chains[i].Renewed;
        }

        bool over = Array.IndexOf(fades, true) >= 0;
        Span<int> run = into[..(n * Channels)];
        for (int c = 0; c < Channels; c++) Render(c, n, sound, run);
        if (over)
        {
            // a page that is heard was made again with other values: over this run from the one to the other
            foreach (PagedChain chain in chains) chain.Renew();
            for (int c = 0; c < Channels; c++)
            {
                map.Render(at, c, this.frames, renewed.AsSpan(0, n));
                for (int f = 0; f < n; f++)
                {
                    int i = (f * Channels) + c;
                    double was = floats ? BitConverter.Int32BitsToSingle(run[i]) * 32768.0 : run[i], share = (f + 1.0) / n;
                    run[i] = Sample((was * (1 - share)) + (renewed[f] * share));
                }
            }
        }

        if (mono && Channels == 2) Mean(run);
        if (floats && !givesFloat) FloatBits.Round(run);
        at += n;
        looked = Math.Max(0, looked - n);
        if (at >= TotalFrames) (at, lap) = (0, lap + 1);   // the next lap: its pages were made ahead
        return n;
    }

    private void Render(int channel, int n, double[] with, Span<int> run)
    {
        map.Render(at, channel, frames, with.AsSpan(0, n));
        for (int f = 0; f < n; f++) run[(f * Channels) + channel] = Sample(with[f]);
    }

    // a sample as the build writes it: a float, or a 16-bit step
    private int Sample(double value) =>
        floats ? BitConverter.SingleToInt32Bits((float)(value / 32768)) : (int)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);

    // the mean of both sides, as the build's channel mode makes it
    private void Mean(Span<int> run)
    {
        for (int i = 0; i + 1 < run.Length; i += 2)
        {
            run[i] = run[i + 1] = floats
                ? BitConverter.SingleToInt32Bits((float)((BitConverter.Int32BitsToSingle(run[i]) + (double)BitConverter.Int32BitsToSingle(run[i + 1])) / 2))
                : (run[i] + run[i + 1]) / 2;
        }
    }

    // plays some of what is wanted next; true when the next run has its pages
    private bool Prepare(int budget)
    {
        stuck = true;
        foreach (PagedChain chain in chains)
        {
            if (!chain.Look()) continue;
            looked = 0;
            stuck = false;
        }

        for (int left = budget; left > 0 && looked < Math.Min(Ahead, TotalFrames + Window);)
        {
            long from = (at + looked) % TotalFrames;
            int n = (int)Math.Min(Window, TotalFrames - from);
            next.Clear();
            map.Reads(from, n, next);
            if (Missing() is not { } wanted)
            {
                looked += n;
                stuck = false;
                continue;
            }

            int still = chains[wanted.Input].Work(wanted.Page, left);
            if (still == left) break;   // the chain has nothing ready
            left = still;
            stuck = false;
        }

        if (looked >= Math.Min(Ahead, TotalFrames + Window))
        {
            // all that comes next is there: time for what was kept with a gap
            foreach (PagedChain chain in chains)
            {
                if (!chain.Again(lap)) continue;
                looked = 0;
                stuck = false;
            }
        }

        ranges.Clear();
        map.Reads(at, Contiguous(), ranges);
        foreach ((int input, long a, long b) in ranges)
        {
            if (chains[input].Has(a, b)) continue;
            if (looked > 0) looked = 0;   // it was there and went: look again from here
            return false;
        }

        return true;
    }

    // the first page of the ranges that is still to be made
    private (int Input, long Page)? Missing()
    {
        foreach ((int input, long from, long to) in next)
        {
            for (long p = from / PagedChain.PageFrames; p * PagedChain.PageFrames < to; p++)
            {
                if (!chains[input].Fresh(p)) return (input, p);
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
        foreach (FuseChainVoice voice in voices) voice.Input.ReadyNow();
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
        foreach (FuseChainVoice voice in voices) voice.RetireAll();
    }

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        at = ((frame % TotalFrames) + TotalFrames) % TotalFrames;
        looked = 0;
        lap++;
        foreach (PagedChain chain in chains) chain.Jump();
    }

    private sealed class Frames(PagedChain[] chains) : ITimeFrames
    {
        public double At(int input, int channel, long frame) => chains[input].At(channel, frame);
    }
}
