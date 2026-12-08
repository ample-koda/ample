namespace Ample.Stairway.Performance;

/// <summary>The shape of the crossfader (PF16), a setting of the person like on a DJ mixer.</summary>
public enum CrossfaderCurve
{
    /// <summary>Equal power: both decks at about 0.71 in the middle, for a long blend.</summary>
    Smooth,

    /// <summary>A cut (a scratch curve): both decks are fully open over almost the whole way, a deck closes only in the last few percent.</summary>
    Sharp,
}

/// <summary>
/// The curves of a deck's channel on the mixer (PF16): the crossfader, the up-fader and the trim. Pure functions, so the screen, a MIDI fader and a test
/// read the same numbers; the gains end in <see cref="Playback.DeckOutput"/> on the audio side.
/// </summary>
public static class ChannelCurves
{
    /// <summary>The share of the crossfader's way at each end over which the sharp curve closes a deck.</summary>
    public const double SharpEdge = 0.04;

    /// <summary>The range of the trim, in dB either way.</summary>
    public const double TrimRangeDb = 12;

    /// <summary>The gains of deck A and deck B at a place of the crossfader (0 only A, 1 only B), exactly 1 and 0 at the ends.</summary>
    /// <param name="place">The place.</param>
    /// <param name="curve">The shape.</param>
    /// <returns>The two gains.</returns>
    public static (double A, double B) Crossfader(double place, CrossfaderCurve curve)
    {
        double p = double.IsNaN(place) ? 0.5 : Math.Clamp(place, 0, 1);
        if (curve == CrossfaderCurve.Smooth) return LaneGain.Crossfade(p);
        double a = p >= 1 ? 0 : Math.Min(1, (1 - p) / SharpEdge), b = p <= 0 ? 0 : Math.Min(1, p / SharpEdge);
        return (a, b);
    }

    /// <summary>The gain of an up-fader at a place (0 closed, 1 fully open): an audio taper (the square), so the lower half is the quiet part like on a mixer.</summary>
    /// <param name="place">The place.</param>
    /// <returns>The gain, 0 to 1.</returns>
    public static double UpFader(double place)
    {
        double p = double.IsNaN(place) ? 0 : Math.Clamp(place, 0, 1);
        return p * p;
    }

    /// <summary>The gain of the trim knob (-1 is <see cref="TrimRangeDb"/> down, 0 unity, 1 that much up).</summary>
    /// <param name="knob">The knob.</param>
    /// <returns>The gain.</returns>
    public static double Trim(double knob)
    {
        double k = double.IsNaN(knob) ? 0 : Math.Clamp(knob, -1, 1);
        return k == 0 ? 1 : Math.Pow(10, k * TrimRangeDb / 20);
    }

    /// <summary>The gain the deck's channel puts on the master: the up-fader times its side of the crossfader.</summary>
    /// <param name="deck">'A' or 'B'.</param>
    /// <param name="upFader">The up-fader's place.</param>
    /// <param name="crossfader">The crossfader's place.</param>
    /// <param name="curve">The crossfader's shape.</param>
    /// <returns>The gain.</returns>
    public static double ChannelGain(char deck, double upFader, double crossfader, CrossfaderCurve curve)
    {
        (double a, double b) = Crossfader(crossfader, curve);
        return UpFader(upFader) * (deck == 'B' ? b : a);
    }

    /// <summary>A peak in dB full scale for a meter (the floor at -60).</summary>
    /// <param name="peak">The peak, 0 to 1.</param>
    /// <returns>The level in dBFS, -60 to 0 and above.</returns>
    public static double Dbfs(double peak) => peak <= 0.001 || double.IsNaN(peak) ? -60 : 20 * Math.Log10(peak);
}
