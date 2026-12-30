using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Speech;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>One value of a tracker block in hundredths: a number, or a curve over the song. It belongs to one player: a curve remembers where it was read last.</summary>
internal sealed class TrackerCurve
{
    private readonly LiveCurve? curve;
    private readonly int constant;

    private TrackerCurve(int constant, LiveCurve? curve)
    {
        this.constant = constant;
        this.curve = curve;
    }

    /// <summary>Gets whether the value moves.</summary>
    public bool Moves => curve is not null;

    /// <summary>A value that stays.</summary>
    public static TrackerCurve Fixed(int hundredths) => new(hundredths, null);

    /// <summary>A curve, its points clamped to the range of the setting.</summary>
    /// <param name="text">The text (auto, lfo, env or a control the engine worked out).</param>
    /// <param name="clock">Where the block sits.</param>
    /// <param name="min">The lowest value, in hundredths.</param>
    /// <param name="max">The highest value, in hundredths.</param>
    /// <param name="points">The points of a control (<see cref="TrackerPoints.Of"/>), or null.</param>
    /// <returns>The curve.</returns>
    /// <exception cref="Core.Abstractions.AmpleException">AMP5371: the curve cannot be read.</exception>
    public static TrackerCurve Of(string text, BlockClock clock, int min, int max, TrackerPoints? points = null)
    {
        using IDisposable? scope = points?.Use();
        // read once here for the error; the live reader answers null in place of an error
        IReadOnlyList<(long Sample, int Value)> read = Automation.ParseSamples(text, clock.SamplesPerBar, clock.Rate, 100);
        if (read.Count > 0 && read.All(p => p.Value == read[0].Value)) return Fixed(Math.Clamp(read[0].Value, min, max));
        StreamTiming timing = new(1, clock.SamplesPerBar, clock.Rate, clock.Rate, clock.BeatsPerBar, clock.Version, FloatTakes: false, FloatAll: false);
        return new TrackerCurve(0, LiveCurve.Of(text, timing, v => Math.Clamp(v, min, max), fades: false, scale: 100));
    }

    /// <summary>The value at a sample of the block's own time, counted from its bar 1.</summary>
    public int At(long sample) => curve?.At(sample) ?? constant;
}

/// <summary>What a tracker block writes for its curves: the text of each value, so that every player makes its own readers (<see cref="TrackerControls"/>).</summary>
/// <param name="Channel">The channel from 1, or 0 for the whole module.</param>
/// <param name="What">The control.</param>
/// <param name="Text">The curve, or null for a fixed value.</param>
/// <param name="Value">The fixed value, in hundredths of the unit of the setting.</param>
/// <param name="Min">The lowest value, in hundredths.</param>
/// <param name="Max">The highest value, in hundredths.</param>
public sealed record TrackerControlValue(int Channel, TrackerControl What, string? Text, int Value, int Min, int Max)
{
    /// <summary>Gets the points when the text stands for a control, or null.</summary>
    public TrackerPoints? Points { get; init; }
}

/// <summary>The readers of the values of a tracker block, made off the audio path: a player that plays takes them without work (<see cref="TrackerControls.TryReplace(TrackerControlSet)"/>).</summary>
internal sealed class TrackerControlSet
{
    private const int Kinds = 4;
    private readonly TrackerCurve?[] curves;

    private TrackerControlSet(TrackerCurve?[] curves) => this.curves = curves;

    /// <summary>Gets the number of channels.</summary>
    public int Channels => (curves.Length / Kinds) - 1;

    /// <summary>Gets the reader of a value, or null when nothing steers it.</summary>
    /// <param name="channel">The channel from 1, or 0 for the whole module.</param>
    /// <param name="what">The control.</param>
    public TrackerCurve? this[int channel, TrackerControl what]
    {
        get
        {
            int at = (channel * Kinds) + (int)what;
            return (uint)at < (uint)curves.Length ? curves[at] : null;
        }
    }

    /// <summary>Reads the values.</summary>
    /// <param name="values">What the block writes.</param>
    /// <param name="channels">The number of channels of the module.</param>
    /// <param name="clock">Where the block sits.</param>
    /// <returns>The readers.</returns>
    public static TrackerControlSet Of(IReadOnlyList<TrackerControlValue> values, int channels, BlockClock clock)
    {
        ArgumentNullException.ThrowIfNull(values);
        TrackerCurve?[] read = new TrackerCurve?[(channels + 1) * Kinds];
        foreach (TrackerControlValue v in values.Where(v => v.Channel <= channels))
        {
            read[(v.Channel * Kinds) + (int)v.What] = v.Text is null ? TrackerCurve.Fixed(v.Value) : TrackerCurve.Of(v.Text, clock, v.Min, v.Max, v.Points);
        }

        return new TrackerControlSet(read);
    }

    /// <summary>Whether the same values are steered as in another set: the core asks only at its start which there are.</summary>
    /// <param name="other">The other set.</param>
    /// <returns>True when a player of the other set can take this one.</returns>
    public bool Fits(TrackerControlSet other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (curves.Length != other.curves.Length) return false;
        for (int i = 0; i < curves.Length; i++)
        {
            if ((curves[i] is null) != (other.curves[i] is null)) return false;
        }

        return true;
    }
}

/// <summary>
/// The values of a tracker block and its channel sections, given to the core while it plays: decibels as a factor, pan as -1 to 1, semitones as cents. A value is a pure
/// function of the block's own time; a player that starts the module again for a second placement says where it stands with <see cref="Offset"/>. The twin is
/// <c>web/lib/tracker-host/controls.mjs</c>.
/// </summary>
public sealed class TrackerControls : ITrackerControls
{
    private readonly BlockClock clock;
    private TrackerControlSet curves;

    // values that came while it plays: from the first frame that is asked after them the old value glides to the new one
    private TrackerControlSet? before;
    private long glideAt;

    // the last decibels and their factor: the power is worked out only when the value changes
    private int lastDb = int.MinValue;
    private double lastFactor = 1;

    /// <summary>Makes the readers of a block.</summary>
    /// <param name="values">What the block writes; a value that changes nothing is left out by <see cref="TrackerSettings"/>.</param>
    /// <param name="channels">The number of channels of the module.</param>
    /// <param name="clock">Where the block sits.</param>
    public TrackerControls(IReadOnlyList<TrackerControlValue> values, int channels, BlockClock clock)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(clock);
        this.clock = clock;
        curves = TrackerControlSet.Of(values, channels, clock);
    }

    /// <summary>
    /// Takes other values while it plays. Only values the core knows about can change: it asked at its start which channels are steered, so a value that comes new, or goes, needs a
    /// new player.
    /// </summary>
    /// <param name="values">The new values.</param>
    /// <returns>Whether they are taken.</returns>
    public bool TryReplace(IReadOnlyList<TrackerControlValue> values)
    {
        return TryReplace(TrackerControlSet.Of(values, curves.Channels, clock));
    }

    /// <summary>The same with values that were read before (<see cref="TrackerControlSet.Of"/>): it allocates nothing. A value that changes glides over 10 ms.</summary>
    /// <param name="next">The new values.</param>
    /// <returns>Whether they are taken.</returns>
    internal bool TryReplace(TrackerControlSet next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (!next.Fits(curves)) return false;
        before = curves;
        glideAt = -1;
        curves = next;
        return true;
    }

    /// <summary>Gets or sets the frame of the block's own time that is frame 0 of the player.</summary>
    public long Offset { get; set; }

    /// <inheritdoc/>
    public bool Has(int channel, TrackerControl what) => At(channel, what) is not null;

    /// <inheritdoc/>
    public void Fill(int channel, TrackerControl what, long frame, Span<float> values)
    {
        if (At(channel, what) is not { } curve)
        {
            values.Fill(what == TrackerControl.Gain ? 1 : 0);
            return;
        }

        long from = Offset + frame;
        if (before is not null && !Glides(from)) before = null;
        if (curve.Moves)
        {
            for (int i = 0; i < values.Length; i++) values[i] = Of(channel, what, curve.At(from + i));
        }
        else
        {
            values.Fill(Of(channel, what, curve.At(0)));
        }

        if (before?[channel, what] is not { } old) return;
        int glide = clock.Rate / 100;
        for (int i = 0; i < values.Length && from + i - glideAt < glide; i++)
        {
            float was = Of(channel, what, old.At(from + i));
            values[i] = was + ((values[i] - was) * (from + i - glideAt) / glide);
        }
    }

    // whether a frame is in the glide; the first frame that is asked begins it, and a jump back ends it
    private bool Glides(long frame)
    {
        if (glideAt < 0) glideAt = frame;
        return frame >= glideAt && frame - glideAt < clock.Rate / 100;
    }

    /// <summary>A gain in hundredths of a decibel as a factor; 0 dB is exactly 1.</summary>
    /// <param name="hundredths">The decibels.</param>
    /// <returns>The factor.</returns>
    public static double Factor(int hundredths) => hundredths == 0 ? 1 : DeterministicMath.Exp10(hundredths / 100.0 / 20);

    private TrackerCurve? At(int channel, TrackerControl what) => curves[channel, what];

    private float Of(int channel, TrackerControl what, int hundredths)
    {
        switch (what)
        {
            case TrackerControl.Gain:
                if (hundredths != lastDb)
                {
                    lastDb = hundredths;
                    lastFactor = Factor(hundredths);
                }

                return (float)lastFactor;
            case TrackerControl.Pan:
                return (float)(hundredths / 10_000.0);
            case TrackerControl.Pitch:
                return channel == 0 ? hundredths : (float)(hundredths / 100.0);   // the block writes semitones (a hundredth of one is a cent), a channel cents
            default:
                return (float)(hundredths / 100.0);
        }
    }
}
