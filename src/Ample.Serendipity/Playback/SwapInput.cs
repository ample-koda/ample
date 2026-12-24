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

    /// <summary>Gets the song frame of the next pull.</summary>
    public long Frame => Interlocked.Read(ref frame);

    /// <summary>Gets the branch that plays now.</summary>
    public FuseChainVoice Current => Volatile.Read(ref current);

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
    /// <returns>Whether it will come in there.</returns>
    public bool ComeIn(FuseChainVoice branch, long at, int fade)
    {
        ArgumentNullException.ThrowIfNull(branch);
        if (at < Frame) return false;
        branch.SeekTo(at);
        branch.ReadAs(Current);   // what is rendered ahead above the swap is ahead of this branch too
        Next set = new(branch, at, wantsFloat && branch.GiveFloat(), Math.Max(0, fade));
        Volatile.Write(ref next, set);
        if (at >= Frame) return true;
        Interlocked.CompareExchange(ref next, null, set);   // the frame went by while it was set
        return false;
    }

    /// <inheritdoc/>
    public int Contiguous()
    {
        int ready = Current.Ready() ? 4096 : 0;
        return Volatile.Read(ref next) is { } n && n.At > Frame ? (int)Math.Min(ready, n.At - Frame) : ready;
    }

    /// <inheritdoc/>
    public long NextFrame() => Current.Ready() ? Frame : -1;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        long at = Frame;
        if (Volatile.Read(ref next) is { } n && at >= n.At && ReferenceEquals(Interlocked.CompareExchange(ref next, null, n), n))
        {
            Volatile.Write(ref current, n.Branch);   // from this very frame on (the old one is retired by whoever set it); not when taken back (H7)
            currentFloat = n.Float;
            fadeFrames = n.Fade;
            fadeDone = 0;
        }

        int want = Volatile.Read(ref next) is { } waiting ? (int)Math.Min(frames, waiting.At - at) : frames;
        int got = Current.Pull(into, Math.Max(1, want));
        if (wantsFloat && !currentFloat && got > 0) FloatBits.Widen(into[..(got * Channels)]);
        if (fadeDone < fadeFrames && got > 0) FadeIn(into, got, wantsFloat);
        if (got > 0) Interlocked.Add(ref frame, got);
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
        if (Volatile.Read(ref next) is { } n && songFrame >= n.At && ReferenceEquals(Interlocked.CompareExchange(ref next, null, n), n))
        {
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
        for (int f = 0; f < n; f++)
        {
            double gain = (double)(fadeDone + f) / fadeFrames;
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                into[i] = floats ? BitConverter.SingleToInt32Bits((float)(BitConverter.Int32BitsToSingle(into[i]) * gain)) : (int)Math.Round(into[i] * gain);
            }
        }

        fadeDone += n;
    }

    private sealed record Next(FuseChainVoice Branch, long At, bool Float, int Fade);
}
