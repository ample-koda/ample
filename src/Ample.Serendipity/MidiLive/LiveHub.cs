using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The sound of a live instrument for the chains that read it (plan M25, round 2): it is made once, whatever number of branches (a dry line and a reverb send) read it.
/// The frames are kept a while in a ring; each <see cref="LiveTap"/> reads at its own place. The audio thread only.
/// </summary>
internal sealed class LiveHub
{
    private const int Ring = 1 << 16;   // frames: more than a second, far over the look-ahead of any branch
    private const int Most = 4096;

    private readonly LiveEngine engine;
    private readonly ILiveSends? sends;
    private readonly float[] main = new float[Ring * 2];
    private readonly float[] send;
    private readonly float[] chorus;
    private readonly float[] piece = new float[Most * 2];
    private long made;

    /// <summary>Initializes a new instance of the <see cref="LiveHub"/> class.</summary>
    /// <param name="engine">The sound.</param>
    /// <param name="withSends">Whether a branch reads the sends of a SoundFont.</param>
    public LiveHub(LiveEngine engine, bool withSends)
    {
        this.engine = engine;
        sends = withSends ? engine as ILiveSends : null;
        if (sends is not null) sends.WithSends = true;
        send = sends is null ? [] : new float[Ring * 2];
        chorus = sends is null ? [] : new float[Ring * 2];
    }

    /// <summary>Gets the frames made so far: a tap that starts now starts here.</summary>
    public long Made => made;

    /// <summary>Gets the rate.</summary>
    public int Rate => engine.Rate;

    /// <summary>Gets a value indicating whether the build gives the block one channel.</summary>
    public bool Mono => engine.Mono;

    /// <summary>Copies frames of an output, making the ones that are not there yet.</summary>
    /// <param name="output">The output that is read: null or audio, send or chorus.</param>
    /// <param name="from">The first frame.</param>
    /// <param name="into">Left and right for each frame.</param>
    public void Read(string? output, long from, Span<float> into)
    {
        int frames = into.Length / 2;
        while (made < from + frames) Make((int)Math.Min(Most, from + frames - made));
        float[] ring = output == "send" ? send : output == "chorus" ? chorus : main;
        if (ring.Length == 0 || from < made - Ring)
        {
            into.Clear();   // an output this sound does not have, or a place that is gone
            return;
        }

        int at = (int)(from & (Ring - 1)), first = Math.Min(frames, Ring - at);
        ring.AsSpan(at * 2, first * 2).CopyTo(into);
        ring.AsSpan(0, (frames - first) * 2).CopyTo(into[(first * 2)..]);
    }

    private void Make(int frames)
    {
        Span<float> p = piece.AsSpan(0, frames * 2);
        p.Clear();
        engine.Render(p, frames, 2);
        Keep(main, p);
        if (sends is not null)
        {
            Keep(send, sends.Send);
            Keep(chorus, sends.Chorus);
        }

        made += frames;
    }

    private void Keep(float[] ring, ReadOnlySpan<float> frames)
    {
        int at = (int)(made & (Ring - 1)), count = frames.Length / 2, first = Math.Min(count, Ring - at);
        frames[..(first * 2)].CopyTo(ring.AsSpan(at * 2));
        frames[(first * 2)..].CopyTo(ring);
    }
}

/// <summary>One reader of a <see cref="LiveHub"/>: the live instrument as the source of a chain, where the song has the block.</summary>
/// <param name="hub">The sound.</param>
/// <param name="output">The output the chain reads.</param>
/// <param name="ended">Says that the chain does not hear the instrument any more: it gets silence and rings out.</param>
/// <param name="firstFrame">The frame of the song the chain starts at: what an effect that follows the song counts from.</param>
/// <param name="use">Where the taps of its chain begin, or null.</param>
internal sealed class LiveTap(LiveHub hub, string? output, Func<bool> ended, long firstFrame, LiveVoice.LiveUse? use = null) : IFuseInput
{
    private readonly float[] scratch = new float[4096 * 2];
    private long at = -1;
    private long passed;
    private bool givesFloat;

    /// <inheritdoc/>
    public int Channels => 2;

    /// <inheritdoc/>
    public TakeStream? FirstTake => null;

    /// <inheritdoc/>
    public int SampleRate => hub.Rate;

    /// <inheritdoc/>
    public int Contiguous() => 4096;

    /// <inheritdoc/>
    public long NextFrame() => firstFrame + passed;

    /// <inheritdoc/>
    public bool GiveFloat() => givesFloat = true;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        int n = Math.Min(frames, scratch.Length / 2);
        Span<float> s = scratch.AsSpan(0, n * 2);
        if (ended())
        {
            s.Clear();
        }
        else
        {
            if (at < 0) at = use?.Begin(hub.Made) ?? hub.Made;
            hub.Read(output, at, s);
            at += n;
        }

        passed += n;
        if (givesFloat) s.CopyTo(FloatBits.As(into));
        else for (int i = 0; i < s.Length; i++) into[i] = FixedAudio.Limit((long)Math.Round(s[i] * 32768.0), true);   // the soft limiter of a take
        return n;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
    }

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
    }
}

/// <summary>Silence as the source of a chain: the key of a sidechain that no live note plays.</summary>
/// <param name="rate">The rate.</param>
internal sealed class LiveSilence(int rate) : IFuseInput
{
    private long passed;

    /// <inheritdoc/>
    public int Channels => 2;

    /// <inheritdoc/>
    public TakeStream? FirstTake => null;

    /// <inheritdoc/>
    public int SampleRate => rate;

    /// <inheritdoc/>
    public int Contiguous() => 4096;

    /// <inheritdoc/>
    public long NextFrame() => passed;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        into[..(frames * 2)].Clear();
        passed += frames;
        return frames;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
    }

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
    }
}
