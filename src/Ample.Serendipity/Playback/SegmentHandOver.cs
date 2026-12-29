using Ample.Engine.Segments;

namespace Ample.Serendipity.Playback;

/// <summary>
/// An edit while a segment mode plays (live knobs, fix 4): the session opened on the new text takes over from the one that plays, in the output, as one voice.
/// The old sound plays on until the new input is ready at the place the old one has reached (frames before it are skipped), then the two cross over in a short
/// fade, so nothing is heard twice, louder or with a gap. Everything is allocated in the constructor; <see cref="Render"/> does not allocate or lock.
/// </summary>
public sealed class SegmentHandOver : IAudioVoice, MidiLive.ISongVoice
{
    /// <inheritdoc/>
    public bool IsSong => true;

    private const int Chunk = 2048;
    private readonly IAudioVoice old;
    private readonly SegmentInput oldInput;
    private readonly SegmentVoice next;
    private readonly int channels;
    private readonly int fade;
    private readonly long patience;
    private readonly Func<long, long>? placeOf;
    private readonly short[] skip = new short[Chunk], skipRight = new short[Chunk];
    private readonly float[] before, after;
    private int stage;   // 0: the old sound, while the new one catches up; 1: the fade; 2: the new sound alone
    private int faded;
    private long waited;
    private volatile bool jumped;

    /// <summary>Initializes a new instance of the <see cref="SegmentHandOver"/> class.</summary>
    /// <param name="old">The voice that plays now.</param>
    /// <param name="oldInput">The input whose place is heard now.</param>
    /// <param name="next">The voice of the new session, sought to that place (it is skipped on to where the old one is when it is ready).</param>
    /// <param name="channels">The channels of the output.</param>
    /// <param name="fadeFrames">The frames of the fade (output frames).</param>
    /// <param name="patienceFrames">After this many output frames the new sound takes over as it is, ready at the place or not.</param>
    /// <param name="placeOf">The frame of the new session for a frame of the old one, or null when they are the same.</param>
    public SegmentHandOver(
        IAudioVoice old, SegmentInput oldInput, SegmentVoice next, int channels, int fadeFrames, long patienceFrames, Func<long, long>? placeOf = null)
    {
        this.placeOf = placeOf;
        this.old = old ?? throw new ArgumentNullException(nameof(old));
        this.oldInput = oldInput ?? throw new ArgumentNullException(nameof(oldInput));
        this.next = next ?? throw new ArgumentNullException(nameof(next));
        this.channels = Math.Max(1, channels);
        fade = Math.Max(1, fadeFrames);
        patience = Math.Max(0, patienceFrames);
        before = new float[Chunk * this.channels];
        after = new float[Chunk * this.channels];
    }

    /// <inheritdoc/>
    public string Name => "pulse segments (an edit taking over)";

    /// <summary>Gets a value indicating whether the new sound plays alone (the old session may be let go).</summary>
    public bool Done => Volatile.Read(ref stage) == 2;

    /// <summary>Gets the place that is heard, as a frame of the new session: the old sound says it until the new one plays alone.</summary>
    public long Place => Done || jumped ? next.Input.Place : OldPlace;

    private long OldPlace => placeOf is null ? oldInput.Place : placeOf(oldInput.Place);

    /// <summary>Gets the voice that played before the edit.</summary>
    internal IAudioVoice Old => old;

    /// <summary>Gets the voice of the new session.</summary>
    internal SegmentVoice Next => next;

    /// <summary>
    /// What should be in the output for a voice that is there now: a hand-over that is done is only its new voice, so the next edit takes over from that voice,
    /// never from the finished hand-over (each edit would otherwise wrap the one before it and keep every old voice and session reachable).
    /// </summary>
    /// <param name="output">The voice in the output.</param>
    /// <returns>The new voice of a finished hand-over, else the voice itself.</returns>
    public static IAudioVoice Settled(IAudioVoice output) => output is SegmentHandOver { Done: true } done ? done.Next : output;

    /// <summary>A jump: the new sound takes over at once, without the fade (the jump has a gap of its own). Any thread.</summary>
    public void Jump() => jumped = true;

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        if (next.Paused) return true;   // a pause holds both where they are
        if (stage == 2 || jumped)
        {
            Volatile.Write(ref stage, 2);
            return next.Render(interleaved, frames);
        }

        int done = 0;
        while (done < frames)
        {
            int want = Math.Min(Chunk, frames - done);
            Span<float> into = interleaved.Slice(done * channels, want * channels);
            if (stage == 0 && Ready()) stage = 1;
            if (stage == 0)
            {
                old.Render(into, want);
                waited += want;
            }
            else if (stage == 1)
            {
                Cross(into, want);
            }
            else
            {
                next.Render(interleaved[(done * channels)..], frames - done);
                break;
            }

            done += want;
        }

        return true;
    }

    // the new input skips on to the place the old one is at; it is ready when it holds the frames the voice waits for there (or nothing more comes)
    private bool Ready()
    {
        SegmentInput input = next.Input;
        long at = OldPlace;
        while (input.Position < at)
        {
            int n = input.Pull(skip.AsSpan(0, (int)Math.Min(Chunk, at - input.Position)), skipRight.AsSpan(0, (int)Math.Min(Chunk, at - input.Position)));
            if (n == 0) break;
        }

        bool there = input.Position >= at && input.BufferedFrames > 0;
        bool enough = input.BufferedFrames >= next.ReserveFrames || input.Saturated || input.FedToEnd;
        return (there && enough) || waited >= patience;
    }

    private void Cross(Span<float> into, int frames)
    {
        Span<float> a = before.AsSpan(0, frames * channels), b = after.AsSpan(0, frames * channels);
        a.Clear();
        b.Clear();
        old.Render(a, frames);
        next.Render(b, frames);
        for (int f = 0; f < frames; f++)
        {
            float g = faded >= fade ? 1f : (float)faded / fade;
            if (faded < fade) faded++;
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                into[i] += (a[i] * (1f - g)) + (b[i] * g);
            }
        }

        if (faded >= fade) Volatile.Write(ref stage, 2);
    }
}
