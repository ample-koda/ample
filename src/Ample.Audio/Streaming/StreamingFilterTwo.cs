using System.Globalization;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    /// <summary>The filter 2.0 (a written model) as a twin: the samples of <c>Effects.FilterTwo</c>, from the same <see cref="Voice.Filters"/>.</summary>
    private static FilterTwoStream? FilterTwo(Func<string, string> t, int sampleRate, int channels, StreamTiming? timing)
    {
        if (FilterTwoReason(t) is not null) return null;
        static double Number(string text) =>
            double.TryParse(text.Replace("%", string.Empty, StringComparison.Ordinal).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;
        bool Moves(string name) => Automation.Is(t(name));
        double lfoCycles = AudioEffects.FilterLfoCycles(t("lfo_rate"));
        LiveCurve? lfoDepths = null;   // octaves, in hundredths
        if (lfoCycles > 0 && !Following(t("lfo_depth"), timing, 0, 8, out lfoDepths)) return null;
        double lfoDepth = Math.Clamp(Decibels.Hundredths(t("lfo_depth"), 0), 0, 800) / 100.0;
        bool lfoOn = lfoCycles > 0 && (lfoDepth > 0 || lfoDepths is not null);
        if (lfoOn && timing is null) return null;

        // a curve in hundredths, as CurveReader.PerSample and Automation.CurveCenti read it; false when it cannot be followed
        bool Curve(string name, int min, int max, out LiveCurve? curve)
        {
            curve = !Moves(name) ? null
                : name is "cutoff" or "resonance" ? LiveCurve.OfCenti(t(name), timing, min, max)
                : LiveCurve.Of(t(name), timing, v => Math.Clamp(v, min * 100, max * 100), fades: false, scale: 100);
            return curve is not null || !Moves(name);
        }

        if (!Curve("cutoff", 20, 20000, out LiveCurve? cutoffs) || !Curve("resonance", 0, 100, out LiveCurve? resonances) || !Curve("drive", 0, 100, out LiveCurve? drives)
            || !Curve("gain", -24, 24, out LiveCurve? gains) || !Curve("vowel", 0, 4, out LiveCurve? vowels))
        {
            return null;
        }

        Voice.FilterSpec spec = new(
            Type: t("type") is { Length: > 0 } type ? type : "lowpass",
            Model: t("model"),
            Slope: int.TryParse(t("slope"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slope) ? slope : 12,
            Resonance: resonances is null ? Math.Clamp(Number(t("resonance")), 0, 100) : 0,
            Drive: Math.Clamp(Number(t("drive")), 0, 100),
            GainDb: Math.Clamp(Decibels.Hundredths(t("gain"), 0) / 100.0, -24, 24),
            Vowel: Math.Clamp(Number(t("vowel")), 0, 4));
        FilterTwoValues values = new(
            Math.Clamp(Decibels.Hundredths(t("cutoff"), 100000), 2000, 2000000), spec.Resonance, spec.Drive, spec.GainDb, spec.Vowel,
            cutoffs, resonances, drives, gains, vowels,
            lfoOn ? lfoCycles * (timing?.BeatsPerBar ?? 4) / 4.0 : 0, lfoDepth, t("lfo_shape"), timing)
        { LfoDepths = lfoDepths };
        return new FilterTwoStream(spec, values, sampleRate, channels) { Floats = FloatsOf("filter", timing) };
    }

    private static readonly string[] FilterTwoRest = ["drive", "gain", "vowel"];

    /// <summary>Why a filter with a model has no twin, or null.</summary>
    private static string? FilterTwoReason(Func<string, string> t)
    {
        string type = t("type") is { Length: > 0 } written ? written : "lowpass", model = t("model");
        if (!FilterVersions.ModelTypes.TryGetValue(model, out IReadOnlyList<string>? types) || !types.Contains(type))
        {
            return $"has a model ({model}) that has no {type} filter: it plays from its take.";
        }

        // the build reads a fade or a control on these three as no curve at all
        string? odd = FilterTwoRest.FirstOrDefault(n => Automation.Is(t(n)) && (Fades.Is(t(n)) || ControlBinding.Is(t(n).Trim())));
        return odd is null ? null : $"has a fade or a control on its {odd}, which a filter with a model does not follow: it plays from its take.";
    }

    /// <summary>
    /// How long a filter with a model rings, in frames: a comb by its echoes, the others by the peak at the lowest cutoff they can have. At most two seconds: near full
    /// resonance a filter sounds by itself for ever.
    /// </summary>
    private static int FilterTwoMemory(Func<string, string> t, int sampleRate)
    {
        double hz = Automation.Is(t("cutoff")) ? 20 : Math.Clamp(Decibels.Hundredths(t("cutoff"), 100000), 2000, 2000000) / 100.0;
        double resonance = Automation.Is(t("resonance")) ? 1 : Math.Clamp(Decibels.Hundredths(t("resonance"), 0), 0, 10000) / 10000.0;
        double seconds = t("type") is "comb+" or "comb-"
            ? (resonance <= 0 ? 1 : EngineMath.Log(0.001) / EngineMath.Log(0.98 * resonance)) / Math.Max(10, hz)
            : 6.9 / (Math.PI * hz * 2 * (1 - (0.99 * resonance)));
        return (int)(Math.Clamp(seconds, 0.05, 2) * sampleRate);
    }

    /// <summary>The values of a filter 2.0 that can change while it plays; a curve goes before the fixed value.</summary>
    private sealed record FilterTwoValues(
        int CutoffCenti, double Resonance, double Drive, double GainDb, double Vowel,
        LiveCurve? Cutoffs, LiveCurve? Resonances, LiveCurve? Drives, LiveCurve? Gains, LiveCurve? Vowels,
        double LfoCycles, double LfoDepth, string LfoShape, StreamTiming? Timing)
    {
        /// <summary>Gets the depth of the wobble along its curve (hundredths of an octave), or null for a fixed one.</summary>
        public LiveCurve? LfoDepths { get; init; }

        public double DepthAt(long song) => LfoDepths is null ? LfoDepth : LfoDepths.At(song) / 100.0;
    }

    /// <summary>The filter 2.0: one <see cref="Voice.Filters"/> per channel. A turned knob moves over <see cref="Ramp.Frames"/> frames and the memories stay.</summary>
    private sealed class FilterTwoStream(Voice.FilterSpec spec, FilterTwoValues values, int rate, int channels)
        : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IInputGatedFloat
    {
        private readonly Voice.FilterSpec spec = spec;
        private readonly int rate = rate;
        private readonly int channels = channels;
        private readonly Voice.Filters[] filters = [.. Enumerable.Range(0, channels).Select(_ => new Voice.Filters(spec, rate))];
        private FilterTwoValues values = values;
        private double cutoffFrom, resonanceFrom, driveFrom, gainFrom, vowelFrom;   // where a turned knob comes from
        private int glide;                  // the frames that are left of it
        private long take;
        private long setBlock = -1;         // the block of FilterCurveBlock samples whose drive, gain and vowel the filters have
        private bool settled;               // whether they have the fixed ones

        public string BlockType => "filter";

        public bool Exact => true;

        public int LatencyFrames => 0;

        /// <summary>Gets a value indicating whether a 16-bit input gives floats too (ample 4).</summary>
        public bool Floats { get; init; }

        // the build gives a float take for a float input in every version (FilterTwo)
        public bool GivesFloat => true;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => inputFloat || (Floats && !InputGated);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                (double cutoff, double resonance) = Next();
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double y = filters[ch].Process(interleaved[i] / 32768.0, cutoff, resonance);
                    interleaved[i] = FixedAudio.Clip((int)Math.Clamp(Math.Round(y * 32768), int.MinValue, int.MaxValue));
                }
            }
        }

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame >= 0) take = takeFrame;
            for (int f = 0; f < frames; f++)
            {
                (double cutoff, double resonance) = Next();
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    interleaved[i] = (float)filters[ch].Process(interleaved[i], cutoff, resonance);
                }
            }
        }

        // the cutoff (Hz) and the resonance of the next frame; sets the drive, the gain and the vowel where they change
        private (double Cutoff, double Resonance) Next()
        {
            FilterTwoValues v = values;
            long frame = take++, song = SongOf(frame);
            double way = glide == 0 ? 1 : (Ramp.Frames - --glide) / (double)Ramp.Frames;
            int centi = v.Cutoffs?.At(song) ?? (way == 1 ? v.CutoffCenti : (int)Between(cutoffFrom, v.CutoffCenti, way));
            if (v.LfoCycles > 0) centi = AudioEffects.Swung(centi, EngineMath.Pow(2, v.DepthAt(song) * WobbleWave(v.LfoShape, CyclesOf(v, song) % 1.0)));
            SetRest(v, frame, way);
            return (centi / 100.0, v.Resonances is { } curve ? curve.At(song) / 100.0 : Between(resonanceFrom, v.Resonance, way));
        }

        // drive, gain and vowel: a curve is read every FilterCurveBlock samples of the take, as the build; a turned one every frame until it is there
        private void SetRest(FilterTwoValues v, long frame, double way)
        {
            bool curved = v.Drives is not null || v.Gains is not null || v.Vowels is not null;
            long block = frame / AudioEffects.FilterCurveBlock;
            if (way == 1 && settled && (!curved || block == setBlock)) return;
            long song = SongOf(block * AudioEffects.FilterCurveBlock);
            double drive = v.Drives is { } d ? d.At(song) / 100.0 : Between(driveFrom, v.Drive, way);
            double gain = v.Gains is { } g ? g.At(song) / 100.0 : Between(gainFrom, v.GainDb, way);
            double vowel = v.Vowels is { } w ? w.At(song) / 100.0 : Between(vowelFrom, v.Vowel, way);
            foreach (Voice.Filters filter in filters) filter.Set(drive, gain, vowel);
            (setBlock, settled) = (block, way == 1);
        }

        private static double Between(double from, double to, double way) => way == 1 ? to : from + ((to - from) * way);

        // where a glide to a new value begins: what is heard now; after a curve it begins at the new value
        private static double Heard(LiveCurve? curve, double from, double was, double now, double way) => curve is null ? Between(from, was, way) : now;

        private long SongOf(long frame) => values.Timing?.SongSample(frame) ?? frame;

        private static double CyclesOf(FilterTwoValues v, long song) => v.Timing!.Span is { } span
            ? span.Clock.QuartersAt(song) / v.Timing.BeatsPerBar * v.LfoCycles
            : song / (double)v.Timing.SamplesPerBar * v.LfoCycles;

        // the model, the type and the slope are the shape of the filter; everything else moves on the same memories
        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not FilterTwoStream o || o.channels != channels || o.rate != rate || o.Floats != Floats
                || (o.spec.Model, o.spec.Type, o.spec.Slope) != (spec.Model, spec.Type, spec.Slope))
            {
                return false;
            }

            FilterTwoValues was = values, now = o.values;
            if ((was.CutoffCenti, was.Resonance, was.Drive, was.GainDb, was.Vowel) != (now.CutoffCenti, now.Resonance, now.Drive, now.GainDb, now.Vowel))
            {
                double way = (Ramp.Frames - glide) / (double)Ramp.Frames;
                cutoffFrom = Heard(was.Cutoffs, cutoffFrom, was.CutoffCenti, now.CutoffCenti, way);
                resonanceFrom = Heard(was.Resonances, resonanceFrom, was.Resonance, now.Resonance, way);
                driveFrom = Heard(was.Drives, driveFrom, was.Drive, now.Drive, way);
                gainFrom = Heard(was.Gains, gainFrom, was.GainDb, now.GainDb, way);
                vowelFrom = Heard(was.Vowels, vowelFrom, was.Vowel, now.Vowel, way);
                glide = Ramp.Frames;
            }

            values = now;
            settled = false;
            return true;
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state)
        {
            StateIo.Restore(state, Walk);
            settled = false;   // the drive, the gain and the vowel are given to the filters again
        }

        // Changes while it plays: the position, the memories of the filters and a glide under way with its two ends.
        private void Walk(StateIo io)
        {
            io.Io(ref take);
            foreach (Voice.Filters filter in filters)
            {
                double[] memory = new double[filter.StateLength];
                if (!io.Loading) filter.SaveState(memory);
                io.Io(memory);
                if (io.Loading) filter.RestoreState(memory);
            }

            io.Io(ref cutoffFrom); io.Io(ref resonanceFrom); io.Io(ref driveFrom); io.Io(ref gainFrom); io.Io(ref vowelFrom); io.Io(ref glide);
            (int cutoff, double resonance, double drive, double gain, double vowel) = (values.CutoffCenti, values.Resonance, values.Drive, values.GainDb, values.Vowel);
            io.Io(ref cutoff); io.Io(ref resonance); io.Io(ref drive); io.Io(ref gain); io.Io(ref vowel);
            if (io.Loading) values = values with { CutoffCenti = cutoff, Resonance = resonance, Drive = drive, GainDb = gain, Vowel = vowel };
        }

        public void Reset()
        {
            take = 0;
            glide = 0;
            settled = false;
            foreach (Voice.Filters filter in filters) filter.RestoreState(new double[filter.StateLength]);
        }
    }

    // the wobble of a filter at a place in its cycle (0..1): 0 is the written cutoff, 1 the top of the swing
    private static double WobbleWave(string shape, double cycle) => shape switch
    {
        "triangle" => cycle < 0.5 ? cycle * 2 : 2 - (cycle * 2),
        "saw" => cycle,
        "square" => cycle < 0.5 ? 0 : 1,
        _ => 0.5 - (0.5 * EngineMath.Cos(2 * Math.PI * cycle)),
    };
}
