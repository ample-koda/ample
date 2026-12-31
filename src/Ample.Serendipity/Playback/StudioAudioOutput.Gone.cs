namespace Ample.Serendipity.Playback;

/// <content>A device that went away without a word (switched off, pulled out): it asks for no buffer any more.</content>
public sealed partial class StudioAudioOutput
{
    // two looks further apart than this say nothing of the time between: the computer slept, or the screen hung
    private const double LongestLookGap = 0.5;

    private readonly StallWatch asking = new();
    private double looked = double.NegativeInfinity;
    private long asked;   // the buffers the device asked for, silent ones too
    private bool started;   // the player of now was told to play: before that its device has nothing to ask
    private int gaveUp;   // 1 when a device could not be opened again under a song

    /// <summary>The person stopped or started a song: an ending that is still to be told is not about it.</summary>
    public void ForgetGivenUp() => Interlocked.Exchange(ref gaveUp, 0);

    /// <summary>Runs when a device counts as dead, before it is let go (a test).</summary>
    internal Action? Judged { get; set; }

    /// <summary>
    /// Lets the device go when it asked for no buffer for <see cref="StallWatch.LimitSeconds"/>, so that the next play opens the device Windows has then. A song that waits
    /// (a take after a jump, an effect that starts) is no such case: the device asks on and gets silence. A player with a watch of its own is left to that watch.
    /// </summary>
    /// <param name="nowSeconds">The time of this look, from a clock that only goes forward. Asked on every tick of the screen, and it never waits there.</param>
    /// <returns>True once, when the device was let go or given up: a song that played on it has ended.</returns>
    public bool LetGoOfDeadDevice(double nowSeconds)
    {
        if (Interlocked.Exchange(ref gaveUp, 0) == 1) return true;
        bool slept = nowSeconds - looked > LongestLookGap;
        looked = nowSeconds;
        double count = Count();
        if (slept) asking.Stands(false, count, nowSeconds);
        bool judged = mix is not null && provider is not null && started && output is not IOutputWithOwnWatch;
        if (!asking.Stands(judged, count, nowSeconds)) return false;
        Judged?.Invoke();
        bool wasLive = false, let = false;
        // a device that is being opened holds the gate: the screen does not wait for it
        if (Monitor.TryEnter(gate))
        {
            try
            {
                // opened again, or asking again, since the look: not this device any more
                if (mix is not null && Count() == count)
                {
                    wasLive = live;
                    Close(wait: false);
                    live = false;   // the next request of a live sound starts a new session
                    StopWatching();
                    let = true;
                }
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }

        if (!let) asking.Stands(false, count, nowSeconds);   // judged again from here
        else if (wasLive) LiveLost?.Invoke();
        return let;
    }

    // a device that was opened again counts from the start
    private double Count() => Interlocked.Read(ref asked) + ((long)Volatile.Read(ref openings) << 40);
}
