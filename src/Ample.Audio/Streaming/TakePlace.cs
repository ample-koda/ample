namespace Ample.Audio.Streaming;

/// <summary>
/// Where in the take a live twin is. A twin whose wave or noise depends only on the frame asks it, for every buffer, whether the frames go on from the last ones;
/// after a jump or at a new lap it puts that wave where the Build has it. A new twin, and one after a Reset, is at frame 0.
/// </summary>
internal struct TakePlace
{
    private const long Unknown = -2;
    private long expected;

    /// <summary>Gets or sets the frame the next buffer goes on from (a saved state).</summary>
    public long Expected
    {
        readonly get => expected;
        set => expected = value;
    }

    /// <summary>Gets a value indicating whether the twin played before this buffer: at a new lap its sound goes on, so its wave glides to the new place.</summary>
    public bool Rang { get; private set; }

    /// <summary>The next buffer: how many of its frames go on from where the twin is, and the frame it must be put at after those.</summary>
    /// <param name="takeFrame">The take frame of the first frame; below 0 while a latency before it still fills; -1 when it is not known.</param>
    /// <param name="frames">The frames of the buffer.</param>
    /// <param name="to">The frame to put the twin at, or -1 when it goes on.</param>
    /// <returns>The number of frames to run before that.</returns>
    public int Next(long takeFrame, int frames, out long to)
    {
        to = -1;
        if (takeFrame == -1)
        {
            expected = Unknown;
            return frames;
        }

        long was = expected;
        Rang = was != 0;
        expected = takeFrame + frames;
        if (takeFrame < 0)
        {
            if (expected <= 0) return frames;
            to = 0;
            return (int)-takeFrame;
        }

        if (takeFrame == was) return frames;
        to = takeFrame;
        return 0;
    }

    /// <summary>A buffer that goes on from the last one.</summary>
    /// <param name="frames">Its frames.</param>
    public void GoOn(int frames)
    {
        if (expected != Unknown) expected += frames;
    }
}
