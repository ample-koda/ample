namespace Ample.Stairway.Performance;

/// <summary>The beat of the stage (DJ-vibe pass): how hard the visuals breathe on the kick and how bright the flash of a drop is. Pure, so it can be tested.</summary>
public static class StagePulse
{
    /// <summary>How long the flash of a drop lasts, in seconds.</summary>
    public const double FlashSeconds = 0.8;

    /// <summary>The kick: 1 on the beat and 0 just before the next one, a fast fall in between (the first beat of a bar hits harder).</summary>
    /// <param name="frame">The heard frame of the set.</param>
    /// <param name="grid">Its grid.</param>
    /// <returns>0 to 1.</returns>
    public static double Kick(long frame, LaunchGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        double framesPerBeat = grid.FramesPerBar / Math.Max(1, grid.BeatsPerBar);
        if (!(framesPerBeat >= 1) || frame < 0) return 0;
        double beat = frame / framesPerBeat;
        double phase = beat - Math.Floor(beat);
        bool downbeat = (long)Math.Floor(beat) % Math.Max(1, (long)Math.Round(grid.BeatsPerBar)) == 0;
        return (downbeat ? 1 : 0.7) * Math.Exp(-phase * 6);
    }

    /// <summary>The flash of a drop: full at the drop, gone after <see cref="FlashSeconds"/>.</summary>
    /// <param name="secondsSinceDrop">The seconds since the drop (negative: no drop).</param>
    /// <returns>0 to 1.</returns>
    public static double Flash(double secondsSinceDrop) => secondsSinceDrop < 0 || secondsSinceDrop > FlashSeconds ? 0 : Math.Pow(1 - (secondsSinceDrop / FlashSeconds), 2);

    /// <summary>Whether this tick is a drop: the bars to go fell to 0 (a queued clip or the change of song just came in).</summary>
    /// <param name="previousToGo">The bars to go at the last tick.</param>
    /// <param name="toGo">The bars to go now.</param>
    /// <returns>True at the drop.</returns>
    public static bool IsDrop(int previousToGo, int toGo) => previousToGo > 0 && toGo == 0;
}
