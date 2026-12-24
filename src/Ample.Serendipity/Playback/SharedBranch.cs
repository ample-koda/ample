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
    private int[] history;   // the last frames the branch gave, interleaved, as a ring; it grows when taps lie further apart (Grow)
    private int capacity;
    private readonly int most;   // the most frames the history may grow to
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
        // a tap lies behind another by the rings between them: a few start buffers deep (Transcendence, 1 s: 2 s), so the history starts there
        capacity = historyFrames > 0 ? historyFrames : (int)Math.Max(branch.Input.SampleRate * 3L / 2, branch.Input.SampleRate * ((3L * FuseBranch.BackgroundMs) + 500) / 1000);
        most = Math.Max(capacity, branch.Input.SampleRate * MostSeconds);
        history = new int[capacity * channels];
    }

    /// <summary>The most seconds two taps of one branch may lie apart; the history grows up to this.</summary>
    public const int MostSeconds = 30;

    /// <summary>Gets how many frames the history holds now.</summary>
    public int HistoryFrames
    {
        get
        {
            lock (gate) return capacity;
        }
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
        return new FuseChainVoice(new TapInput(this, first), [(FuseBranch.ShareStage + name, new PassOn(), new BlockMeter())]) { MonoOut = branch.MonoOut };
    }

    // the frames of one tap at a song frame: from the history, or pulled from the branch when the tap is the first one there
    private int Read(ref long at, Span<int> into, int frames)
    {
        lock (gate)
        {
            if (at > head)
            {
                // ahead of the branch (its rings are deeper than the tap that pulled it, or a seek of a tap behind it went last): the branch is
                // pulled on to this tap's frame, and the history grows so the taps behind keep their frames (silence here never caught up)
                if (at - head > most - (head - start)) return Silence(ref at, into, frames);
                Grow(at - start);
                while (head < at)
                {
                    int step = (int)Math.Min(Math.Min(frames, capacity), at - head);
                    int pulled = branch.Pull(into, step);
                    if (pulled <= 0) return 0;
                    Keep(into, pulled);
                }
            }

            if (at < start)
            {
                // behind the history: the frames are gone, so silence up to the oldest one, and the history grows so this tap is not behind again
                Grow(head - at);
                return Silence(ref at, into, (int)Math.Min(frames, start - at));
            }

            if (at == head)
            {
                int want = Math.Min(frames, capacity);
                int got = branch.Pull(into, want);
                if (got <= 0) return 0;
                Keep(into, got);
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

    // the frames the branch just gave go into the history (inside the lock)
    private void Keep(ReadOnlySpan<int> frames, int got)
    {
        for (int f = 0; f < got; f++)
        {
            int slot = (int)((head + f) % capacity) * channels;
            for (int c = 0; c < channels; c++) history[slot + c] = frames[(f * channels) + c];
        }

        Volatile.Write(ref head, head + got);
        Volatile.Write(ref start, Math.Max(start, head - capacity));
    }

    // frames a tap cannot be given: silence, so the tap keeps its time (inside the lock)
    private int Silence(ref long at, Span<int> into, int gap)
    {
        into[..(gap * channels)].Clear();
        Interlocked.Add(ref misses, gap);
        at += gap;
        return gap;
    }

    // the history holds at least this many frames from now on, up to the most; the frames it holds stay (inside the lock)
    private void Grow(long frames)
    {
        long wanted = Math.Min(most, frames + (frames / 4) + 4096);
        if (wanted <= capacity) return;
        int next = (int)Math.Max(wanted, Math.Min(most, 2L * capacity));
        int[] grown = new int[next * channels];
        for (long f = start; f < head; f++)
        {
            int from = (int)(f % capacity) * channels, to = (int)(f % next) * channels;
            for (int c = 0; c < channels; c++) grown[to + c] = history[from + c];
        }

        history = grown;
        capacity = next;
    }

    private bool HasFrames(long at)
    {
        // no lock: a tap asks whether it has frames while another one renders the branch inside the lock (found in Forever Electric under load,
        // 2026-12-17); head and start only move under the lock, and a read that finds them moved asks again there
        return at < Volatile.Read(ref head) && at >= Volatile.Read(ref start);
    }

    // a seek of one tap: inside what the branch gave, only the tap moves; else the branch moves there and the history starts again
    private void Seek(long frame)
    {
        lock (gate)
        {
            if (frame >= start && frame <= head) return;
            branch.SeekTo(frame);
            Volatile.Write(ref start, frame);
            Volatile.Write(ref head, frame);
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

        public long Frame => Interlocked.Read(ref frame);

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

    /// <summary>Says to the branch of a tap who reads it (its meters follow the first tap); nothing for a voice that is no tap.</summary>
    /// <param name="voice">The voice that was made on the tap.</param>
    internal static void ReadBy(FuseChainVoice voice)
    {
        if (voice.Input is TapInput { First: true } tap) tap.Shared.branch.ReadBy(voice, null, () => Volatile.Read(ref tap.Shared.head) - tap.Frame);
    }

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
