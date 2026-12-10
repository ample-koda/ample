namespace Ample.Serendipity;

/// <summary>
/// What the glow of the play mode buttons takes from the music (no window): where the beat is, and a smoothed level.
/// Both are read at the 24 Hz tick from values the transport and the meters already hold.
/// </summary>
public static class GlowMusic
{
    /// <summary>The place in the music: which beat it is (counted from 0) and how far in the beat it is.</summary>
    /// <param name="BeatIndex">The number of the beat, from 0.</param>
    /// <param name="Phase">0 at the start of the beat to 1 at the next one.</param>
    /// <param name="OnBar">Whether this beat is the first of a bar.</param>
    public readonly record struct BeatPosition(long BeatIndex, double Phase, bool OnBar);

    /// <summary>Gives the beat the transport is at.</summary>
    /// <param name="seconds">The position of the song in seconds (the transport clock).</param>
    /// <param name="tempo">The tempo in beats per minute.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The beat, its phase and whether it opens a bar.</returns>
    public static BeatPosition At(double seconds, double tempo, double beatsPerBar)
    {
        double beats = Math.Max(0, seconds) * Math.Max(1, tempo) / 60.0;
        long index = (long)Math.Floor(beats);
        long perBar = Math.Max(1, (long)Math.Round(beatsPerBar));
        return new BeatPosition(index, beats - index, index % perBar == 0);
    }

    /// <summary>Smooths a level: it rises quickly to a louder value and falls slowly to a quieter one, so the fire swells with a hit and calms in a quiet part.</summary>
    /// <param name="previous">The smoothed level so far (0 to 1).</param>
    /// <param name="peak">The peak of the master now (0 to 1).</param>
    /// <param name="attack">How much of the gap is closed per tick when the sound gets louder (0 to 1).</param>
    /// <param name="release">How much of the gap is closed per tick when it gets quieter (0 to 1).</param>
    /// <returns>The new smoothed level.</returns>
    public static double Smooth(double previous, double peak, double attack = 0.6, double release = 0.08)
    {
        double target = Math.Clamp(double.IsNaN(peak) ? 0 : peak, 0, 1);
        double rate = target > previous ? attack : release;
        return Math.Clamp(previous + ((target - previous) * rate), 0, 1);
    }

    /// <summary>Maps a smoothed level to the opacity of the fire: calm at 0.35, bright at 0.95; the curve is gentle so a normal level already burns.</summary>
    /// <param name="level">The smoothed level (0 to 1).</param>
    /// <returns>The opacity.</returns>
    public static double FireOpacity(double level) => 0.35 + (0.6 * Math.Sqrt(Math.Clamp(level, 0, 1)));

    /// <summary>The strength of a heartbeat swell: a beat swells, the first beat of a bar swells more.</summary>
    /// <param name="onBar">Whether the beat opens a bar.</param>
    /// <returns>The top opacity of the swell.</returns>
    public static double SwellTop(bool onBar) => onBar ? 1.0 : 0.75;
}
