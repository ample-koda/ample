using System.Globalization;

namespace Ample.Audio.Engine;

/// <summary>Tremolo (the level moves) or autopan (the sound moves between left and right), with a rate in Hz or locked to the tempo.</summary>
internal sealed class TremoloRenderer : ExtraEffect
{
    public override string BlockType => "tremolo";

    public override string Version => "3";

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, bool stereo) = Input(r);
        bool pan = Text(r, "mode") == "autopan";
        bool equalPower = Text(r, "law") == "equal-power";
        double depth = Math.Clamp(Num(r, "depth", 50), 0, 100) / 100;
        double width = Math.Clamp(Num(r, "width", 100), 0, 100) / 100;
        double hz = Math.Clamp(Num(r, "rate", 4), 0.05, 40);
        string sync = Text(r, "sync");
        double wholeNote = r.SamplesPerBar * 4.0 / r.BeatsPerBar;   // 1/4 is a quarter note: a whole note is four beats, whatever the meter
        double? period = TremoloMath.SyncedPeriod(sync, wholeNote);
        bool synced = period is not null;
        if (period is double samples) hz = rate / samples;
        // on the clock of a song whose tempo changes the wave counts the quarter notes that went by (RenderRequest.Steady); a rate in Hz stays seconds
        bool onClock = synced && r.Span is not null;

        double phase0 = Num(r, "phase", 0) / 360;
        string shape = Text(r, "shape");
        string pattern = shape == "gate" ? Text(r, "pattern") : string.Empty;
        double stepLength = r.SamplesPerBar / (4.0 * r.BeatsPerBar);
        // a gate step of 1/8 is an eighth note in any meter (tremolo 2; it used to be an eighth of the bar); 1/8d and 1/8t are dotted and triplet eighths
        if (shape == "gate" && period is double step) stepLength = step;
        long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;
        int n = left.Length;
        // curves on rate (Hz; the phase adds up the rate from the start of the song, so a range builds like the whole), depth (percent), phase (degrees), width (percent)
        double[]? rateCurve = synced ? null : CurveReader.PerSample(Text(r, "rate"), r.SamplesPerBar, rate, 1, checked((int)origin + n), 0.05, 40);
        double[]? depthCurve = CurveReader.PerSample(Text(r, "depth"), r.SamplesPerBar, rate, r.FirstBar, n, 0, 100);
        double[]? phaseCurve = CurveReader.PerSample(Text(r, "phase"), r.SamplesPerBar, rate, r.FirstBar, n, 0, 360);
        double[]? widthCurve = pan && stereo ? CurveReader.PerSample(Text(r, "width"), r.SamplesPerBar, rate, r.FirstBar, n, 0, 100) : null;
        double accumulated = 0;
        if (rateCurve is not null)
        {
            for (int j = 0; j < origin; j++)
            {
                accumulated += rateCurve[j] / rate;
            }
        }

        short[] l = new short[n];
        short[] rr = new short[n];
        for (int i = 0; i < n; i++)
        {
            double phaseNow = phaseCurve is null ? phase0 : phaseCurve[i] / 360, depthNow = depthCurve is null ? depth : depthCurve[i] / 100;
            double t = ((onClock ? r.Steady(i) : origin + i) * hz / rate) + phaseNow;
            if (rateCurve is not null)
            {
                t = accumulated + phaseNow;
                accumulated += rateCurve[origin + i] / rate;
            }

            double lfo = shape == "gate" ? GateLevel(pattern, r.Span is null ? origin + i : r.Steady(i), stepLength, rate) : TremoloMath.Wave(shape, t - Math.Floor(t));
            if (pan)
            {
                (double gl, double gr) = TremoloMath.PanGains(depthNow, lfo, equalPower);
                double a = left[i], b = stereo ? right[i] : left[i];
                if (stereo) (a, b) = TremoloMath.Narrow(a, b, widthCurve is null ? width : widthCurve[i] / 100);
                l[i] = FixedAudio.Clip((long)Math.Round(a * gl));
                rr[i] = FixedAudio.Clip((long)Math.Round(b * gr));
            }
            else
            {
                double up = 1 - (depthNow * (1 - lfo) / 2);
                l[i] = FixedAudio.Clip((long)Math.Round(left[i] * up));
                rr[i] = FixedAudio.Clip((long)Math.Round(right[i] * up));
            }
        }

        return Out(Encode(l, rr, rate, stereo || pan));
    }

    /// <inheritdoc/>
    protected override bool HasFloatPath => true;

    /// <summary>
    /// The float path (ample 3): the same wave, gate and gains as <see cref="Process"/>, in double at the 16-bit scale (x * 32768), with no rounding and
    /// no clip. JS twin: web/lib/clientside-tremolo.mjs (the gains and the wave are shared there too).
    /// </summary>
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        (float[] fl, float[] fr, int rate, bool stereo) = FloatInput(r);
        bool pan = Text(r, "mode") == "autopan";
        bool equalPower = Text(r, "law") == "equal-power";
        double depth = Math.Clamp(Num(r, "depth", 50), 0, 100) / 100;
        double width = Math.Clamp(Num(r, "width", 100), 0, 100) / 100;
        double hz = Math.Clamp(Num(r, "rate", 4), 0.05, 40);
        string sync = Text(r, "sync");
        double wholeNote = r.SamplesPerBar * 4.0 / r.BeatsPerBar;
        double? period = TremoloMath.SyncedPeriod(sync, wholeNote);
        bool synced = period is not null;
        if (period is double samples) hz = rate / samples;
        // on the clock of a song whose tempo changes the wave counts the quarter notes that went by (RenderRequest.Steady); a rate in Hz stays seconds
        bool onClock = synced && r.Span is not null;

        double phase0 = Num(r, "phase", 0) / 360;
        string shape = Text(r, "shape");
        string pattern = shape == "gate" ? Text(r, "pattern") : string.Empty;
        double stepLength = r.SamplesPerBar / (4.0 * r.BeatsPerBar);
        if (shape == "gate" && period is double step) stepLength = step;
        long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;
        int n = fl.Length;
        double[]? rateCurve = synced ? null : CurveReader.PerSample(Text(r, "rate"), r.SamplesPerBar, rate, 1, checked((int)origin + n), 0.05, 40);
        double[]? depthCurve = CurveReader.PerSample(Text(r, "depth"), r.SamplesPerBar, rate, r.FirstBar, n, 0, 100);
        double[]? phaseCurve = CurveReader.PerSample(Text(r, "phase"), r.SamplesPerBar, rate, r.FirstBar, n, 0, 360);
        double[]? widthCurve = pan && stereo ? CurveReader.PerSample(Text(r, "width"), r.SamplesPerBar, rate, r.FirstBar, n, 0, 100) : null;
        double accumulated = 0;
        if (rateCurve is not null)
        {
            for (int j = 0; j < origin; j++) accumulated += rateCurve[j] / rate;
        }

        float[] l = new float[n];
        float[] rr = new float[n];
        for (int i = 0; i < n; i++)
        {
            double phaseNow = phaseCurve is null ? phase0 : phaseCurve[i] / 360, depthNow = depthCurve is null ? depth : depthCurve[i] / 100;
            double t = ((onClock ? r.Steady(i) : origin + i) * hz / rate) + phaseNow;
            if (rateCurve is not null)
            {
                t = accumulated + phaseNow;
                accumulated += rateCurve[origin + i] / rate;
            }

            double lfo = shape == "gate" ? GateLevel(pattern, r.Span is null ? origin + i : r.Steady(i), stepLength, rate) : TremoloMath.Wave(shape, t - Math.Floor(t));
            double a = fl[i] * 32768.0, b = stereo ? fr[i] * 32768.0 : a;
            if (pan)
            {
                (double gl, double gr) = TremoloMath.PanGains(depthNow, lfo, equalPower);
                if (stereo) (a, b) = TremoloMath.Narrow(a, b, widthCurve is null ? width : widthCurve[i] / 100);
                l[i] = (float)((a * gl) / 32768.0);
                rr[i] = (float)((b * gr) / 32768.0);
            }
            else
            {
                double up = 1 - (depthNow * (1 - lfo) / 2);
                l[i] = (float)((a * up) / 32768.0);
                rr[i] = (float)((b * up) / 32768.0);
            }
        }

        return Out(EncodeFloat(l, rr, rate, stereo || pan));
    }

    /// <summary>How open one pattern character is, from 0 to 1: x, X and 1 are fully open (1 stays open so older patterns keep their meaning), a to i are 10 to 90 percent, anything else (like .) is closed.</summary>
    /// <param name="c">The pattern character.</param>
    /// <returns>The openness.</returns>
    internal static double GateOpenness(char c) => c is 'x' or 'X' or '1' ? 1 : c is >= 'a' and <= 'i' ? (c - 'a' + 1) / 10.0 : 0;

    /// <summary>The trance gate as a value from -1 (closed) to 1 (open) at a song position: one character of the pattern per step, a 2 ms linear fade at every change.</summary>
    /// <param name="pattern">The step pattern (x is open, a to i are levels, anything else closed).</param>
    /// <param name="position">The position in samples from the start of the song (on a clock of one tempo: <see cref="RenderRequest.Steady"/>).</param>
    /// <param name="stepLength">The length of a step in samples.</param>
    /// <param name="rate">The sample rate.</param>
    internal static double GateLevel(string pattern, double position, double stepLength, int rate)
    {
        if (pattern.Length == 0) return 1;
        long step = (long)Math.Floor(position / stepLength);
        double within = position - (step * stepLength);
        double Value(long s) => (GateOpenness(pattern[(int)(((s % pattern.Length) + pattern.Length) % pattern.Length)]) * 2) - 1;
        double ramp = Math.Min(Math.Floor(rate * 0.002), stepLength / 2);
        double current = Value(step);
        return within < ramp ? Value(step - 1) + ((current - Value(step - 1)) * (within / ramp)) : current;
    }
}

/// <summary>
/// The rules of the tremolo and the autopan that the build (<see cref="TremoloRenderer"/>) and the live twin (StreamingEffects) share: the waves, the synced
/// note values, the two pan laws and the width of a stereo input. JavaScript twin: web/lib/clientside-tremolo.mjs.
/// </summary>
public static class TremoloMath
{
    /// <summary>
    /// The length of one cycle of a synced rate in samples: a whole note (four beats, whatever the meter) divided by the number after the slash, times 1.5 for
    /// a dotted value (1/8d) or 2/3 for a triplet (1/8t). Only the number after the slash counts (3/8 is 1/8, as it always was). Null when the rate is not
    /// synced (off, empty, not a note value).
    /// </summary>
    /// <param name="sync">The sync value.</param>
    /// <param name="wholeNote">The length of a whole note in samples.</param>
    /// <returns>The samples, or null.</returns>
    public static double? SyncedPeriod(string sync, double wholeNote)
    {
        if (string.IsNullOrEmpty(sync) || sync == "off") return null;
        int slash = sync.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0) return null;
        string below = sync[(slash + 1)..];
        double factor = below.EndsWith('d') ? 1.5 : below.EndsWith('t') ? 2.0 / 3 : 1;
        if (factor != 1) below = below[..^1];
        if (!int.TryParse(below, NumberStyles.None, CultureInfo.InvariantCulture, out int division) || division <= 0) return null;
        double period = wholeNote / division;
        return factor == 1 ? period : period * factor;
    }

    /// <summary>The wave at a place in its cycle, -1..1: sine (starts at 0 and rises), triangle (starts at 1), square (1 for the first half), saw-up (-1 to 1), saw-down (1 to -1).</summary>
    /// <param name="shape">The shape; any other word is the sine.</param>
    /// <param name="frac">The place in the cycle, 0..1.</param>
    /// <returns>The value.</returns>
    public static double Wave(string shape, double frac) => shape switch
    {
        "triangle" => (4 * Math.Abs(frac - 0.5)) - 1,
        "square" => frac < 0.5 ? 1 : -1,
        "saw-up" => (2 * frac) - 1,
        "saw-down" => 1 - (2 * frac),
        _ => EngineMath.Sin(2 * Math.PI * frac),
    };

    /// <summary>
    /// The gains of the left and right side for the autopan at a wave value (1 is left, -1 is right). linear: each side is 1 - depth * (1 -+ wave) / 2, so the
    /// two add up to 2 - depth (at depth 100 the middle is -6 dB on each side). equal-power: the square root of each, so the power of the two adds up to
    /// 2 - depth over the whole cycle (at depth 100 it is the sine/cosine law, -3 dB in the middle). Depth 0 leaves both sides at 1 in both laws.
    /// </summary>
    /// <param name="depth">The depth, 0..1.</param>
    /// <param name="wave">The wave, -1..1.</param>
    /// <param name="equalPower">The equal-power law.</param>
    /// <returns>The gains.</returns>
    public static (double Left, double Right) PanGains(double depth, double wave, bool equalPower)
    {
        double left = 1 - (depth * (1 - wave) / 2), right = 1 - (depth * (1 + wave) / 2);
        return equalPower ? (Math.Sqrt(Math.Max(0, left)), Math.Sqrt(Math.Max(0, right))) : (left, right);
    }

    /// <summary>A stereo input narrowed before it is panned: mid (L+R)/2 and side (L-R)/2, the side times the width. 1 keeps the input, 0 is the mono sum on both sides.</summary>
    /// <param name="left">The left sample.</param>
    /// <param name="right">The right sample.</param>
    /// <param name="width">The width, 0..1.</param>
    /// <returns>The narrowed sides.</returns>
    public static (double Left, double Right) Narrow(double left, double right, double width)
    {
        if (width >= 1) return (left, right);
        double mid = (left + right) / 2, side = (left - right) / 2 * width;
        return (mid + side, mid - side);
    }
}
