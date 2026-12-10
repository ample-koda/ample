using System.Text.Json;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>The oscillators of the voice engine (plan instrument-depth ID02): the shared corpus that web/lib/test/voice-oscillators.test.mjs reads too.</summary>
public sealed class VoiceOscillatorTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "voice-oscillators", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/voice-oscillators/cases.json not found");
    }

    private static string S(JsonElement e, string name, string fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetString()! : fallback;

    private static double D(JsonElement e, string name, double fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetDouble() : fallback;

    private static OscillatorSpec Spec(JsonElement e)
    {
        UnisonSpec? unison = e.TryGetProperty("unison", out JsonElement u) && u.ValueKind == JsonValueKind.Object
            ? new((int)D(u, "voices", 1), D(u, "detune", 0), S(u, "curve", "linear"), D(u, "spread", 0), D(u, "blend", 100), D(u, "pitchSpread", 0), S(u, "phase", "random"))
            : null;
        return new(
            S(e, "wave", "saw"), D(e, "pulseWidth", 50), (int)D(e, "octave", 0), D(e, "semitones", 0), D(e, "cents", 0), D(e, "keyTracking", 100), D(e, "fixedHz", 0),
            D(e, "ratio", 1), D(e, "levelDb", 0), D(e, "pan", 0), e.TryGetProperty("invert", out JsonElement inv) && inv.GetBoolean(), D(e, "phase", 0), S(e, "phaseMode", "reset"),
            (int)D(e, "syncTo", -1), (int)D(e, "ringWith", -1), D(e, "ringMix", 100), (int)D(e, "amWith", -1), D(e, "amDepth", 100), S(e, "quality", "normal"), S(e, "table", "basic"),
            D(e, "tablePosition", 0), (int)D(e, "rootNote", 60), unison);
    }

    [Fact]
    public void Every_oscillator_case_of_the_corpus_renders_the_same_samples()
    {
        using JsonDocument doc = Read();
        JsonElement root = doc.RootElement;
        int frames = root.GetProperty("frames").GetInt32(), rate = root.GetProperty("rate").GetInt32();
        double[] sample = [.. root.GetProperty("sample").EnumerateArray().Select(v => v.GetDouble())];
        foreach (JsonElement c in root.GetProperty("cases").EnumerateArray())
        {
            OscillatorSpec[] specs = [.. c.GetProperty("oscillators").EnumerateArray().Select(Spec)];
            Func<long, double> pitch = c.TryGetProperty("glide", out JsonElement g)
                ? f => g.GetProperty("from").GetDouble() + ((g.GetProperty("to").GetDouble() - g.GetProperty("from").GetDouble()) * f / frames)
                : _ => 69;
            ulong seed = root.GetProperty("seed").GetUInt64();
            Dictionary<int, SampleRecording> recordings = new() { [0] = new(sample, (int)D(c, "sampleRate", rate)) };   // a case may name the rate of the recording
            (double[] l, double[] r) = Oscillators.Render(specs, pitch, frames, rate, seed, c.GetProperty("startFrame").GetInt64(), null, recordings);
            double[] el = [.. c.GetProperty("left").EnumerateArray().Select(v => v.GetDouble())], er = [.. c.GetProperty("right").EnumerateArray().Select(v => v.GetDouble())];
            for (int i = 0; i < frames; i++)
            {
                Assert.True(Math.Abs(l[i] - el[i]) <= 1e-9 && Math.Abs(r[i] - er[i]) <= 1e-9, $"{c.GetProperty("id").GetString()} frame {i}: {l[i]} against {el[i]}");
            }
        }
    }

    [Fact]
    public void A_band_limited_saw_has_less_aliasing_than_the_draft_one()
    {
        // a high saw (about 3.5 kHz at 44.1 kHz): the energy of the difference between two cycles is the aliasing that a band-limited saw lowers
        static double Roughness(string quality)
        {
            (double[] l, _) = Oscillators.Render([new OscillatorSpec(Wave: "saw", Quality: quality)], _ => 105, 4410, 44100, 1);
            return l.Zip(l.Skip(1), (a, b) => (b - a) * (b - a)).Sum();
        }

        Assert.True(Roughness("normal") < Roughness("draft"));
        Assert.True(Roughness("high") < Roughness("draft"));
    }

    [Fact]
    public void A_wavetable_has_band_limited_levels_and_reads_a_project_wav()
    {
        Assert.Equal(3, Wavetable.LevelFor(440, 8000));     // 9 harmonics fit below 4 kHz: the level of 8
        Assert.Equal(10, Wavetable.LevelFor(20, 44100));
        Assert.Equal(0, Wavetable.LevelFor(15000, 44100));
        Wavetable saw = Wavetable.Named("basic");
        Assert.Equal(4, saw.Frames);
        double[] single = saw.Frame(0, 2);                  // the saw frame with one harmonic is a sine
        Assert.True(Math.Abs(single.Max() + single.Min()) < 1e-9 && Math.Abs(single[Oscillators.TableSize / 4] - single.Max()) < 1e-9);   // a sine: peak at a quarter
        double[] frames = [.. Enumerable.Range(0, 3 * Oscillators.TableSize).Select(i => Math.Sin(2 * Math.PI * i / Oscillators.TableSize))];
        Assert.Equal(3, Wavetable.FromSamples(frames).Frames);
        Assert.Equal(1, Wavetable.FromSamples([.. Enumerable.Range(0, 100).Select(i => i < 50 ? 1.0 : -1.0)]).Frames);   // one cycle of 100 samples
    }

    [Fact]
    public void A_high_note_from_a_wavetable_has_less_aliasing_than_the_full_table()
    {
        static double Roughness(string quality)
        {
            (double[] l, _) = Oscillators.Render([new OscillatorSpec(Wave: "wavetable", Table: "basic", TablePosition: 2.0 / 3, Quality: quality)], _ => 105, 4410, 44100, 1);
            return l.Zip(l.Skip(1), (a, b) => (b - a) * (b - a)).Sum();
        }

        Assert.True(Roughness("normal") < Roughness("draft"));
    }

    /// <summary>
    /// The aliasing of a wave, measured in its spectrum: the energy outside the harmonics of the note (more than 6 bins away), against all energy, in dB, with a
    /// Blackman-Harris window over 16384 frames (DC left out). A band-limited wave keeps it low; what folds back from above half the rate lands between harmonics.
    /// </summary>
    internal static double AliasDb(OscillatorSpec o, double note)
    {
        const int Rate = 44100, N = 16384;
        (double[] l, _) = Oscillators.Render([o with { PhaseMode = "reset" }], _ => note, N + 4096, Rate, 1);
        double[] re = new double[N], im = new double[N];
        for (int i = 0; i < N; i++)
        {
            double t = 2 * Math.PI * i / (N - 1);
            re[i] = l[4096 + i] * (0.35875 - (0.48829 * Math.Cos(t)) + (0.14128 * Math.Cos(2 * t)) - (0.01168 * Math.Cos(3 * t)));
        }

        Fft.Transform(re, im, false);
        double f0 = 440 * Math.Pow(2, (note - 69) / 12.0), bin = (double)Rate / N, total = 0, outside = 0;
        for (int k = 8; k < N / 2; k++)
        {
            double p = (re[k] * re[k]) + (im[k] * im[k]), h = Math.Round(k * bin / f0);
            total += p;
            if (h < 1 || Math.Abs((k * bin) - (h * f0)) > 6 * bin) outside += p;
        }

        return 10 * Math.Log10(outside / total);
    }

    [Theory]
    [InlineData("saw", 93.3)]
    [InlineData("saw", 105)]
    [InlineData("square", 105)]
    [InlineData("pulse", 105)]
    [InlineData("triangle", 105)]
    [InlineData("wavetable", 105)]
    [InlineData("wavetable", 93.3)]
    [InlineData("triangle", 93.3)]
    public void Band_limiting_lowers_the_aliasing_in_the_spectrum_and_oversampling_lowers_it_further(string wave, double note)
    {
        // measured 2026-12-01: high (4x oversampled) had more aliasing than normal (a box average as its decimation filter), and the triangle was not band-limited
        OscillatorSpec o = new(Wave: wave, PulseWidth: 20, Table: "basic", TablePosition: 2.0 / 3);
        double draft = AliasDb(o with { Quality = "draft" }, note), normal = AliasDb(o with { Quality = "normal" }, note), high = AliasDb(o with { Quality = "high" }, note);
        Assert.True(normal < draft - 10, $"{wave} at {note}: normal {normal:F1} dB against draft {draft:F1} dB");
        // measured after the decimation filter (2026-12-01): the polyBLEP waves drop from about -24..-52 dB (normal) to -70..-90 dB (high); the wavetable is
        // already band-limited per level (normal -89 dB) and stays under the stopband of the decimation filter (-81 dB at 93.3)
        if (wave == "wavetable") Assert.True(high < -75, $"{wave} at {note}: high {high:F1} dB");
        else Assert.True(high < normal - 30, $"{wave} at {note}: high {high:F1} dB against normal {normal:F1} dB");
    }
}
