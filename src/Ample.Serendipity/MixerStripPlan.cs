namespace Ample.Serendipity;

/// <summary>A box in a strip, measured from the left edge and the top of the strip.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top.</param>
/// <param name="Width">The width, never below 0.</param>
/// <param name="Height">The height, never below 0.</param>
internal readonly record struct StripBox(double X, double Y, double Width, double Height)
{
    /// <summary>Gets the right edge.</summary>
    public double Right => X + Width;

    /// <summary>Gets the bottom.</summary>
    public double Bottom => Y + Height;
}

/// <summary>
/// Where the parts of a mixer strip stand at a height. A strip that is high enough looks as it always did; a low one (<see cref="Low"/>: the lanes on a small screen) puts mute and solo
/// beside the knob and leaves the second line of the name out, so name, pan, fader with its scale, meter, mute and solo are whole from <see cref="LeastHeight"/> on. Every box is one that
/// can be drawn at any height, also under that: a height of a row is not in the hands of the mixer. Pure, without WPF.
/// </summary>
/// <param name="height">The height of the strip.</param>
internal readonly struct MixerStripPlan(double height)
{
    /// <summary>The width of a strip.</summary>
    public const double StripWidth = 80;

    /// <summary>The least height at which every part of a strip is whole; under it the page of the mixer scrolls.</summary>
    public const double LeastHeight = 128;

    /// <summary>From this height on a strip has the high look.</summary>
    public const double HighFrom = 196;

    /// <summary>The height of the row of effects and sends under the strips, when there is room.</summary>
    public const double EffectsHeight = 184;

    private const double PanSize = 28, FooterHeight = 24, ReadoutCount = 5;

    /// <summary>Gets whether the strip has the low look.</summary>
    public bool Low => height < HighFrom;

    /// <summary>Gets the top of the fader (its highest level).</summary>
    public double FaderTop => Low ? 57 : 104;

    /// <summary>Gets the bottom of the fader (its lowest level).</summary>
    public double FaderBottom => Math.Max(FaderTop + 20, height - FooterHeight - 4);

    /// <summary>Gets the pan of an input, or the fader knob of a bus or mixer.</summary>
    public StripBox Knob => new(8, Low ? 20 : 40, PanSize, PanSize);

    /// <summary>Gets the value of the knob: a click there types it.</summary>
    public StripBox KnobText => Low ? new(38, 35, StripWidth - 42, 14) : new(39, 40, StripWidth - 41, PanSize);

    /// <summary>Gets the mute button.</summary>
    public StripBox Mute => Low ? new(40, 20, 16, 15) : new(8, 72, 30, 18);

    /// <summary>Gets the solo button.</summary>
    public StripBox Solo => Low ? new(58, 20, 16, 15) : new(42, 72, 30, 18);

    /// <summary>Gets the fader with its scale.</summary>
    public StripBox Fader => new(8, FaderTop - 6, 36, FaderBottom - FaderTop + 12);

    /// <summary>Gets the meter of an input.</summary>
    public StripBox Meter => new(StripWidth - 24, FaderTop, 12, FaderBottom - FaderTop);

    /// <summary>Gets the meter of the master: in a low strip it stands beside the readouts.</summary>
    public StripBox MasterMeter => Low ? new(68, 20, 8, FaderBottom - 20) : new(24, FaderTop, StripWidth - 48, Math.Max(0, FaderBottom - FaderTop - 24));

    /// <summary>Gets the button of the master that takes every solo away.</summary>
    public StripBox ClearSolo => Low ? new(4, FaderBottom - 16, 62, 16) : new(8, FaderBottom - 20, StripWidth - 16, 18);

    /// <summary>Gets the level under the fader.</summary>
    public StripBox Level => new(8, Math.Max(0, height - FooterHeight), StripWidth - 16, 16);

    /// <summary>Gets whether every mark of the scale has its number; a short fader has 0, -24 and -60 only.</summary>
    public bool WholeScale => (FaderBottom - FaderTop) / 6 >= 10;

    /// <summary>Gets a readout of the master (loudness, peak, hold).</summary>
    /// <param name="index">Which one, 0 to 4.</param>
    public StripBox Readout(int index) => Low ? new(4, 20 + (index * 12), 62, 12) : new(4, 38 + (index * 13), StripWidth - 8, 13);

    /// <summary>Every box that is drawn in a strip, by name (the test of the boxes).</summary>
    /// <param name="master">Whether it is the strip of the master.</param>
    public IEnumerable<(string Name, StripBox Box)> Boxes(bool master)
    {
        yield return ("name", new StripBox(5, 4, StripWidth - 10, 15));
        yield return ("level", Level);
        if (!master)
        {
            foreach ((string, StripBox) part in new[] { ("knob", Knob), ("knob text", KnobText), ("mute", Mute), ("solo", Solo), ("fader", Fader), ("meter", Meter) }) yield return part;
            yield break;
        }

        yield return ("meter", MasterMeter);
        yield return ("clear solo", ClearSolo);
        for (int i = 0; i < ReadoutCount; i++) yield return ("readout " + i, Readout(i));
    }

    /// <summary>
    /// The heights of the strips and of the row of effects under them. The strips come first: they are never lower than <see cref="LeastHeight"/>, and in a low place they take it all; the
    /// effects then stand under them and the page scrolls as a whole. The two together are never lower than the place, so nothing stays empty.
    /// </summary>
    /// <param name="room">The height of the place.</param>
    /// <param name="effects">The height the row of effects needs.</param>
    public static (double Strips, double Effects) Share(double room, double effects)
    {
        double low = Math.Min(room, HighFrom - 1);
        if (room - effects is >= 150 and < HighFrom) low = Math.Min(low, room - effects);   // a little lower, and the whole mixer is in view
        double strips = Math.Max(LeastHeight, Math.Max(room - EffectsHeight, low));
        return (strips, Math.Max(effects, room - strips));
    }
}
