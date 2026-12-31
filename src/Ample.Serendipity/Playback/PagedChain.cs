using System.Runtime.CompilerServices;
using Ample.Audio.Streaming;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The frames of a live chain in any order, for a source that plays them in another order (<see cref="TimeSource"/>). The chain is played ahead in pages that are kept: on from where
/// it stands when that is the page asked for, else from a place before it, unheard, so its effects are warm there (as after a jump in the song). One thread plays it: whoever pulls the
/// source. Any thread may say that the chain changed (<see cref="Changed"/>): its pages
/// are then made again, first the one that is heard, and the reader goes over to it (<see cref="Renewed"/>).
/// </summary>
internal sealed class PagedChain
{
    /// <summary>The frames of a page.</summary>
    public const int PageFrames = 16384;

    private const int Edge = 480;   // the frames over which a page goes on from another run of the chain
    private const int Kept = 64;   // the most pages kept
    private const int Longest = 8;   // the most pages made in one run back
    private const int Step = 4096;   // the most frames per pull
    private readonly FuseChainVoice voice;
    private readonly long length;
    private readonly int warm;
    private readonly int channels;
    private readonly bool floats;
    private readonly Dictionary<long, Page> pages = [];
    private readonly HashSet<long> heard = [];   // the pages of the run that was heard last
    private readonly HashSet<long> now = [];
    private readonly int[] unheard;
    private readonly int[] before;   // the last frames given before the place the chain stands at
    private readonly int[] carry;   // the frames after the page made last: the next page begins with them
    private long place = -1;   // the frame the chain gives next, or -1: it must be moved
    private long drop;   // the frames of a warm-up that are still to be dropped
    private long run;
    private readonly Stack<int[]> free = [];
    private Page? making;
    private long wantedEpoch;   // any thread
    private long seen;   // the wanted epoch at the last look
    private long epoch;   // one more for every change that was seen: the pages of before are stale
    private int state;   // which chains and branches are under it, as far as that can change by itself (a Pulse branch that came in)
    private long skipped;   // of those the ones that came from a move under it: what comes after such a one is late
    private long missed;   // the gaps its rings had given (their underruns) when the chain was moved last: one more since then is in the page, or in what its effects remember
    private readonly HashSet<long> gaps = [];   // the pages that were made again once because of that
    private readonly long[] again;   // of each page: the lap in which it was asked once more because it was kept with a gap (one place each: nothing is allocated while it plays)
    private bool silent;   // a page is kept with a gap
    private long worked;   // PlacesAhead.Worked when the chain was moved last
    private long loose;   // the pieces of its blocks that were not the build's by then (a count that was behind): one more since then is in the page, as with a gap
    private int back = 1;   // the pages of the next run back: more each time, so the first is there soon
    private long lastMade = -1;

    /// <summary>Initializes a new instance of the <see cref="PagedChain"/> class.</summary>
    /// <param name="voice">The chain; from now on only this pulls it.</param>
    /// <param name="length">The frames of its take in the build; it is silent from its own end to there.</param>
    /// <param name="warm">The frames its live blocks run unheard before a place it is moved to.</param>
    /// <param name="floats">Whether the reader wants the floats of the chain, if it makes them.</param>
    public PagedChain(FuseChainVoice voice, long length, int warm, bool floats)
    {
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        voice.LastUntil(length);
        this.voice = voice;
        this.length = length;
        this.warm = Math.Max(Edge, voice.StageCount > 0 || voice.Input is IBranched or PlacedInput ? warm : 0);
        this.floats = floats && voice.GiveFloat();
        channels = voice.Channels;
        unheard = new int[Step * channels];
        before = new int[Edge * channels];
        carry = new int[Edge * channels];
        again = new long[((length - 1) / PageFrames) + 1];
        Array.Fill(again, -1);
        state = State();
    }

    /// <summary>Gets the chain.</summary>
    public FuseChainVoice Voice => voice;

    /// <summary>Gets the frames of the take.</summary>
    public long Length => length;

    /// <summary>Says that a block of the chain has other values (any thread): what was played ahead is played again.</summary>
    public void Changed() => Interlocked.Increment(ref wantedEpoch);

    /// <summary>A sample on the 16-bit scale; its page must be there (<see cref="Has"/>).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="frame">The frame.</param>
    /// <returns>The sample.</returns>
    public double At(int channel, long frame)
    {
        long index = frame / PageFrames;
        if (last is null || last.Index != index) last = pages[index];
        int value = last.Data[(((int)(frame - (index * PageFrames))) * channels) + Math.Min(channel, channels - 1)];
        return floats ? BitConverter.Int32BitsToSingle(value) * 32768.0 : value;
    }

    private Page? last;

    /// <summary>Whether the pages of a range are there.</summary>
    /// <param name="from">The first frame.</param>
    /// <param name="to">The frame after the last one.</param>
    /// <returns>True when they are.</returns>
    public bool Has(long from, long to)
    {
        for (long p = from / PageFrames; p * PageFrames < to; p++)
        {
            if (!pages.ContainsKey(p)) return false;
        }

        return true;
    }

    /// <summary>Says which ranges are heard now: their pages stay as they are until another run is heard.</summary>
    /// <param name="ranges">The ranges of the run.</param>
    /// <param name="input">The input they must be of.</param>
    public void Hear(List<(int Input, long From, long To)> ranges, int input)
    {
        now.Clear();
        foreach ((int of, long from, long to) in ranges)
        {
            if (of != input) continue;
            for (long p = from / PageFrames; p * PageFrames < to; p++) now.Add(p);
        }

        foreach (long p in heard)
        {
            if (!now.Contains(p) && pages.TryGetValue(p, out Page? was) && was.Later is { } later) Put(later);
        }

        heard.Clear();
        heard.UnionWith(now);
    }

    /// <summary>Whether a page that is heard was made again, with other values, since it began to sound.</summary>
    public bool Renewed
    {
        get
        {
            foreach (long p in heard)
            {
                if (pages.TryGetValue(p, out Page? was) && was.Later is not null) return true;
            }

            return false;
        }
    }

    /// <summary>Lets the pages that were made again take the place of the ones that are heard (the reader goes over from the one to the other).</summary>
    public void Renew()
    {
        foreach (long p in heard)
        {
            if (pages.TryGetValue(p, out Page? was) && was.Later is { } later) Put(later);
        }
    }

    /// <summary>Forgets what is heard: another place comes next.</summary>
    public void Jump()
    {
        Renew();
        heard.Clear();
        back = 1;
    }

    /// <summary>Looks whether the chain changed since the last look: then every page is to be made again.</summary>
    /// <returns>True when it changed.</returns>
    public bool Look()
    {
        int under = State();
        long wanted = Interlocked.Read(ref wantedEpoch);
        if (under == state && wanted == seen) return Counted();
        if (under != state) place = -1;   // a branch that came in stands somewhere else
        if (making is { } half)
        {
            free.Push(half.Data);
            place = -1;   // it stands in the middle of a page
        }

        (state, seen, making, back, drop) = (under, wanted, null, 1, 0);
        epoch++;
        gaps.Clear();
        return true;
    }

    // the pages that were made while a count was behind are made again when counts have their places since: not before, or they would be made again and again
    // and hold up the others. Each time only after more counts are there, so it ends
    private bool Counted()
    {
        long now = PlacesAhead.Worked;
        bool any = false;
        foreach (Page kept in pages.Values)
        {
            if ((kept.Later ?? kept) is not { Loose: { } then } page || then == now || page.Epoch != epoch) continue;
            page.Epoch = -1;
            any = true;
        }

        if (any && making is null) place = -1;   // what its blocks remember is of that run too
        return any;
    }

    /// <summary>
    /// Asks the pages that are kept with a gap once more, each of them once in a lap: when all that comes next is there, so the machine has time. Without this a page that was late
    /// twice was silent in every lap, long after the machine was in time again.
    /// </summary>
    /// <param name="lap">The lap that is heard.</param>
    /// <returns>True when a page is to be made again.</returns>
    public bool Again(long lap)
    {
        if (!silent) return false;
        silent = false;
        bool any = false;
        foreach (Page kept in pages.Values)
        {
            if ((kept.Later ?? kept) is not { Gap: true } page) continue;
            silent = true;
            if (page.Epoch != epoch || again[page.Index] == lap) continue;
            again[page.Index] = lap;
            gaps.Remove(page.Index);
            page.Epoch = -1;
            any = true;
        }

        if (any && making is null) place = -1;   // what its blocks remember is of that run too
        return any;
    }

    /// <summary>Whether a page is as the chain plays now.</summary>
    /// <param name="page">The page.</param>
    /// <returns>False when it is still to be made.</returns>
    public bool Fresh(long page) => pages.TryGetValue(page, out Page? there) && (there.Epoch == epoch || there.Later?.Epoch == epoch);

    /// <summary>Works on the page that is wanted first, for at most some frames of the chain.</summary>
    /// <param name="wanted">The page that is wanted first.</param>
    /// <param name="budget">The most frames the chain plays for it.</param>
    /// <returns>The frames that are left of the budget; the budget itself when the chain has nothing ready.</returns>
    public int Work(long wanted, int budget)
    {
        if (making is null) Begin(wanted);
        int left = budget;
        while (left > 0 && making is { } page)
        {
            if (drop > 0)
            {
                int dropped = Pull(unheard, (int)Math.Min(Math.Min(drop, Step), left));
                if (dropped <= 0) return left;
                Remember(unheard, dropped);
                drop -= dropped;
                left -= dropped;
                continue;
            }

            if (!page.Begun) Start(page);
            // the page, and the first frames after it: the page that is played after it, when it is of another run, begins there
            long end = Math.Min(length, ((page.Index + 1) * PageFrames) + Edge);
            if (place >= end)
            {
                Finish(page, wanted);
                continue;
            }

            int n = (int)Math.Min(Math.Min(end - place, Step), left);
            long late = Misses();
            int got = Pull(unheard, n);
            if (got <= 0) return left;
            long offset = place - got - (page.Index * PageFrames);
            int inPage = (int)Math.Clamp(PageFrames - offset, 0, got);
            if (inPage > 0) page.Missed += Misses() - late;
            if (inPage > 0) unheard.AsSpan(0, inPage * channels).CopyTo(page.Data.AsSpan((int)offset * channels));
            if (inPage < got) unheard.AsSpan(inPage * channels, (got - inPage) * channels).CopyTo(page.After.AsSpan((int)(offset + inPage - PageFrames) * channels));
            left -= got;
        }

        return left;
    }

    // the page to make: on from where the chain stands, or a run that ends with the wanted page when the pages are read backwards
    private void Begin(long wanted)
    {
        long first = wanted;
        if (place < 0 || place != Math.Min(length, (wanted * PageFrames) + Edge) || lastMade != wanted - 1)
        {
            if (lastMade == wanted + 1 || heard.Contains(wanted + 1) || wanted == (length - 1) / PageFrames)
            {
                while (wanted - first + 1 < back && first > 0 && !Fresh(first - 1)) first--;
                back = Math.Min(Longest, back * 2);
            }

            long start = first * PageFrames, from = Math.Max(0, start - warm);
            (worked, loose) = (PlacesAhead.Worked, Loose());   // before the seek: rings make sound from then on
            foreach (SwapInput swap in Swaps()) swap.AtAnyFrame = true;
            voice.KeepWholeUnder();
            voice.SeekTo(from);
            moving = true;
            state = State();   // a branch that waited has come in with this seek
            (missed, skipped) = (Misses(), Skips());   // before the warm-up: an echo or a compressor keeps a gap in there for the page too, and the next page begins with frames of this run
            place = from;
            drop = start - from;
            run++;
            Array.Clear(before);
            making = new Page(first, run, epoch, channels, Room()) { Moved = true };
            return;
        }

        making = new Page(wanted, run, epoch, channels, Room());
    }

    // the first frames of a page: those the chain gave after the page before it
    private void Start(Page page)
    {
        page.Begun = true;
        before.CopyTo(page.Before, 0);
        if (!page.Moved) carry.CopyTo(page.Data, 0);
    }

    private void Finish(Page page, long wanted)
    {
        int inPage = (int)Math.Min(PageFrames, length - (page.Index * PageFrames));
        if (inPage >= Edge) page.Data.AsSpan((inPage - Edge) * channels, Edge * channels).CopyTo(before);
        page.After.CopyTo(carry, 0);
        lastMade = page.Index;
        // a worker under it was late, so there is silence in the page or in the run up to it. It is kept, so it is made once more (once: a machine that is too slow goes on), and
        // when that is late too it is heard as it is and asked again when there is time (Again)
        page.Gap = Misses() != missed;
        silent |= page.Gap;
        if (!page.Gap) gaps.Remove(page.Index);
        else if (gaps.Add(page.Index)) page.Epoch = -1;
        bool gap = page.Epoch < 0;
        if (Loose() != loose) page.Loose = worked;   // it is heard meanwhile, and made again (Counted)
        // another run of the chain is not exactly where the run beside it was (its warm-up is not the whole song, a knob was turned): the page goes over from it without a step
        if (Beside(page.Index - 1, page) is { } earlier) Blend(earlier.After, page.Data.AsSpan(0, Edge * channels), rising: true);
        if (Beside(page.Index + 1, page) is { } later && inPage == PageFrames) Blend(later.Before, page.Data.AsSpan((PageFrames - Edge) * channels, Edge * channels), rising: false);
        if (gap && pages.ContainsKey(page.Index)) free.Push(page.Data);   // the page that is there sounds on until this one is made without a gap
        else if (page.Gap && Better(page) is { } better)
        {
            free.Push(page.Data);
            better.Epoch = epoch;   // it stays, with its gap: asked again in another lap
        }
        else if (heard.Contains(page.Index) && pages.TryGetValue(page.Index, out Page? played))
        {
            if (played.Later is { } older) free.Push(older.Data);
            played.Later = page;
        }
        else Put(page);
        bool more = !gap && Skips() == skipped && page.Index < wanted && place < length;
        making = more ? new Page(page.Index + 1, run, epoch, channels, Room()) : null;
        if (page.Loose is { } then && then != PlacesAhead.Worked) (place, making) = (-1, null);   // the counts came: the next page is a new run, with them
        if (gap || place >= length || Skips() != skipped) place = -1;   // past its end the chain begins again: the next page is a new run (after a gap too: the frames after it may be silent)
    }

    // the page that is there already, of the same values, when a try after it has more silence of its own. A gap is counted for the whole run, so a page can be marked while all of
    // its own frames are whole
    private Page? Better(Page page) =>
        pages.TryGetValue(page.Index, out Page? there) && (there.Later ?? there) is var kept
        && Stays(kept.Made == page.Made, kept.Loose is not null, kept.Gap, kept.Missed, page.Missed) ? kept : null;

    /// <summary>Whether a page that is there stays when it was made once more and that try had a gap.</summary>
    /// <param name="sameValues">Whether both are of the same values: no edit and no other branch came between them (a jump changes nothing in a page).</param>
    /// <param name="loose">Whether the one that is there is not the sound of the build: made while a count was behind.</param>
    /// <param name="gap">Whether the run of the one that is there had a gap.</param>
    /// <param name="missed">The gaps while the frames of the one that is there were pulled.</param>
    /// <param name="missedNow">The same of the new try.</param>
    /// <returns>True when the new try goes away.</returns>
    internal static bool Stays(bool sameValues, bool loose, bool gap, long missed, long missedNow) => sameValues && !loose && (!gap || missed < missedNow);

    // the page next to one, when it is of another run and is heard, or is as the chain plays now
    private Page? Beside(long index, Page page)
    {
        if (!pages.TryGetValue(index, out Page? there)) return null;
        there = there.Later ?? there;
        if (there.Gap || page.Gap) return null;   // its edge may be silence: the page beside it would keep that, also when this one is made again
        return there.Run != page.Run && (there.Epoch == epoch || heard.Contains(index)) ? there : null;
    }

    private void Blend(int[] other, Span<int> into, bool rising)
    {
        for (int f = 0; f < Edge; f++)
        {
            double own = (rising ? f + 1 : Edge - f) / (Edge + 1.0);
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                if (into[i] == other[i]) continue;   // the same sound: not a bit is changed
                into[i] = floats
                    ? BitConverter.SingleToInt32Bits((float)((BitConverter.Int32BitsToSingle(into[i]) * own) + (BitConverter.Int32BitsToSingle(other[i]) * (1 - own))))
                    : (int)Math.Round((into[i] * own) + (other[i] * (1 - own)));
            }
        }
    }

    // the samples of a page, silent: those of a page that went when there is one
    private int[] Room()
    {
        if (!free.TryPop(out int[]? data)) return new int[PageFrames * channels];
        Array.Clear(data);
        return data;
    }

    private void Put(Page page)
    {
        if (pages.TryGetValue(page.Index, out Page? replaced)) free.Push(replaced.Data);
        pages[page.Index] = page;
        if (last?.Index == page.Index) last = null;
        if (pages.Count <= Kept) return;
        // the page that was made longest ago goes, not one that is heard
        long oldest = -1, stamp = long.MaxValue;
        foreach ((long index, Page p) in pages)
        {
            if (p.Stamp < stamp && index != page.Index && !heard.Contains(index)) (oldest, stamp) = (index, p.Stamp);
        }

        if (oldest >= 0 && pages.Remove(oldest, out Page? gone)) free.Push(gone.Data);
        if (last?.Index == oldest) last = null;
    }

    private int Pull(int[] into, int frames)
    {
        if (moving && !Arrived()) return 0;
        voice.Input.ReadyNow();
        if (!voice.Ready()) return 0;
        int got = voice.Pull(into, frames);
        if (got > 0) place += got;
        return got;
    }

    /// <summary>Gets whether the chain is still on its way to the place it was moved to: there is nothing to play yet.</summary>
    public bool Moving => moving;

    private bool moving;   // the chain was moved, and a ring under it may still be on its way

    // whether every ring under the chain is at the place of the last move: what a ring gives before that is silence, and the frames after it would come late
    private bool Arrived()
    {
        foreach (FuseBranch ring in voice.Branches(throughSwaps: true))
        {
            if (!ring.Settle()) return false;
        }

        moving = false;
        return true;
    }

    private void Remember(int[] given, int frames)
    {
        int n = Math.Min(frames, Edge);
        before.AsSpan(n * channels).CopyTo(before);
        given.AsSpan((frames - n) * channels, n * channels).CopyTo(before.AsSpan((Edge - n) * channels));
    }

    private IEnumerable<SwapInput> Swaps() => voice.Tree().Select(v => (v.Input is PlacedInput placed ? placed.Inner : v.Input) as SwapInput).OfType<SwapInput>();

    private long Skips()
    {
        long all = 0;
        foreach (FuseBranch ring in voice.Branches(throughSwaps: true)) all += ring.SeekGaps;
        return all;
    }

    private long Misses()
    {
        long all = 0;
        foreach (FuseBranch ring in voice.Branches(throughSwaps: true)) all += ring.Underruns + ring.SeekGaps + ring.Faults;
        return all;
    }

    private long Loose()
    {
        long all = 0;
        foreach (FuseChainVoice under in voice.Tree()) all += under.NotTheBuild;
        return all;
    }

    // which chains play under this one: another number when a branch of Pulse came in or waits to
    private int State()
    {
        HashCode code = default;
        foreach (SwapInput swap in Swaps())
        {
            code.Add(RuntimeHelpers.GetHashCode(swap.Current));
            code.Add(swap.Waiting);
        }

        return code.ToHashCode();
    }

    private sealed class Page(long index, long run, long epoch, int channels, int[] data)
    {
        private static long made;

        public long Index => index;

        public long Run => run;

        public long Epoch { get; set; } = epoch;

        public long Made { get; } = epoch;   // the values it was made of, also when it is to be made again

        public long Missed { get; set; }   // the gaps of its own frames, as far as they were counted while those were pulled

        public long Stamp { get; } = Interlocked.Increment(ref made);

        public long? Loose { get; set; }   // a count was behind while it was made: PlacesAhead.Worked at the start of its run

        public int[] Data => data;

        public int[] Before { get; } = new int[Edge * channels];   // what the run gave before the page

        public int[] After { get; } = new int[Edge * channels];   // and after it

        public bool Gap { get; set; }   // a worker was late while it was made: there may be silence in it

        public bool Moved { get; init; }   // the first page after a move of the chain

        public bool Begun { get; set; }

        public Page? Later { get; set; }   // the page made again while this one was heard
    }
}
