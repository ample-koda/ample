namespace Ample.Serendipity;

/// <summary>Where Koda is (R3, the port of <c>web/lib/koda-presence.mjs</c>): visible, sliding to the edge, at the edge, peeking out of it, coming back.</summary>
public enum KodaPlace
{
    /// <summary>On screen.</summary>
    Visible,

    /// <summary>Sliding to the edge of the window.</summary>
    Hiding,

    /// <summary>At the edge: only a small part shows, a press brings Koda back.</summary>
    Hidden,

    /// <summary>At the edge with something waiting (an answer): Koda peeks out.</summary>
    Peeking,

    /// <summary>Coming back from the edge.</summary>
    Appearing,
}

/// <summary>The presence of Koda and the mute on top of it: a small state machine without UI, so the rules are tested (the web's koda-presence.mjs, rule for rule).</summary>
/// <param name="Place">Where Koda is.</param>
/// <param name="Muted">Whether Koda is muted (the tape over the mouth).</param>
/// <param name="Pending">An answer is ready that was not shown yet.</param>
public sealed record KodaPresence(KodaPlace Place, bool Muted, bool Pending)
{
    /// <summary>The start: as it was kept (at the edge, muted), nothing pending.</summary>
    /// <param name="hidden">Whether Koda was at the edge.</param>
    /// <param name="muted">Whether Koda was muted.</param>
    /// <returns>The presence.</returns>
    public static KodaPresence Initial(bool hidden, bool muted) => new(hidden ? KodaPlace.Hidden : KodaPlace.Visible, muted, false);

    /// <summary>Hide: only from visible or appearing; the slide runs in Hiding.</summary>
    /// <returns>The next presence.</returns>
    public KodaPresence Hide() => Place is KodaPlace.Visible or KodaPlace.Appearing ? this with { Place = KodaPlace.Hiding } : this;

    /// <summary>The slide to the edge ended: hidden, or peeking when something waits.</summary>
    /// <returns>The next presence.</returns>
    public KodaPresence Hid() => Place == KodaPlace.Hiding ? this with { Place = Pending ? KodaPlace.Peeking : KodaPlace.Hidden } : this;

    /// <summary>Show: from the edge (or while sliding to it); the way back runs in Appearing.</summary>
    /// <returns>The next presence.</returns>
    public KodaPresence Show() => Place is KodaPlace.Hidden or KodaPlace.Peeking or KodaPlace.Hiding ? this with { Place = KodaPlace.Appearing } : this;

    /// <summary>The way back ended.</summary>
    /// <returns>The next presence.</returns>
    public KodaPresence Appeared() => Place == KodaPlace.Appearing ? this with { Place = KodaPlace.Visible } : this;

    /// <summary>Something is ready: Koda at the edge peeks out of it.</summary>
    /// <returns>The next presence.</returns>
    public KodaPresence Ready() => this with { Pending = true, Place = Place == KodaPlace.Hidden ? KodaPlace.Peeking : Place };

    /// <summary>What waited was shown.</summary>
    /// <returns>The next presence.</returns>
    public KodaPresence Seen() => this with { Pending = false };

    /// <summary>Gets whether Koda may open a bubble by itself now: visible and not muted (an answer to a question asked by hand shows anyway).</summary>
    public bool MayOpenBubble => Place == KodaPlace.Visible && !Muted;

    /// <summary>Gets whether Koda is kept at the edge (what is saved).</summary>
    public bool AtEdge => Place is KodaPlace.Hidden or KodaPlace.Hiding or KodaPlace.Peeking;

    /// <summary>How far Koda is pushed out to the right, 0 (on screen) to 1 (at the edge), at a fraction of the slide.</summary>
    /// <param name="fraction">0 to 1 through the slide.</param>
    /// <returns>The push.</returns>
    public double Push(double fraction)
    {
        double f = Math.Clamp(fraction, 0, 1);
        double eased = f * f * (3 - (2 * f));
        return Place switch
        {
            KodaPlace.Hiding => eased,
            KodaPlace.Hidden => 1,
            KodaPlace.Peeking => 0.72,   // a little more of Koda shows: something waits
            KodaPlace.Appearing => 1 - eased,
            _ => 0,
        };
    }
}
