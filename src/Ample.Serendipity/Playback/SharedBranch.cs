namespace Ample.Serendipity.Playback;

/// <summary>
/// One branch of a live tree that several places of the tree read (PULSE2): the same plan (<see cref="FusePlan.Signature"/>) under two buses and a send was
/// made once per place, so its instrument and its effects ran two to four times (Transcendence: 259 branches, 96 different). It is made once now, and every
/// place reads it through a <see cref="Tap"/>: the first tap that needs a frame pulls the branch, the others copy that frame from a short history. The taps
/// read at their own song frame (their rings are of different depths), so each gets the very samples a branch of its own would give.
/// </summary>
public sealed class SharedBranch
{
    private readonly FuseChainVoice branch;
    private int floatAsked;   // ample 2: a reader asked the branch for floats once (before anything plays)
    private bool floats;   // the branch gives float bit patterns; a tap whose reader reads 16 bits rounds them
    private readonly object gate = new();
    private readonly int[] history;   // the last frames the branch gave, interleaved, as a ring
    private readonly int capacity;
    private readonly int channels;
    private long head;   // the song frame the branch gives next
    private long start;   // the oldest song frame still in the history
    private int taps;
    private int live;
    private long misses;

    /// <summary>Initializes a new instance of the <see cref="SharedBranch"/> class.</summary>
    /// <param name="branch">The branch, made once.</param>
    /// <param name="historyFrames">How far a tap may be behind the first (the deepest path of rings of the tree, with room to spare).</param>
    public SharedBranch(FuseChainVoice branch, int historyFrames = 0)
    {
        this.branch = branch ?? throw new ArgumentNullException(nameof(branch));
        channels = branch.Channels;
        capacity = historyFrames > 0 ? historyFrames : Math.Max(4096, branch.Input.SampleRate * 3 / 2);
        history = new int[capacity * channels];
    }

    /// <summary>Gets the branch that is made once.</summary>
    public FuseChainVoice Branch => branch;

    /// <summary>Gets how many taps were made.</summary>
    public int Taps => Volatile.Read(ref taps);

    /// <summary>Gets the frames a tap could not be given (it was further behind than the history, or ahead of the branch): silence.</summary>
    public long Misses => Interlocked.Read(ref misses);

    /// <summary>A new place that reads the branch: a voice with one stage that passes the sound on, so it gets a ring of its own (the workers render it).</summary>
    /// <param name="name">The name of the stage (shown nowhere but the meters).</param>
    /// <returns>The voice.</returns>
    public FuseChainVoice Tap(string name)
    {
        bool first = Interlocked.Increment(ref taps) == 1;   // one tap walks into the branch (its meters, rings and takes), whoever comes first
        Interlocked.Increment(ref live);
        return new FuseChainVoice(new TapInput(this, first), [("pulse share " + name, new PassOn(), new BlockMeter())]) { MonoOut = branch.MonoOut };
    }

    // the frames of one tap at a song frame: from the history, or pulled from the branch when the tap is the first one there
    private int Read(ref long at, Span<int> into, int frames)
    {
        lock (gate)
        {
            if (at < start || at > head)
            {
                // behind the history, or ahead of the branch (a seek of another tap went before it): silence, so the tap keeps its time
                int gap = at < start ? (int)Math.Min(frames, start - at) : frames;
                into[..(gap * channels)].Clear();
                Interlocked.Add(ref misses, gap);
                at += gap;
                return gap;
            }

            if (at == head)
            {
                int want = Math.Min(frames, capacity);
                int got = branch.Pull(into, want);
                if (got <= 0) return 0;
                for (int f = 0; f < got; f++)
                {
                    int slot = (int)((head + f) % capacity) * channels;
                    for (int c = 0; c < channels; c++) history[slot + c] = into[(f * channels) + c];
                }

                head += got;
                start = Math.Max(start, head - capacity);
                at += got;
                return got;
            }

            int n = (int)Math.Min(frames, head - at);
            for (int f = 0; f < n; f++)
            {
                int slot = (int)((at + f) % capacity) * channels;
                for (int c = 0; c < channels; c++) into[(f * channels) + c] = history[slot + c];
            }

            at += n;
            return n;
        }
    }

    private bool HasFrames(long at)
    {
        lock (gate) return at < head && at >= start;
    }

    // a seek of one tap: inside what the branch gave, only the tap moves; else the branch moves there and the history starts again
    private void Seek(long frame)
    {
        lock (gate)
        {
            if (frame >= start && frame <= head) return;
            branch.SeekTo(frame);
            head = start = frame;
        }
    }

    private void Retire()
    {
        if (Interlocked.Decrement(ref live) == 0) branch.RetireAll();
    }

    /// <summary>One place that reads a shared branch, at its own song frame.</summary>
    // the first reader that asks for floats asks the branch; every tap then knows what the branch gives
    private bool AskFloat()
    {
        if (Interlocked.Exchange(ref floatAsked, 1) == 0) floats = branch.GiveFloat();
        return floats;
    }

    private sealed class TapInput(SharedBranch shared, bool first) : IFuseInput
    {
        private long frame;
        private int retired;

        public SharedBranch Shared => shared;

        public bool First => first;

        public int Channels => shared.channels;

        public TakeStream? FirstTake => shared.branch.Source;

        public int SampleRate => shared.branch.Input.SampleRate;

        public int Contiguous() => shared.HasFrames(Interlocked.Read(ref frame)) || shared.branch.Ready() ? 4096 : 0;

        public long NextFrame() => Contiguous() > 0 ? Interlocked.Read(ref frame) : -1;

        public int Pull(Span<int> into, int frames)
        {
            long at = Interlocked.Read(ref frame);
            int got = shared.Read(ref at, into, frames);
            Interlocked.Exchange(ref frame, at);
            if (shared.floats && !wantsFloat && got > 0) FloatBits.Round(into[..(got * Channels)]);   // this reader reads 16 bits
            return got;
        }

        private bool wantsFloat;

        public bool GiveFloat() => wantsFloat = shared.AskFloat();

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
            if (Interlocked.Exchange(ref retired, 1) == 0) shared.Retire();
        }

        public void SeekTo(long songFrame)
        {
            long to = Math.Max(0, songFrame);
            shared.Seek(to);
            Interlocked.Exchange(ref frame, to);
        }
    }

    /// <summary>Gets the shared branch a voice reads, when it is a tap (for the walks of the tree), and whether it is the first tap.</summary>
    /// <param name="voice">The voice.</param>
    /// <returns>The branch and whether this tap is the first, or null.</returns>
    public static (FuseChainVoice Branch, bool First)? Under(FuseChainVoice voice) =>
        voice?.Input is TapInput t ? (t.Shared.branch, t.First) : null;

    // passes the sound on as it is (the tap is heavy, so it gets a ring and is never pulled on the audio thread)
    private sealed class PassOn : Ample.Audio.Streaming.IStreamingEffect
    {
        public string BlockType => "pulse";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset()
        {
        }
    }
}
