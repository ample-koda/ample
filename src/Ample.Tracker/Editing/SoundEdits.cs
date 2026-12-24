using Ample.Speech;
using Ample.Tracker.Foundations;
using Ample.Tracker.Playing;

namespace Ample.Tracker.Editing;

/// <summary>Changes the sound of a sample. The result is a new file; the old one stays as it is.</summary>
internal static class SoundEdits
{
    private const int Taps = 48;

    // At most this many points of the resampling are kept.
    private const int MostPoints = 1 << 22;

    // The least and the greatest value of a frame.
    private static int Low(TrackerSample s) => s.Encoding == SampleEncoding.Pcm8 ? -128 : -32768;

    private static short Fit(TrackerSample s, double v)
    {
        // The nearest whole value; a half goes away from zero, so a sound turned around stays the same sound.
        double n = v < 0 ? -Math.Floor(0.5 - v) : Math.Floor(v + 0.5);
        int low = Low(s);
        return (short)Math.Clamp(n, low, -low - 1);
    }

    private static short[] Copy(TrackerSample s)
    {
        short[] data = new short[s.Data.Length];
        ReadOnlySpan<short> old = s.Data.Span;
        for (int i = 0; i < data.Length; i++) data[i] = old[i];
        return data;
    }

    private static void Keep(EditState state, int sample, TrackerSample s, short[] data)
    {
        TrackerSample made = s with { Data = data, Frames = data.Length / s.Channels };
        state.SetSample(sample, state.Write(made, s.TextPath));
    }

    // The frames of a range, both ends checked: from and up to; null and refused when it is none.
    private static int[]? Range(EditState state, TrackerSample s, int from, int to)
    {
        int end = to == -1 ? s.Frames : to;
        if (!state.Within("The first frame", from, 0, s.Frames - 1) || !state.Within("The end of the range", end, from + 1, s.Frames)) return null;
        return [from, end];
    }

    // A loop after frames went out from one frame up to another.
    private static TrackerLoop? Without(TrackerLoop? loop, int from, int to)
    {
        if (loop is null) return null;
        int start = Pulled(loop.Value.Start, from, to), end = Pulled(loop.Value.End, from, to);
        return end - start < 1 ? null : loop.Value with { Start = start, End = end };
    }

    private static int Pulled(int frame, int from, int to) => frame <= from ? frame : frame < to ? from : frame - (to - from);

    private static int[] CuesWithout(TrackerSample s, int from, int to)
    {
        List<int> cues = [];
        foreach (int cue in s.Cues) cues.Add(Pulled(cue, from, to));
        return [.. cues];
    }

    // A loop after frames came in at a frame. A loop that has the frame inside it gets longer.
    private static TrackerLoop? With(TrackerLoop? loop, int at, int count)
    {
        if (loop is null) return null;
        TrackerLoop l = loop.Value;
        return l with { Start = l.Start >= at ? l.Start + count : l.Start, End = l.End > at ? l.End + count : l.End };
    }

    private static int[] CuesWith(TrackerSample s, int at, int count)
    {
        List<int> cues = [];
        foreach (int cue in s.Cues) cues.Add(cue >= at ? cue + count : cue);
        return [.. cues];
    }

    /// <summary>Keeps the frames of a range.</summary>
    internal static void Crop(EditState state, int sample, int from, int to)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        int[]? r = s is null ? null : Range(state, s, from, to);
        if (s is null || r is null) return;
        TrackerSample behind = Out(s, r[1], s.Frames);
        Keep(state, sample, Out(behind, 0, r[0]), Part(s, r[0], r[1]));
    }

    private static short[] Part(TrackerSample s, int from, int to)
    {
        short[] data = new short[(to - from) * s.Channels];
        ReadOnlySpan<short> old = s.Data.Span;
        for (int i = 0; i < data.Length; i++) data[i] = old[from * s.Channels + i];
        return data;
    }

    // The settings of a sample after a range went out; the sound itself is not touched.
    private static TrackerSample Out(TrackerSample s, int from, int to) => from == to
        ? s
        : s with { Loop = Without(s.Loop, from, to), Sustain = Without(s.Sustain, from, to), Cues = [.. CuesWithout(s, from, to)] };

    /// <summary>Takes a range out.</summary>
    internal static void Cut(EditState state, int sample, int from, int to)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        int[]? r = s is null ? null : Range(state, s, from, to);
        if (s is null || r is null) return;
        int count = r[1] - r[0];
        if (count == s.Frames)
        {
            state.Bad("That is the whole sample: delete it instead.");
            return;
        }

        short[] data = new short[(s.Frames - count) * s.Channels];
        ReadOnlySpan<short> old = s.Data.Span;
        for (int i = 0; i < data.Length; i++) data[i] = old[i < r[0] * s.Channels ? i : i + count * s.Channels];
        Keep(state, sample, Out(s, r[0], r[1]), data);
    }

    /// <summary>Scales a range from one percentage to another; the last frame has the second.</summary>
    internal static void Scale(EditState state, int sample, int from, int to, double start, double end)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        int[]? r = s is null ? null : Range(state, s, from, to);
        if (s is null || r is null || !state.Within("The percentage", start, -10000, 10000) || !state.Within("The percentage", end, -10000, 10000)) return;
        short[] data = Copy(s);
        int steps = Math.Max(1, r[1] - r[0] - 1);
        for (int f = r[0]; f < r[1]; f++)
        {
            double percent = start == end ? start : start + (end - start) * (f - r[0]) / steps;
            for (int c = 0; c < s.Channels; c++) data[f * s.Channels + c] = Fit(s, data[f * s.Channels + c] * percent / 100);
        }

        Keep(state, sample, s, data);
    }

    /// <summary>Makes the loudest value of a range full scale.</summary>
    internal static void Normalize(EditState state, int sample, int from, int to)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        int[]? r = s is null ? null : Range(state, s, from, to);
        if (s is null || r is null) return;
        short[] data = Copy(s);
        int loudest = 0, full = -Low(s) - 1;
        for (int i = r[0] * s.Channels; i < r[1] * s.Channels; i++) loudest = Math.Max(loudest, Math.Abs((int)data[i]));
        if (loudest == 0)
        {
            state.Bad("This range is silent: nothing can be made louder.");
            return;
        }

        for (int i = r[0] * s.Channels; i < r[1] * s.Channels; i++) data[i] = Fit(s, (double)data[i] * full / loudest);
        Keep(state, sample, s, data);
    }

    /// <summary>Turns a range around in time.</summary>
    internal static void Reverse(EditState state, int sample, int from, int to)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        int[]? r = s is null ? null : Range(state, s, from, to);
        if (s is null || r is null) return;
        short[] data = Copy(s);
        ReadOnlySpan<short> old = s.Data.Span;
        for (int f = r[0]; f < r[1]; f++)
        {
            for (int c = 0; c < s.Channels; c++) data[f * s.Channels + c] = old[(r[0] + r[1] - 1 - f) * s.Channels + c];
        }

        // The loops and cue points of a whole sample turn around with it.
        bool whole = r[1] - r[0] == s.Frames;
        Keep(state, sample, whole ? s with { Loop = Turned(s.Loop, s.Frames), Sustain = Turned(s.Sustain, s.Frames), Cues = [.. TurnedCues(s)] } : s, data);
    }

    private static TrackerLoop? Turned(TrackerLoop? loop, int frames) => loop is null ? null : loop.Value with { Start = frames - loop.Value.End, End = frames - loop.Value.Start };

    private static int[] TurnedCues(TrackerSample s)
    {
        List<int> cues = [];
        for (int i = s.Cues.Length - 1; i >= 0; i--) cues.Add(s.Frames - s.Cues[i]);
        return [.. cues];
    }

    /// <summary>Takes the mean of each side out of a range.</summary>
    internal static void RemoveDc(EditState state, int sample, int from, int to)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        int[]? r = s is null ? null : Range(state, s, from, to);
        if (s is null || r is null) return;
        short[] data = Copy(s);
        for (int c = 0; c < s.Channels; c++)
        {
            double sum = 0;
            for (int f = r[0]; f < r[1]; f++) sum += data[f * s.Channels + c];
            double mean = sum / (r[1] - r[0]);
            for (int f = r[0]; f < r[1]; f++) data[f * s.Channels + c] = Fit(s, data[f * s.Channels + c] - mean);
        }

        Keep(state, sample, s, data);
    }

    // The sound of a file with the sides, the size and the rate of a sample; null and refused when the file cannot be used.
    private static double[]? Like(EditState state, TrackerSample s, string path)
    {
        TrackerSample? file = state.Take(path, "");
        if (file is null) return null;
        if (file.Frames == 0)
        {
            state.Bad($"{path} has no sound.");
            return null;
        }

        double size = file.Encoding == s.Encoding ? 1 : s.Encoding == SampleEncoding.Pcm16 ? 256 : 1.0 / 256;
        ReadOnlySpan<short> data = file.Data.Span;
        double[] sound = new double[file.Frames * s.Channels];
        for (int f = 0; f < file.Frames; f++)
        {
            double left = data[f * file.Channels] * size, right = data[f * file.Channels + file.Channels - 1] * size;
            if (s.Channels == 2)
            {
                sound[f * 2] = left;
                sound[f * 2 + 1] = right;
            }
            else
            {
                sound[f] = file.Channels == 2 ? (left + right) / 2 : left;
            }
        }

        return file.C5Rate == s.C5Rate ? sound : Resampled(sound, s.Channels, file.C5Rate, s.C5Rate);
    }

    /// <summary>Adds the sound of a file from a frame on; a longer sound makes the sample longer.</summary>
    internal static void Mix(EditState state, int sample, int at, string path, double percent)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        if (s is null || !state.Within("The frame", at, 0, s.Frames) || !state.Within("The percentage", percent, -10000, 10000)) return;
        double[]? sound = Like(state, s, path);
        if (sound is null) return;
        int from = at * s.Channels;
        if (!Fits(state, Math.Max(s.Data.Length, from + sound.Length) / s.Channels)) return;
        short[] data = new short[Math.Max(s.Data.Length, from + sound.Length)];
        ReadOnlySpan<short> old = s.Data.Span;
        for (int i = 0; i < data.Length; i++)
        {
            double v = i < old.Length ? old[i] : 0;
            data[i] = i < from || i - from >= sound.Length ? (short)v : Fit(s, v + sound[i - from] * percent / 100);
        }

        Keep(state, sample, s, data);
    }

    private static bool Fits(EditState state, int frames)
    {
        if (frames <= ModelLimits.Frames) return true;
        state.Over($"A sample has at most {ModelLimits.Frames} frames.");
        return false;
    }

    /// <summary>Puts the sound of a file in at a frame.</summary>
    internal static void Insert(EditState state, int sample, int at, string path)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        if (s is null || !state.Within("The frame", at, 0, s.Frames)) return;
        double[]? sound = Like(state, s, path);
        if (sound is null || !Fits(state, s.Frames + sound.Length / s.Channels)) return;
        int from = at * s.Channels, count = sound.Length / s.Channels;
        short[] data = new short[s.Data.Length + sound.Length];
        ReadOnlySpan<short> old = s.Data.Span;
        for (int i = 0; i < data.Length; i++) data[i] = i < from ? old[i] : i - from < sound.Length ? Fit(s, sound[i - from]) : old[i - sound.Length];
        Keep(state, sample, s with { Loop = With(s.Loop, at, count), Sustain = With(s.Sustain, at, count), Cues = [.. CuesWith(s, at, count)] }, data);
    }

    /// <summary>Makes one side of two.</summary>
    internal static void ToMono(EditState state, int sample, string use)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        if (s is null || state.Choice("What to keep", use, ["left", "right", "mix"]) < 0) return;
        if (s.Channels == 1)
        {
            state.Bad($"Sample {sample} has one side already.");
            return;
        }

        short[] data = new short[s.Frames];
        ReadOnlySpan<short> old = s.Data.Span;
        for (int f = 0; f < data.Length; f++)
        {
            int left = old[f * 2], right = old[f * 2 + 1];
            data[f] = use == "left" ? (short)left : use == "right" ? (short)right : Fit(s, (left + right) / 2.0);
        }

        Keep(state, sample, s with { Channels = 1 }, data);
    }

    /// <summary>Makes two equal sides of one.</summary>
    internal static void ToStereo(EditState state, int sample)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        if (s is null) return;
        if (s.Channels == 2)
        {
            state.Bad($"Sample {sample} has two sides already.");
            return;
        }

        short[] data = new short[s.Frames * 2];
        ReadOnlySpan<short> old = s.Data.Span;
        for (int i = 0; i < data.Length; i++) data[i] = old[i / 2];
        Keep(state, sample, s with { Channels = 2 }, data);
    }

    /// <summary>Makes 8 bits of 16. Dither adds two random numbers of a step each before the rounding, so what is lost is an even
    /// hiss.</summary>
    internal static void To8Bit(EditState state, int sample, bool dither, uint seed)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        if (s is null) return;
        if (s.Encoding == SampleEncoding.Pcm8)
        {
            state.Bad($"Sample {sample} has 8 bits already.");
            return;
        }

        TrackerSample made = s with { Encoding = SampleEncoding.Pcm8 };
        EditRandom random = new EditRandom(seed);
        short[] data = Copy(s);
        for (int i = 0; i < data.Length; i++)
        {
            double noise = dither ? (random.Below(65536) + random.Below(65536) - 65535) / 65536.0 : 0;
            data[i] = Fit(made, data[i] / 256.0 + noise);
        }

        Keep(state, sample, made, data);
    }

    /// <summary>Makes 16 bits of 8.</summary>
    internal static void To16Bit(EditState state, int sample)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        if (s is null) return;
        if (s.Encoding == SampleEncoding.Pcm16)
        {
            state.Bad($"Sample {sample} has 16 bits already.");
            return;
        }

        short[] data = Copy(s);
        for (int i = 0; i < data.Length; i++) data[i] = (short)(data[i] * 256);
        Keep(state, sample, s with { Encoding = SampleEncoding.Pcm16 }, data);
    }

    private static int Length(int frames, int rate, int to) => (int)Math.Max(1, ((long)frames * to + rate / 2) / rate);

    // The greatest number that divides both.
    private static int Common(int a, int b)
    {
        while (b != 0)
        {
            int rest = a % b;
            a = b;
            b = rest;
        }

        return a;
    }

    /// <summary>A sound at another rate: a sinc with 48 points and a Kaiser window, cut off below half of the lower rate. The
    /// points of a place add up to one, so a level stays a level.</summary>
    internal static double[] Resampled(double[] sound, int channels, int rate, int to)
    {
        int frames = sound.Length / channels, length = Length(frames, rate, to);
        double low = Math.Min(1.0, (double)to / rate) * 0.95, all = Kernel.Bessel(9), reach = Taps / 2 / Math.Min(1.0, (double)to / rate);
        int wide = (int)Math.Ceiling(reach);

        // The places between two frames come back after a while: their points are kept when there is room for them all.
        int step = Common(rate, to), places = to / step, points = wide * 2;
        bool keeps = (long)places * points <= MostPoints;
        double[] made = new double[length * channels], table = new double[(keeps ? places : 1) * points];
        bool[] known = new bool[keeps ? places : 1];
        for (int f = 0; f < length; f++)
        {
            long place = (long)f * (rate / step);
            int first = (int)(place / places) - wide + 1, rest = (int)(place % places), row = keeps ? rest : 0;
            if (!keeps || !known[row])
            {
                double sum = 0;
                for (int k = 0; k < points; k++)
                {
                    double x = k - wide + 1 - (double)rest / places, part = x / reach, turn = Math.PI * x * low;
                    double value = Math.Abs(part) >= 1 ? 0 : (x == 0 ? 1 : DeterministicMath.Sin(turn) / turn) * Kernel.Bessel(9 * Math.Sqrt(1 - part * part)) / all;
                    table[row * points + k] = value;
                    sum += value;
                }

                for (int k = 0; k < points; k++) table[row * points + k] /= sum;
                known[row] = true;
            }

            for (int c = 0; c < channels; c++)
            {
                double v = 0;
                for (int k = 0; k < points; k++) v += sound[Math.Clamp(first + k, 0, frames - 1) * channels + c] * table[row * points + k];
                made[f * channels + c] = v;
            }
        }

        return made;
    }

    private static int Moved(int frame, int rate, int to, int frames) => (int)Math.Min(((long)frame * to + rate / 2) / rate, frames);

    private static TrackerLoop? MovedLoop(TrackerLoop? loop, int rate, int to, int frames)
    {
        if (loop is null) return null;
        int start = Math.Min(Moved(loop.Value.Start, rate, to, frames), frames - 1);
        return loop.Value with { Start = start, End = Math.Max(start + 1, Moved(loop.Value.End, rate, to, frames)) };
    }

    /// <summary>Gives a sample another rate and the same pitch.</summary>
    internal static void Resample(EditState state, int sample, int rate)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        if (s is null || !state.Within("The rate", rate, 100, 768000)) return;
        if (s.C5Rate < 1 || (double)s.Frames * rate / s.C5Rate > ModelLimits.Frames)
        {
            state.Over($"A sample has at most {ModelLimits.Frames} frames.");
            return;
        }

        if (rate == s.C5Rate) return;
        ReadOnlySpan<short> old = s.Data.Span;
        double[] sound = new double[old.Length];
        for (int i = 0; i < sound.Length; i++) sound[i] = old[i];
        double[] made = Resampled(sound, s.Channels, s.C5Rate, rate);
        short[] data = new short[made.Length];
        for (int i = 0; i < data.Length; i++) data[i] = Fit(s, made[i]);
        int frames = data.Length / s.Channels, now = s.C5Rate;
        List<int> cues = [];
        foreach (int cue in s.Cues) cues.Add(Moved(cue, now, rate, frames));
        TrackerSample next = s with { C5Rate = rate, Loop = MovedLoop(s.Loop, now, rate, frames), Sustain = MovedLoop(s.Sustain, now, rate, frames), Cues = [.. cues] };
        if (state.Format == TrackerFormat.Xm || state.Format == TrackerFormat.Mod)
        {
            // These play by the transpose and the finetune: 128 steps in a semitone of an XM, 8 in one of a MOD.
            int unit = state.Format == TrackerFormat.Mod ? 8 : 128, steps = s.RelativeNote * unit + s.Finetune + (int)Math.Floor(Logs.Log2((double)rate / now) * 12 * unit + 0.5);
            int transpose = (int)Math.Floor((double)(steps + unit / 2) / unit);
            if (transpose < -128 || transpose > 127)
            {
                state.Bad($"With the rate {rate} this sample would need a transpose of {transpose} semitones; it can have -128 to 127.");
                return;
            }

            next = next with { RelativeNote = (sbyte)transpose, Finetune = (sbyte)(steps - transpose * unit) };
        }

        Keep(state, sample, next, data);
    }

    // A loop that is there; null and refused when there is none.
    private static TrackerLoop? Looped(EditState state, TrackerSample s, int sample, bool sustain)
    {
        TrackerLoop? loop = sustain ? s.Sustain : s.Loop;
        if (loop is null) state.NotThere($"{(sustain ? "sustain loop" : "loop")} in sample {sample}");
        return loop;
    }

    /// <summary>Blends the end of a loop into what stands before its start, so the step back is not heard.</summary>
    internal static void Crossfade(EditState state, int sample, int frames, bool equalPower, bool sustain)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        TrackerLoop? found = s is null ? null : Looped(state, s, sample, sustain);
        if (s is null || found is null) return;
        TrackerLoop loop = found.Value;
        if (loop.Kind == LoopKind.PingPong)
        {
            state.Bad("A ping-pong loop has no step back: unroll it first.");
            return;
        }

        int most = Math.Min(loop.Start, loop.End - loop.Start);
        if (most < 1)
        {
            state.Bad("There is nothing before the start of this loop to blend with.");
            return;
        }

        if (!state.Within("The number of frames to blend", frames, 1, most)) return;
        short[] data = Copy(s);
        ReadOnlySpan<short> old = s.Data.Span;
        for (int f = 0; f < frames; f++)
        {
            // The last frame of the loop becomes wholly the one before its start.
            double into = (double)(f + 1) / frames, a = equalPower ? Math.Sqrt(1 - into) : 1 - into, b = equalPower ? Math.Sqrt(into) : into;
            int end = (loop.End - frames + f) * s.Channels, start = (loop.Start - frames + f) * s.Channels;
            for (int c = 0; c < s.Channels; c++) data[end + c] = Fit(s, old[end + c] * a + old[start + c] * b);
        }

        Keep(state, sample, s, data);
    }

    /// <summary>Writes the way back of a ping-pong loop out behind it and makes it a forward loop.</summary>
    internal static void Unroll(EditState state, int sample, bool sustain)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        TrackerLoop? found = s is null ? null : Looped(state, s, sample, sustain);
        if (s is null || found is null) return;
        TrackerLoop loop = found.Value;
        if (loop.Kind != LoopKind.PingPong)
        {
            state.Bad("This loop goes forward already.");
            return;
        }

        int count = loop.End - loop.Start;
        if (!Fits(state, s.Frames + count)) return;
        short[] data = new short[s.Data.Length + count * s.Channels];
        ReadOnlySpan<short> old = s.Data.Span;
        for (int f = 0; f < data.Length / s.Channels; f++)
        {
            int from = f < loop.End ? f : f < loop.End + count ? loop.End * 2 - 1 - f : f - count;
            for (int c = 0; c < s.Channels; c++) data[f * s.Channels + c] = old[from * s.Channels + c];
        }

        TrackerLoop longer = loop with { End = loop.End + count, Kind = LoopKind.Forward };
        TrackerLoop? other = With(sustain ? s.Loop : s.Sustain, loop.End, count);
        Keep(state, sample, s with { Loop = sustain ? other : longer, Sustain = sustain ? longer : other, Cues = [.. CuesWith(s, loop.End, count)] }, data);
    }

    /// <summary>Writes values from a frame on, on both sides (0), the left (1) or the right (2).</summary>
    internal static void Draw(EditState state, int sample, int at, int[] values, int side)
    {
        TrackerSample? s = SampleEdits.Sound(state, sample);
        if (s is null || !state.Within("The first frame", at, 0, s.Frames - 1) || !state.Within("The side", side, 0, s.Channels == 2 ? 2 : 0)) return;
        if (!state.Within("The number of values", values.Length, 1, s.Frames - at)) return;
        short[] data = Copy(s);
        int low = Low(s);
        for (int i = 0; i < values.Length; i++)
        {
            if (!state.Within("A value", values[i], low, -low - 1)) return;
            for (int c = 0; c < s.Channels; c++)
            {
                if (side == 0 || side == c + 1) data[(at + i) * s.Channels + c] = (short)values[i];
            }
        }

        Keep(state, sample, s, data);
    }
}
