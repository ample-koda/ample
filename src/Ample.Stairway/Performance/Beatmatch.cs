namespace Ample.Stairway.Performance;

/// <summary>
/// The numbers of beatmatching by hand (PF18): the tempo fader, SYNC, a nudge and the phase between the downbeats of two decks. Pure functions, so the
/// screen, a MIDI fader and a test agree; the speed that comes out goes to the deck's play speed (and, with the key lock on, one over it to
/// <see cref="KeyLock.Ratio"/>).
/// </summary>
public static class Beatmatch
{
    /// <summary>The range of the tempo fader either way (8 %, the classic range).</summary>
    public const double TempoRange = 0.08;

    /// <summary>How much a nudge bends the speed while it is held (4 %).</summary>
    public const double NudgeBend = 0.04;

    /// <summary>The play speed of a tempo fader place (-1 is 8 % slower, 0 the song's own tempo, 1 is 8 % faster).</summary>
    /// <param name="fader">The place.</param>
    /// <param name="range">The range, 0.08 by default.</param>
    /// <returns>The speed.</returns>
    public static double SpeedOf(double fader, double range = TempoRange)
    {
        double f = double.IsNaN(fader) ? 0 : Math.Clamp(fader, -1, 1);
        return 1 + (f * Math.Clamp(range, 0, 1));
    }

    /// <summary>The tempo fader place that plays a deck at a speed (clamped to the fader's range).</summary>
    /// <param name="speed">The speed.</param>
    /// <param name="range">The range.</param>
    /// <returns>The place, -1 to 1.</returns>
    public static double FaderOf(double speed, double range = TempoRange) => range <= 0 ? 0 : Math.Clamp((speed - 1) / range, -1, 1);

    /// <summary>SYNC: the speed that makes a deck of <paramref name="ownBpm"/> play at the master deck's tempo.</summary>
    /// <param name="ownBpm">The deck's own tempo.</param>
    /// <param name="masterBpm">The tempo the master deck is heard at (its own tempo times its speed).</param>
    /// <returns>The speed, 0.5 to 2 (a tempo that is half or double is taken as that: 70 follows 140 at 1.0).</returns>
    public static double SyncSpeed(double ownBpm, double masterBpm)
    {
        if (!(ownBpm > 0) || !(masterBpm > 0)) return 1;
        double s = masterBpm / ownBpm;
        while (s > 1.5) s /= 2;
        while (s < 0.75) s *= 2;
        return s;
    }

    /// <summary>The speed while a nudge is held: -1 holds the deck back, 1 pushes it ahead, 0 plays at the fader's speed.</summary>
    /// <param name="speed">The speed of the fader.</param>
    /// <param name="nudge">The nudge, -1 to 1 (the outer ring of the jog, or a key).</param>
    /// <returns>The speed.</returns>
    public static double Nudged(double speed, double nudge) => speed * (1 + (Math.Clamp(double.IsNaN(nudge) ? 0 : nudge, -1, 1) * NudgeBend));

    /// <summary>
    /// The phase of deck B against deck A in beats, -0.5 to 0.5: 0 is in time, a positive value means B's beat comes early (B is ahead).
    /// The meter shows it; a nudge of the sign's opposite brings it to 0.
    /// </summary>
    /// <param name="beatA">Where deck A is, in beats since its first downbeat (a fraction).</param>
    /// <param name="beatB">Where deck B is, in beats.</param>
    /// <returns>The phase in beats.</returns>
    public static double Phase(double beatA, double beatB)
    {
        if (!double.IsFinite(beatA) || !double.IsFinite(beatB)) return 0;
        double d = (beatB - beatA) % 1;
        if (d >= 0.5) d -= 1;
        if (d < -0.5) d += 1;
        return d;
    }

    /// <summary>The phase of the bars (the downbeats) in bars, -0.5 to 0.5: two decks can be in beat but a beat apart in the bar.</summary>
    /// <param name="beatA">Deck A in beats.</param>
    /// <param name="beatB">Deck B in beats.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The phase in bars.</returns>
    public static double BarPhase(double beatA, double beatB, int beatsPerBar) =>
        Phase(beatA / Math.Max(1, beatsPerBar), beatB / Math.Max(1, beatsPerBar));
}
