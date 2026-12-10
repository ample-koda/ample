namespace Ample.Serendipity.Playback;

/// <summary>
/// A delay line of whole frames (W33): the key of a keyed block is pulled at the frames of the chain's input, but the sound that reaches the block is behind
/// them by the look-ahead of the blocks before it; the key goes through this line so both are at the same take frame, as in the build. Made off the audio
/// thread with room for the largest delay; <see cref="Process"/> does not allocate.
/// </summary>
internal sealed class FrameDelay
{
    private readonly int[] ring;
    private readonly int channels;
    private readonly int size;
    private int write;

    /// <summary>Initializes a new instance of the <see cref="FrameDelay"/> class.</summary>
    /// <param name="capacityFrames">The largest delay it can give, in frames.</param>
    /// <param name="channels">The channels (interleaved).</param>
    public FrameDelay(int capacityFrames, int channels)
    {
        this.channels = Math.Max(1, channels);
        size = Math.Max(0, capacityFrames) + 1;
        ring = new int[size * this.channels];
    }

    /// <summary>Gets the largest delay, in frames.</summary>
    public int Capacity => size - 1;

    /// <summary>Delays the frames in place by <paramref name="delay"/> frames (clamped to the capacity); the first frames after a clear are silence.</summary>
    /// <param name="data">The samples, interleaved.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="delay">The delay in frames.</param>
    public void Process(Span<int> data, int frames, int delay)
    {
        delay = Math.Clamp(delay, 0, size - 1);
        for (int f = 0; f < frames; f++)
        {
            int w = write * channels;
            int r = ((write - delay + size) % size) * channels;
            for (int c = 0; c < channels; c++)
            {
                int i = (f * channels) + c;
                ring[w + c] = data[i];
                data[i] = ring[r + c];
            }

            write = (write + 1) % size;
        }
    }

    /// <summary>Forgets what it holds (a seek).</summary>
    public void Clear()
    {
        Array.Clear(ring);
        write = 0;
    }
}
