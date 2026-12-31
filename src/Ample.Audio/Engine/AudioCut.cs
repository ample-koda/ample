using System.Globalization;
using Ample.Core.Abstractions;

namespace Ample.Audio.Engine;

/// <summary>Cutting a stretch out of audio: from a start to an end in seconds, or the first or last seconds, optionally repeated. Used by import-audio and the cut block; integer sample maths only.</summary>
internal static class AudioCut
{
    /// <summary>Reads seconds from a parameter value such as <c>10</c>, <c>10s</c> or <c>1.5 s</c>; empty or not a number gives null.</summary>
    internal static double? Seconds(string? text)
    {
        string value = (text ?? string.Empty).Trim().Trim('"').TrimEnd('s', 'S').Trim();
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds >= 0 ? seconds : null;
    }

    /// <summary>The samples that are kept: the first or the last seconds when asked for, else start to end (default: the whole).</summary>
    internal static (int Start, int End) Range(int total, int rate, string? start, string? end, string? first, string? last)
    {
        if (Seconds(first) is double head and > 0) return (0, (int)Math.Min(total, Math.Round(head * rate)));
        if (Seconds(last) is double tail and > 0) return ((int)Math.Max(0, total - Math.Round(tail * rate)), total);
        int from = (int)Math.Min(total, Math.Round((Seconds(start) ?? 0) * rate));
        int to = Seconds(end) is double stop && stop > 0 ? (int)Math.Min(total, Math.Round(stop * rate)) : total;
        return (from, Math.Max(from, to));
    }

    /// <summary>The kept stretch of a channel.</summary>
    internal static short[] Take(short[] source, (int Start, int End) range) => source[range.Start..range.End];

    /// <summary>How the two sides of a loop join are blended: equal-power keeps the level of unrelated material (rain), linear that of related material, cosine is an S-curve and log keeps both sides loud for most of the overlap.</summary>
    internal enum FadeCurve { EqualPower, Linear, Cosine, Log }

    /// <summary>The curve named in a parameter (empty: equal-power, the default).</summary>
    internal static FadeCurve CurveOf(string? text) => (text ?? string.Empty).Trim().Trim('"').ToLowerInvariant() switch
    {
        "linear" => FadeCurve.Linear,
        "cosine" => FadeCurve.Cosine,
        "log" => FadeCurve.Log,
        _ => FadeCurve.EqualPower,
    };

    /// <summary>The weight of the incoming side at fraction t (0..1) of the overlap; the outgoing side is the matching mirror (equal-power: sin and cos, the others: one minus).
    /// The maths follow the block's math word (#2515).</summary>
    internal static (double In, double Out) Weights(FadeCurve curve, double t, SampleMath m) => curve switch
    {
        FadeCurve.Linear => (t, 1 - t),
        FadeCurve.Cosine => ((1 - m.Cos(Math.PI * t)) / 2, (1 + m.Cos(Math.PI * t)) / 2),
        FadeCurve.Log => (m.Log10(1 + 9 * t), m.Log10(1 + 9 * (1 - t))),
        _ => (m.Sin(t * Math.PI / 2), m.Cos(t * Math.PI / 2)),
    };

    /// <summary>A length as a count of samples: seconds (<c>3</c>, <c>3s</c>), beats (<c>2 beats</c>) or bars (<c>1 bar</c>); empty or not a length gives null.</summary>
    internal static int? SamplesOf(string? text, int rate, int samplesPerBar, double beatsPerBar = 4.0)
    {
        string value = (text ?? string.Empty).Trim().Trim('"').Trim();
        string number = new([.. value.TakeWhile(c => char.IsDigit(c) || c is '.')]);
        string unit = value[number.Length..].Trim().ToLowerInvariant();
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || n < 0) return null;
        double samples = unit switch
        {
            "bar" or "bars" => n * samplesPerBar,
            "beat" or "beats" => n * samplesPerBar / beatsPerBar,
            "" or "s" => n * rate,
            _ => -1,
        };
        return samples < 0 ? null : (int)Math.Round(samples);
    }

    internal static short Blend(short outgoing, short incoming, (double In, double Out) w) => (short)Math.Clamp((int)Math.Round(outgoing * w.Out + incoming * w.In), short.MinValue, short.MaxValue);

    /// <summary>The part of a stretch that repeats and the crossfade that is really used: at most half of that part.</summary>
    /// <param name="length">The frames of the stretch, at least one.</param>
    /// <param name="crossfade">The crossfade asked for.</param>
    /// <param name="loopFrom">Where the part begins.</param>
    /// <param name="loopTo">Where it ends, or -1 for the end of the stretch.</param>
    /// <returns>The part and the crossfade.</returns>
    internal static (int From, int To, int Fade) LoopOf(int length, int crossfade, int loopFrom, int loopTo)
    {
        int from = Math.Clamp(loopFrom, 0, length - 1), to = loopTo < 0 ? length : Math.Clamp(loopTo, from + 1, length);
        return (from, to, Math.Clamp(crossfade, 0, (to - from) / 2));
    }

    /// <summary>
    /// Samples at the places offset, offset + 1 and so on (relative to the start of the stretch): silence beyond its end, or repeating it when loop is set. Looping: the first pass plays plain (nothing came before it);
    /// from the second pass on the start of a pass is blended with the tail of the previous one over the crossfade. loopFrom and loopTo (in the stretch) cut an intro that plays once before the loop, and an outro
    /// that plays once at the end of the block; both join the loop with the same crossfade.
    /// </summary>
    internal static short[] Place(
        short[] stretch, long offset, int length, bool loop, SampleMath math, int crossfade = 0, FadeCurve curve = FadeCurve.EqualPower, int loopFrom = 0,
        int loopTo = -1, bool[]? seam = null)
    {
        short[] result = new short[length];
        Placement placed = new(stretch, offset, length, loop, crossfade, curve, loopFrom, loopTo, math);
        for (int i = 0; i < length; i++)
        {
            result[i] = placed.At(i, out bool join);
            if (seam is not null && join) seam[i] = true;
        }

        return result;
    }

    /// <summary>
    /// The samples of <see cref="Place"/> as a function of the place (W23): Build writes them one after the other, the streaming twin of an import-audio
    /// block asks the place the song is at. No allocation in <see cref="At"/>.
    /// </summary>
    internal sealed class Placement
    {
        private readonly short[] stretch;
        private readonly long offset;
        private readonly int length;
        private readonly bool loop;
        private readonly int from;
        private readonly int to;
        private readonly int fade;
        private readonly int period;
        private readonly (double In, double Out)[] weights;
        private readonly int join;
        private readonly long start;
        private readonly int outroFade;
        private readonly long outroFrom;

        /// <summary>Initializes a new instance of the <see cref="Placement"/> class (the parameters of <see cref="Place"/>).</summary>
        public Placement(short[] stretch, long offset, int length, bool loop, int crossfade, FadeCurve curve, int loopFrom, int loopTo, SampleMath math)
        {
            this.stretch = stretch;
            this.offset = offset;
            this.length = length;
            this.loop = loop && stretch.Length > 0;
            weights = [];
            if (!this.loop) return;
            (from, to, fade) = LoopOf(stretch.Length, crossfade, loopFrom, loopTo);
            period = (to - from) - fade;
            weights = [.. Enumerable.Range(0, fade).Select(j => Weights(curve, (j + 0.5) / fade, math))];
            join = Math.Min(fade, from);
            start = from - join;   // where the first pass of the loop begins: it overlaps the end of the intro
            int outro = stretch.Length - to;
            outroFade = Math.Min(fade, outro);
            outroFrom = outro > 0 ? length - outro : long.MaxValue;
        }

        /// <summary>Gets the length in samples.</summary>
        public int Length => length;

        /// <summary>The sample at a place of the block, and whether it lies in a join of the loop.</summary>
        /// <param name="i">The place, from 0.</param>
        /// <param name="seam">Whether the place is in a join (the intro handing over, a loop's crossfade, the outro coming in).</param>
        /// <returns>The sample.</returns>
        public short At(long i, out bool seam)
        {
            seam = false;
            if (i < 0 || i >= length || stretch.Length == 0) return 0;
            long at = offset + i;
            if (!loop) return at >= 0 && at < stretch.Length ? stretch[at] : (short)0;
            short value = Looped(at, ref seam);
            if (i < Math.Max(0, outroFrom)) return value;
            int j = (int)(i - outroFrom);
            if (j >= outroFade) return stretch[to + j];
            seam = true;
            return Blend(value, stretch[to + j], weights[j * fade / Math.Max(1, outroFade)]);
        }

        // the loop's own sample (before the outro): the intro, the hand-over to the first pass, then the passes with their crossfades
        private short Looped(long at, ref bool seam)
        {
            if (at < 0) return 0;
            if (at < start) return stretch[at];
            long x = at - start;
            if (at < from)
            {
                // the intro hands over to the first pass of the loop
                if (join == 0) return stretch[at];
                seam = true;
                return Blend(stretch[at], stretch[from + (int)x], weights[(int)(x * fade / join)]);
            }

            long y = at - start;
            if (fade > 0 && y >= period && y % period < fade)
            {
                int p = (int)(y % period);
                seam = true;
                return Blend(stretch[from + period + p], stretch[from + p], weights[p]);
            }

            return stretch[from + (int)(y % period)];
        }
    }
}

/// <summary>The cut block: keeps a stretch of its input (from a start to an end, or the first or last seconds) and plays it from the start of the block, once or repeated.</summary>
internal sealed class CutRenderer : IBlockRenderer
{
    public string BlockType => "cut";
    public string Id => "builtin.cut";
    public string Version => "1";

    private static IReadOnlyList<RenderOutput> RenderFloat(byte[] input, Func<string, string> value)
    {
        (float[] left, float[] right, bool stereo, int rate) = FloatTake.Decode(input);
        (int Start, int End) range = AudioCut.Range(left.Length, rate, value("start"), value("end"), value("first"), value("last"));
        bool loop = value("loop") == "on";
        float[] l = CutFloat.Place(left[range.Start..range.End], left.Length, loop);
        float[] r = stereo ? CutFloat.Place(right[range.Start..range.End], left.Length, loop) : l;
        byte[] output = FloatTake.Encode(l, stereo ? r : null, rate);
        return [new RenderOutput("audio", output), new RenderOutput("out", output)];
    }

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        byte[] input = request.Inputs.TryGetValue("in", out byte[]? connected) ? connected : Wav.Encode(new short[request.BarCount * request.SamplesPerBar], request.SampleRate, cancellationToken);
        string Value(string name) => request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? request.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        if (Value("enabled") != "off" && FloatTake.Makes(BlockType, false, request.FloatMode)) return ValueTask.FromResult(RenderFloat(input, Value));
        (StereoBuffer channels, int rate) = ChannelAudio.Decode(input);
        if (Value("enabled") == "off") return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", input), new RenderOutput("out", input)]);
        (int Start, int End) range = AudioCut.Range(channels.Length, rate, Value("start"), Value("end"), Value("first"), Value("last"));
        bool loop = Value("loop") == "on";
        // legacy (#2707): the cut block has no math word and no crossfade, so no weight is made with the maths
        StereoBuffer cut = new(
            AudioCut.Place(AudioCut.Take(channels.Left, range), 0, channels.Length, loop, SampleMath.Legacy),
            AudioCut.Place(AudioCut.Take(channels.Right, range), 0, channels.Length, loop, SampleMath.Legacy));
        byte[] output = StereoWav.Encode(cut, rate);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", output), new RenderOutput("out", output)]);
    }
}

/// <summary>The float path of the cut block (ample 3): the same stretch and placement on float samples.</summary>
internal static class CutFloat
{
    internal static float[] Place(float[] stretch, int length, bool loop)
    {
        float[] result = new float[length];
        if (stretch.Length == 0) return result;
        for (int i = 0; i < length; i++)
        {
            if (loop) result[i] = stretch[i % stretch.Length];
            else if (i < stretch.Length) result[i] = stretch[i];
        }

        return result;
    }
}

/// <summary>The shift block: moves its input later (or earlier) in time by some seconds or beats, so one block can start a little late without moving it on the timeline. What moves past the end of the block is cut off.</summary>
/// <summary>Puts the connected inputs one after the other with a gap between them (in1, then in2, ...): spoken phrases with pauses, hits in a row.</summary>
internal sealed class JoinRenderer : IBlockRenderer
{
    public string BlockType => "join";
    public string Id => "builtin.join";
    public string Version => "1";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        string Value(string name) => request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? request.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        if (Value("enabled") != "off" && FloatTake.Makes(BlockType, false, request.FloatMode) && request.Inputs.Keys.Any(k => k.StartsWith("in", StringComparison.Ordinal)))
        {
            return ValueTask.FromResult(RenderFloat(request, Value, cancellationToken));
        }

        List<(StereoBuffer Buffer, int Rate)> parts = [];
        for (int i = 1; i <= 8; i++)
        {
            if (request.Inputs.TryGetValue("in" + i, out byte[]? input)) parts.Add(ChannelAudio.Decode(input));
        }

        int rate = parts.Count > 0 ? parts[0].Rate : request.SampleRate;
        if (Value("enabled") == "off" || parts.Count == 0)
        {
            byte[] first = parts.Count > 0 ? StereoWav.Encode(parts[0].Buffer, rate) : StereoWav.Encode(new StereoBuffer(new short[request.BarCount * request.SamplesPerBar], new short[request.BarCount * request.SamplesPerBar]), rate);
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", first), new RenderOutput("out", first)]);
        }

        // the gap is seconds plus beats (a beat is a quarter of a bar); it never goes below zero
        long gap = JoinTiming.Gap(Value, rate, request.BaseBar, request.BaseBeats);
        long total = parts.Sum(p => (long)p.Buffer.Length) + (gap * (parts.Count - 1));
        if (total > (long)JoinTiming.MaxSeconds * rate) throw new AmpleException("AMP5100", "The joined sound would be longer than ten minutes.");
        short[] left = new short[total], right = new short[total];
        long at = 0;
        foreach ((StereoBuffer buffer, int _) in parts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Array.Copy(buffer.Left, 0, left, at, buffer.Length);
            Array.Copy(buffer.Right, 0, right, at, buffer.Length);
            at += buffer.Length + gap;
        }

        byte[] output = StereoWav.Encode(new StereoBuffer(left, right), rate);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", output), new RenderOutput("out", output)]);
    }

    // ample 3: the same gap and the same placing on float samples
    private static IReadOnlyList<RenderOutput> RenderFloat(RenderRequest request, Func<string, string> value, CancellationToken cancellationToken)
    {
        List<(float[] Left, float[] Right, int Rate)> parts = [];
        for (int i = 1; i <= 8; i++)
        {
            if (!request.Inputs.TryGetValue("in" + i, out byte[]? input)) continue;
            (float[] l, float[] r, bool stereo, int partRate) = FloatTake.Decode(input);
            parts.Add((l, stereo ? r : l, partRate));
        }

        int rate = parts[0].Rate;
        long gap = JoinTiming.Gap(value, rate, request.BaseBar, request.BaseBeats);
        long total = parts.Sum(p => (long)p.Left.Length) + (gap * (parts.Count - 1));
        if (total > (long)JoinTiming.MaxSeconds * rate) throw new AmpleException("AMP5100", "The joined sound would be longer than ten minutes.");
        float[] left = new float[total], right = new float[total];
        long at = 0;
        foreach ((float[] pl, float[] pr, int _) in parts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Array.Copy(pl, 0, left, at, pl.Length);
            Array.Copy(pr, 0, right, at, pr.Length);
            at += pl.Length + gap;
        }

        byte[] output = FloatTake.Encode(left, right, rate);
        return [new RenderOutput("audio", output), new RenderOutput("out", output)];
    }
}

/// <summary>Where the join block puts its parts: the one rule of the build, the live twin and the segment planner.</summary>
public static class JoinTiming
{
    /// <summary>The most the joined sound may last, in seconds (longer is the build's error AMP5100).</summary>
    public const int MaxSeconds = 600;

    /// <summary>The frames of silence between two parts: seconds plus beats (a beat is a quarter of a bar), never below zero.</summary>
    /// <param name="value">The block's value of a parameter (its own, else the template's).</param>
    /// <param name="rate">The rate of the first part.</param>
    /// <param name="samplesPerBar">The frames of a bar.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The gap in frames.</returns>
    public static long Gap(Func<string, string> value, int rate, int samplesPerBar, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Math.Max(0, (long)Math.Round((Number(value("seconds")) * rate) + (Number(value("beats")) * samplesPerBar / beatsPerBar)));
    }

    /// <summary>The first frame of each part: the lengths of the parts before it plus a gap for each.</summary>
    /// <param name="lengths">The frames of each part, in the order of the ports.</param>
    /// <param name="gap">The frames between two parts.</param>
    /// <returns>The first frame of each part; the last item is the length of the whole (no gap after the last part).</returns>
    public static long[] Starts(IReadOnlyList<long> lengths, long gap)
    {
        ArgumentNullException.ThrowIfNull(lengths);
        long[] starts = new long[lengths.Count + 1];
        long at = 0;
        for (int i = 0; i < lengths.Count; i++)
        {
            starts[i] = at;
            at += lengths[i] + (i < lengths.Count - 1 ? gap : 0);
        }

        starts[lengths.Count] = at;
        return starts;
    }

    private static double Number(string text)
    {
        string value = text.Trim().Trim('"').TrimEnd('s', 'S').Trim();
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : 0;
    }
}

internal sealed class ShiftRenderer : IBlockRenderer
{
    public string BlockType => "shift";
    public string Id => "builtin.shift";
    public string Version => "1";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        byte[] input = request.Inputs.TryGetValue("in", out byte[]? connected) ? connected : Wav.Encode(new short[request.BarCount * request.SamplesPerBar], request.SampleRate, cancellationToken);
        string Value(string name) => request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? request.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        (StereoBuffer channels, int rate) = ChannelAudio.Decode(input);
        if (Value("enabled") == "off") return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", input), new RenderOutput("out", input)]);
        // a beat is a quarter of a bar; seconds and beats add up, and a minus moves the sound earlier
        double seconds = Signed(Value("seconds"));
        double beats = Signed(Value("beats"));
        long shift = (long)Math.Round((seconds * rate) + (beats * request.BaseBar / request.BaseBeats));
        // the output is as long as the block itself, so a sound can be moved past the end of its input (a delay of 30 seconds)
        int outputLength = Math.Max(channels.Length, request.BarCount * request.SamplesPerBar);
        short[] Move(short[] source)
        {
            short[] moved = new short[outputLength];
            for (int i = 0; i < moved.Length; i++)
            {
                long from = i - shift;
                if (from >= 0 && from < source.Length) moved[i] = source[from];
            }

            return moved;
        }

        if (FloatTake.Makes(BlockType, false, request.FloatMode))
        {
            // ample 3: the same move on float samples
            (float[] fl, float[] fr, bool _, int _) = FloatTake.Decode(input);
            float[] MoveFloat(float[] source)
            {
                float[] moved = new float[outputLength];
                for (int i = 0; i < moved.Length; i++)
                {
                    long from = i - shift;
                    if (from >= 0 && from < source.Length) moved[i] = source[from];
                }

                return moved;
            }

            byte[] floatOutput = FloatTake.Encode(MoveFloat(fl), MoveFloat(fr), rate);
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", floatOutput), new RenderOutput("out", floatOutput)]);
        }

        byte[] output = StereoWav.Encode(new StereoBuffer(Move(channels.Left), Move(channels.Right)), rate);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", output), new RenderOutput("out", output)]);
    }

    private static double Signed(string text)
    {
        string value = text.Trim().Trim('"').TrimEnd('s', 'S').Trim();
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : 0;
    }
}

/// <summary>The region-merge block: the one place where a region (the joins of a loop, after its effects) becomes audio again. With the body connected it is body plus region; with only the region it is the processed region alone.</summary>
internal sealed class RegionMergeRenderer : IBlockRenderer
{
    public string BlockType => "region-merge";
    public string Id => "builtin.region-merge";
    public string Version => "1";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        List<(StereoBuffer Buffer, int Rate)> parts = [];
        foreach (string name in new[] { "body", "region" })
        {
            if (request.Inputs.TryGetValue(name, out byte[]? input)) parts.Add(ChannelAudio.Decode(input));
        }

        int rate = parts.Count > 0 ? parts[0].Rate : request.SampleRate;
        int length = parts.Count > 0 ? parts.Max(p => p.Buffer.Length) : request.BarCount * request.SamplesPerBar;
        if (FloatTake.Makes(BlockType, false, request.FloatMode)) return ValueTask.FromResult(RenderFloat(request, rate, length));   // ample 3: the sum as floats, no clamp
        short[] left = new short[length], right = new short[length];
        foreach ((StereoBuffer buffer, _) in parts)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                left[i] = (short)Math.Clamp(left[i] + buffer.Left[i], short.MinValue, short.MaxValue);
                right[i] = (short)Math.Clamp(right[i] + buffer.Right[i], short.MinValue, short.MaxValue);
            }
        }

        byte[] output = StereoWav.Encode(new StereoBuffer(left, right), rate);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", output), new RenderOutput("out", output)]);
    }

    // body plus region as floats (the takes as Build decodes them, summed in float, body first), no clamp: a float take may pass full scale
    private static IReadOnlyList<RenderOutput> RenderFloat(RenderRequest request, int rate, int length)
    {
        float[] left = new float[length], right = new float[length];
        foreach (string name in new[] { "body", "region" })
        {
            if (!request.Inputs.TryGetValue(name, out byte[]? input)) continue;
            (float[] l, float[] r, bool _, int _) = FloatTake.Decode(input);
            for (int i = 0; i < l.Length && i < length; i++)
            {
                left[i] += l[i];
                right[i] += r[i];
            }
        }

        byte[] output = FloatTake.Encode(left, right, rate);
        return [new RenderOutput("audio", output), new RenderOutput("out", output)];
    }
}
