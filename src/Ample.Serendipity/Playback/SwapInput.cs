namespace Ample.Serendipity.Playback;

/// <summary>
/// Pulse, a branch that comes in on its own (owner decision 2026-11-26): the bottom of a voice that plays one branch (a whole <see cref="FuseChainVoice"/>,
/// its effects included) and changes to another one at a song frame, on the audio thread, without the tree being made again. A branch whose notes or take
/// are not there yet plays its silent stand-in; when they are, the real branch is made off the audio thread, moved to the frame of the next bar line, and
/// heard from that very frame on (<see cref="ComeIn"/>). The other branches of the tree are not touched. Its frames are song frames.
/// </summary>
/// <param name="first">The branch that plays first.</param>
public sealed class SwapInput(FuseChainVoice first) : IFuseInput
{
    private FuseChainVoice current = first;
    private readonly int channels = first.Channels;   // every branch has the format of the first one
    private readonly int sampleRate = first.Input.SampleRate;
    private Next? next;
    private bool wantsFloat;   // the reader asked for floats: every branch that comes in is asked too, and a 16-bit one is widened
    private volatile bool currentFloat;   // the branch that plays gives float bit patterns
    private long frame;
    private int retired;
    private int fadeFrames;   // the audio thread's: the fade in of the branch that came in last, and how far it is
    private int fadeDone;
    private FuseChainVoice? leaving;   // the branch that went out and is still heard under the one that came in, until the fade is over
    private int[] leavingFrames = [];
    private int silentFrames = SilentAfter;   // how many frames in a row were silent up to here
    private volatile bool anyFrame;   // set by the thread that makes the tree or asks for whole frames, read by the one that pulls
    private volatile bool keptWhole;

    /// <summary>Gets the song frame of the next pull.</summary>
    public long Frame => Interlocked.Read(ref frame);

    /// <summary>Gets the branch that plays now.</summary>
    public FuseChainVoice Current => Volatile.Read(ref current);

    /// <summary>Gets whether a branch is heard here: it plays, or it fades out under the one that came in. Until then nobody may retire it.</summary>
    /// <param name="branch">The branch.</param>
    /// <returns>True while it is heard.</returns>
    public bool Plays(FuseChainVoice branch) => ReferenceEquals(Current, branch) || ReferenceEquals(Volatile.Read(ref leaving), branch);

    /// <summary>Gets whether the swap was retired (its tree went): a branch set after that is never heard (E2, #2551).</summary>
    public bool Retired => Volatile.Read(ref retired) == 1;

    /// <summary>Gets whether a branch waits to come in.</summary>
    public bool Waiting => Volatile.Read(ref next) is not null;

    /// <summary>
    /// Gets or sets the line a branch that is ready comes in at, from the frame this input plays now (H1, for a branch on a clock of its own: a clip of a
    /// Performance set comes in on the set's next bar); null for the song's line (<see cref="PulseProject.NextLine"/>).
    /// </summary>
    public Func<long, long>? LineAfter { get; set; }

    /// <summary>
    /// Gets or sets whether a branch that waits comes in at the next pull or seek, wherever that is: under a source that plays its input in another order
    /// (<see cref="PagedChain"/>) the line it waits for may never be reached.
    /// </summary>
    internal bool AtAnyFrame { get => anyFrame; set => anyFrame = value; }

    /// <summary>Gets or sets whether what is above it keeps or counts the frames: the rings of a branch wait for each other before the branch is moved, or they fill with silence.</summary>
    internal bool Whole { get => keptWhole; set => keptWhole = value; }

    /// <summary>
    /// Takes back the branch that waits to come in, if it has not come in yet (H7: a start that was taken back); the caller retires it. Any thread but the
    /// audio thread; the audio thread takes the branch in or this takes it back, never both.
    /// </summary>
    /// <returns>The branch taken back, or null when none waited (or it came in already).</returns>
    public FuseChainVoice? TakeBack() => Interlocked.Exchange(ref next, null)?.Branch;

    /// <inheritdoc/>
    public int Channels => channels;

    /// <inheritdoc/>
    public TakeStream? FirstTake => Current.Source;

    /// <inheritdoc/>
    public int SampleRate => sampleRate;

    /// <summary>
    /// Lets a branch come in at a song frame (any thread but the audio thread): it is moved there first, and heard from that frame on. False when the
    /// frame has already been pulled (ask again with a later bar line). The frame the audio thread stands on (<see cref="Frame"/>) is not pulled yet: the
    /// next pull takes the branch in from it. The audio thread stops on the frame of a branch that waits, so a lap that is set again there (a Pulse
    /// remake) must not count it as gone by, or the lap it replaced is lost with it and the lane runs out silent (the DJ lap that did not go round).
    /// </summary>
    /// <param name="branch">The branch.</param>
    /// <param name="at">The song frame.</param>
    /// <param name="fade">Frames the branch is faded in over from that frame (<c>pulse.come-in fade</c>); 0: none.</param>
    /// <param name="join">
    /// Whether the branch that plays goes on under it for a moment when it sounds there (10 ms, or the fade): the same block with other values would click. Not
    /// for a branch that ends where this one begins (the lap of a clip): it has nothing to give there.
    /// </param>
    /// <returns>Whether it will come in there.</returns>
    public bool ComeIn(FuseChainVoice branch, long at, int fade, bool join = false)
    {
        ArgumentNullException.ThrowIfNull(branch);
        if (at < Frame && !AtAnyFrame) return false;
        bool whole = Whole;
        if (whole) branch.KeepWholeUnder();
        branch.SeekTo(at);
        branch.ReadAs(Current);   // what is rendered ahead above the swap is ahead of this branch too
        Next set = new(branch, at, wantsFloat && branch.GiveFloat(), Math.Max(0, fade), whole, join ? new int[(fade > 0 ? fade : sampleRate / JoinShare) * channels] : null);
        Volatile.Write(ref next, set);
        if (at >= Frame || AtAnyFrame) return true;
        Interlocked.CompareExchange(ref next, null, set);   // the frame went by while it was set
        return false;
    }

    /// <inheritdoc/>
    public int Contiguous()
    {
        int ready = Current.Ready() ? 4096 : 0;
        return Volatile.Read(ref next) is { } n && !AtAnyFrame && n.At > Frame ? (int)Math.Min(ready, n.At - Frame) : ready;
    }

    /// <inheritdoc/>
    public long NextFrame() => Current.Ready() ? Frame : -1;

    /// <summary>
    /// Lets the branch that waits come in when its frame is the next one (only the thread that pulls).
    /// A pull does it by itself, but not when the frames are kept (<see cref="Whole"/>).
    /// </summary>
    internal void TakeIn()
    {
        long at = Frame;
        if (Volatile.Read(ref next) is not { } n || !(AtAnyFrame || at >= n.At) || !ReferenceEquals(Interlocked.CompareExchange(ref next, null, n), n)) return;
        bool late = Whole && !n.Whole;   // it was moved before anything above it asked for whole frames
        if (late) n.Branch.KeepWholeUnder();
        if (late || at != n.At) n.Branch.SeekTo(at);
        // a branch that is silent there leaves nothing to fade, and the first note of the new one keeps its attack
        bool joins = n.Join is { Length: > 0 } && silentFrames < SilentAfter && at == n.At && !AtAnyFrame && !Whole;
        leavingFrames = joins ? n.Join! : [];
        leavingFloat = currentFloat;
        Volatile.Write(ref leaving, joins ? Current : null);   // before the new one is there: it is heard all the time
        Volatile.Write(ref current, n.Branch);   // from this very frame on (the old one is retired by whoever set it); not when taken back (H7)
        currentFloat = n.Float;
        fadeFrames = joins ? leavingFrames.Length / channels : n.Fade;
        fadeDone = 0;
    }

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        long at = Frame;
        if (!Whole) TakeIn();
        else if (!AtAnyFrame && Volatile.Read(ref next) is { } due && at >= due.At) return 0;   // the writer of the ring above lets it in and waits for its rings first
        int want = Volatile.Read(ref next) is { } waiting && !AtAnyFrame ? (int)Math.Min(frames, waiting.At - at) : frames;
        int got = Current.Pull(into, Math.Max(1, want));
        if (wantsFloat && !currentFloat && got > 0) FloatBits.Widen(into[..(got * Channels)]);
        if (fadeDone < fadeFrames && got > 0) FadeIn(into, got, wantsFloat);
        if (got > 0)
        {
            silentFrames = SilentAtEnd(into, got);
            Interlocked.Add(ref frame, got);
        }

        return got;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
        Interlocked.Exchange(ref retired, 1);   // first (a full fence): a hand-over that sets a branch after this sees it and retires that branch itself
        Current.RetireAll();
        Volatile.Read(ref next)?.Branch.RetireAll();
    }

    /// <inheritdoc/>
    public void SeekTo(long songFrame)
    {
        // a jump is no join: the branch that came in is full at once
        if (leaving is not null) fadeDone = fadeFrames;
        End();
        silentFrames = SilentAfter;
        if (Volatile.Read(ref next) is { } n && (AtAnyFrame || songFrame >= n.At) && ReferenceEquals(Interlocked.CompareExchange(ref next, null, n), n))
        {
            if (Whole && !n.Whole) n.Branch.KeepWholeUnder();
            Volatile.Write(ref current, n.Branch);
            currentFloat = n.Float;
        }

        Interlocked.Exchange(ref frame, Math.Max(0, songFrame));
        Current.SeekTo(Frame);
    }

    /// <summary>
    /// Asks for float samples (ample 2): when the branch that plays gives floats, every branch that comes in later is asked too, and one that gives
    /// 16-bit samples is widened to the floats the build decodes them to.
    /// </summary>
    /// <returns>Whether the branch that plays gives floats.</returns>
    public bool GiveFloat()
    {
        currentFloat = Current.GiveFloat();
        wantsFloat = currentFloat;
        return wantsFloat;
    }

    // the first frames of a branch that came in rise from silence to full (a straight line), so it does not click in the middle of a note
    private void FadeIn(Span<int> into, int got, bool floats)
    {
        int n = Math.Min(got, fadeFrames - fadeDone);
        Span<int> under = Leaving(n, floats);
        for (int f = 0; f < n; f++)
        {
            double gain = (double)(fadeDone + f) / fadeFrames;
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                if (floats)
                {
                    double old = under.IsEmpty ? 0 : BitConverter.Int32BitsToSingle(under[i]) * (1 - gain);
                    into[i] = BitConverter.SingleToInt32Bits((float)((BitConverter.Int32BitsToSingle(into[i]) * gain) + old));
                }
                else
                {
                    into[i] = (int)Math.Round((into[i] * gain) + (under.IsEmpty ? 0 : under[i] * (1 - gain)));
                }
            }
        }

        fadeDone += n;
        if (fadeDone >= fadeFrames) End();
    }

    // the next frames of the branch that goes out; what it does not have is silence
    private Span<int> Leaving(int frames, bool floats)
    {
        if (leaving is not { } old) return [];
        Span<int> own = leavingFrames.AsSpan(0, frames * channels);
        own.Clear();
        for (int done = 0; done < frames;)
        {
            int got = old.Pull(own[(done * channels)..], frames - done);
            if (got <= 0) break;
            if (floats && !leavingFloat) FloatBits.Widen(own.Slice(done * channels, got * channels));
            done += got;
        }

        return own;
    }

    // how many frames up to here were silent: under half a step of 16 bits (the tail of a reverb in floats is never exactly 0)
    private int SilentAtEnd(ReadOnlySpan<int> pulled, int frames)
    {
        int silent = 0;
        for (; silent < Math.Min(frames, SilentAfter); silent++)
        {
            foreach (int v in pulled.Slice((frames - 1 - silent) * channels, channels))
            {
                if (wantsFloat ? Math.Abs(BitConverter.Int32BitsToSingle(v)) >= HalfStep : v != 0) return silent;
            }
        }

        return Math.Min(SilentAfter, silent < frames ? silent : silentFrames + frames);
    }

    private void End() => Volatile.Write(ref leaving, null);

    private bool leavingFloat;
    private const int JoinShare = 100;   // a hundredth of a second
    private const float HalfStep = 0.5f / 32768;
    private const int SilentAfter = 64;   // a tone goes through 0 for a frame or two: that is not silence

    private sealed record Next(FuseChainVoice Branch, long At, bool Float, int Fade, bool Whole, int[]? Join);
}
