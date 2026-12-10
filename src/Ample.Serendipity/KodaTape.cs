namespace Ample.Serendipity;

/// <summary>
/// The tape over the mouth of a muted Koda (R3, web <c>styles/koda-layer.css</c>: <c>k-tape-ask</c> and <c>k-tape-peel</c>, and <c>tapeTap</c> in <c>app/koda.js</c>).
/// The first press only asks: the corner of the tape lifts and settles (0.9 s, again and again) for 4.2 s; a second press within that time peels the tape off
/// (0.7 s, ease-in), and then Koda is unmuted. Reduced motion shows the end states at once. Pure, so the numbers can be tested against the web file.
/// </summary>
public static class KodaTape
{
    /// <summary>How long one lift of the corner takes.</summary>
    public const double AskSeconds = 0.9;

    /// <summary>How long the question stays after the first press (the second press must come within it).</summary>
    public const double AskWindowSeconds = 4.2;

    /// <summary>How long the tape takes to peel off.</summary>
    public const double PeelSeconds = 0.7;

    private static readonly KodaPose[] Ask = [new(0), new(0.4, Ty: -2, Rot: -14), new(0.6, Ty: -1, Rot: -10), new(1)];
    private static readonly KodaPose[] Peel = [new(0, Rot: -14), new(0.35, Tx: -2, Ty: -4, Rot: -38), new(1, Tx: -14, Ty: -22, Rot: -70)];

    /// <summary>Whether a press on a muted Koda peels the tape (a second press while the question shows) or asks (the first press).</summary>
    /// <param name="sinceAsk">Seconds since the first press (infinity when there was none).</param>
    /// <returns>True to peel.</returns>
    public static bool PressPeels(double sinceAsk) => sinceAsk >= 0 && sinceAsk < AskWindowSeconds;

    /// <summary>The tape at a moment.</summary>
    /// <param name="muted">Whether Koda is muted.</param>
    /// <param name="sinceAsk">Seconds since the first press (infinity when there was none).</param>
    /// <param name="sincePeel">Seconds since the tape began to peel (infinity when it did not).</param>
    /// <param name="still">Reduced motion (or a picture).</param>
    /// <returns>The frame: opacity 0 draws nothing.</returns>
    public static Frame At(bool muted, double sinceAsk, double sincePeel, bool still)
    {
        if (sincePeel >= 0 && sincePeel < PeelSeconds)
        {
            if (still) return new Frame(0, 0, 0, 0);
            double f = sincePeel / PeelSeconds;
            KodaPose p = KodaMotion.Sample(Peel, CubicBezier.EaseIn, f);
            double fade = f <= 0.35 ? 1 : 1 - ((f - 0.35) / 0.65);
            return new Frame(Math.Clamp(fade, 0, 1), p.Rot, p.Tx, p.Ty);
        }

        if (!muted) return new Frame(0, 0, 0, 0);
        if (sinceAsk >= 0 && sinceAsk < AskWindowSeconds)
        {
            if (still) return new Frame(1, -12, 0, 0);
            KodaPose p = KodaMotion.Sample(Ask, CubicBezier.EaseInOut, KodaMotion.Cycle(sinceAsk, AskSeconds));
            return new Frame(1, p.Rot, p.Tx, p.Ty);
        }

        return new Frame(1, 0, 0, 0);
    }

    /// <summary>One frame of the tape.</summary>
    /// <param name="Opacity">0 to 1.</param>
    /// <param name="Rot">The turn of the flap about 70, 185 (degrees).</param>
    /// <param name="Tx">The shift to the right.</param>
    /// <param name="Ty">The shift down.</param>
    public readonly record struct Frame(double Opacity, double Rot, double Tx, double Ty);
}
