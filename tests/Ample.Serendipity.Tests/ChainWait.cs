using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>What a test that plays the audio thread waits for before a pull of a chain over a take.</summary>
internal static class ChainWait
{
    /// <summary>
    /// Gets whether a pull of some frames finds them all in the take. <see cref="FuseChainVoice.Ready"/> only says the next frame is there; a pull that runs
    /// into a chunk the feeder has not read yet gets silence on the audio thread (Z110), so a test that waits only for Ready fails when the feeder is slow.
    /// </summary>
    /// <param name="voice">The chain.</param>
    /// <param name="frames">The frames of the next pull (at most what the ring holds).</param>
    /// <returns>True when the chain is ready and its take holds the frames, or the pull reaches the end of the take.</returns>
    public static bool Holds(FuseChainVoice voice, int frames)
    {
        if (!voice.Ready()) return false;
        if (voice.Input.FirstTake is not TakeStream take) return true;
        // the rest of the chunk being read and the whole chunks after it; at the end of a loop a chunk is shorter, so one is not counted there
        int whole = take.Available - (take.LoopEnd > 0 ? 2 : 1);
        long ahead = take.Contiguous() + (Math.Max(0, whole) * (long)TakeStream.ChunkFrames);
        if (ahead >= frames) return true;
        long next = take.NextFrame();
        return take.LoopEnd <= 0 && next >= 0 && next + ahead >= take.LengthFrames;
    }
}
