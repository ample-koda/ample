namespace Ample.Serendipity.Playback;

/// <summary>A song that plays live ends when Loop is off. The tree itself always goes round, so the window tells the voice when the end comes.</summary>
public sealed partial class FuseChainVoice
{
    private const int FadeMs = 5;

    private long endIn = -1;   // the frames of the output until the end of the song, -1 for none; the audio thread counts them down
    private volatile bool ended;
    private float[]? lastBuffer;   // where the last buffer is made, so its end can fade without a touch on the other voices

    /// <summary>Gets whether the song came to its end (<see cref="EndIn"/>): from there the voice is silent.</summary>
    public bool Ended => ended;

    /// <summary>Lets the voice fade out and be silent after so many frames, or go on (the thread of the window).</summary>
    /// <param name="frames">The frames of the output from the next buffer on, or -1 for no end.</param>
    public void EndIn(long frames)
    {
        if (ended) return;
        if (frames >= 0 && lastBuffer is null) Volatile.Write(ref lastBuffer, new float[outInts.Length * 4]);
        Interlocked.Exchange(ref endIn, frames);
    }

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        if (!Playing) return RenderOn(interleaved, frames);
        if (ended) return true;
        long left = Interlocked.Read(ref endIn);
        if (left < 0) return RenderOn(interleaved, frames);
        if (left > frames)
        {
            Interlocked.CompareExchange(ref endIn, left - frames, left);   // a newer number of the window stays
            return RenderOn(interleaved, frames);
        }

        int last = (int)left;
        if (Volatile.Read(ref lastBuffer) is { } own && own.Length >= last * channels)
        {
            Span<float> mine = own.AsSpan(0, last * channels);
            mine.Clear();
            RenderOn(mine, last);
            float fade = Math.Max(1f, Math.Min(last, OutputRate * FadeMs / 1000f));
            for (int i = 0; i < mine.Length; i++) interleaved[i] += mine[i] * Math.Min(1f, (last - (i / channels)) / fade);
        }
        else
        {
            RenderOn(interleaved[..(last * channels)], last);
        }

        ended = true;
        return true;
    }
}
