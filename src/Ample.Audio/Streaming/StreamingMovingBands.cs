using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    /// <summary>
    /// A value of a block as a live curve in hundredths, held to its range: what <see cref="CurveReader.PerSample"/> gives the build, asked one sample at a time.
    /// </summary>
    /// <param name="text">The text of the value.</param>
    /// <param name="timing">Where the take sits, or null.</param>
    /// <param name="min">The lowest value.</param>
    /// <param name="max">The highest value.</param>
    /// <param name="curve">The curve, or null for a fixed value: also for a fade or a control, which the build does not follow here.</param>
    /// <returns>False when the value moves in a way that is not read live (a text the build refuses, no place in the song).</returns>
    internal static bool Following(string text, StreamTiming? timing, double min, double max, out LiveCurve? curve)
    {
        curve = null;
        string t = text.Trim().Trim('"').Trim();
        if (Still(t)) return true;
        curve = LiveCurve.Of(t, timing, v => (int)Math.Round(Math.Clamp(v, min * 100, max * 100)), fades: false, scale: 100);
        return curve is not null;
    }

    // whether the build's CurveReader reads one fixed value: a number, and also a fade or a control, for which the block takes its number reader (its standard value)
    internal static bool Still(string text) => !Automation.Is(text) || Fades.Is(text) || ControlBinding.Is(text);

    /// <summary>
    /// The curves of the bands of a peq or an eq. The readers of the build ask for a value per sample; live they get a stand-in for each curve, and
    /// <see cref="Live"/> puts the live curve in its place.
    /// </summary>
    private sealed class BandCurves(StreamTiming? timing)
    {
        private readonly Dictionary<double[], LiveCurve> made = new(ReferenceEqualityComparer.Instance);

        /// <summary>Gets a value indicating whether a value moves in a way that is not read live.</summary>
        public bool Refused { get; private set; }

        public double[]? Read(string text, double min, double max)
        {
            if (!Following(text, timing, min, max, out LiveCurve? curve)) Refused = true;
            if (curve is null) return null;
            double[] standIn = [0];
            made[standIn] = curve;
            return standIn;
        }

        public PeqRenderer.BandTwo Live(PeqRenderer.BandTwo band) => band with { HzLive = At(band.HzCurve), GainLive = At(band.GainCurve), QLive = At(band.QCurve) };

        private Func<long, double>? At(double[]? standIn)
        {
            if (standIn is null) return null;
            LiveCurve curve = made[standIn];
            StreamTiming place = timing!;   // a curve is made only with a place in the song
            return frame => curve.At(place.SongSample(frame)) / 100.0;
        }
    }

    /// <summary>The bands of a peq 1.x of which at least one value moves (<c>PeqRenderer.RunCurvedD</c>), or null when a value cannot be read live.</summary>
    private static PeqTwoStream? MovingPeq(Func<string, string> text, int sampleRate, StreamTiming? timing)
    {
        BandCurves curves = new(timing);
        List<PeqRenderer.BandTwo> bands = [];
        for (int n = 1; n <= PeqRenderer.Bands; n++)
        {
            if (text($"band{n}_enabled") == "off") continue;
            double[]? hz = curves.Read(text($"band{n}_hz"), 20, 20000), gain = curves.Read(text($"band{n}_gain"), -24, 24), q = curves.Read(text($"band{n}_q"), 0.1, 18);
            string type = text($"band{n}_type");
            double still = Math.Clamp(ExtraEffect.NumberOf(text($"band{n}_gain"), 0), -24, 24);
            if (type is not ("notch" or "lowcut" or "highcut") && gain is null && still == 0) continue;
            bands.Add(curves.Live(new PeqRenderer.BandTwo(
                type, 12, "stereo", "off", 0, 1, 0, 0, hz, Math.Clamp(ExtraEffect.NumberOf(text($"band{n}_hz"), 1000), 20, 20000), gain, still, q,
                Math.Clamp(ExtraEffect.NumberOf(text($"band{n}_q"), 1), 0.1, 18))));
        }

        if (curves.Refused) return null;
        return new PeqTwoStream("peq", () => new PeqRenderer.Live(bands, true, 0, sampleRate), true) { Floats = FloatsOf("peq", timing) };
    }

    /// <summary>
    /// A shift to an earlier place: the sound as it is, read that far ahead, so its frames come out at the place they are moved to. The first frames of the take
    /// have no place in it any more: silence, or they were heard at the end of the lap before.
    /// </summary>
    private sealed class EarlierStream(int frames) : IFloatStreamingEffect, IStatefulEffect
    {
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public string BlockType => "shift";

        public bool Exact => true;

        public int LatencyFrames => frames;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int count, long takeFrame) => interleaved[..Gone(interleaved.Length, count, takeFrame)].Clear();

        public void Process(Span<int> interleaved, int count, long takeFrame) => interleaved[..Gone(interleaved.Length, count, takeFrame)].Clear();

        public void Process(Span<int> interleaved, int count)
        {
        }

        // how many samples of a run come before the start of the take once they are moved
        private int Gone(int samples, int count, long takeFrame) =>
            takeFrame < 0 || takeFrame >= frames || count <= 0 ? 0 : (int)Math.Min(count, frames - takeFrame) * (samples / count);

        public long[] SaveState() => [];

        public void RestoreState(long[] state) => ArgumentNullException.ThrowIfNull(state);

        public void Reset()
        {
        }
    }
}
