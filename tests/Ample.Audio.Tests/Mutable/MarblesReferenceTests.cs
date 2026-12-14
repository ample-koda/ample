using System.Text.Json;
using Ample.Audio.Mutable.Marbles;

namespace Ample.Audio.Tests.Mutable;

/// <summary>
/// The step-clock port of Marbles against the original C++ run sample by sample (spec-tests/marbles/reference.json, made by
/// tools/dsp-fixtures/marbles-reference.cc; web/lib/test/marbles-core.test.mjs reads it too): every value of X1, X2 and X3 bit for bit, at the same
/// step and the same part of the step, for each t model; the length of each step within 0.04 % of the module's (measured at most 0.027 %: the module counts whole samples).
/// </summary>
public sealed class MarblesReferenceTests
{
    private static readonly JsonElement Fixture = Load();

    public static TheoryData<int> Cases()
    {
        TheoryData<int> data = [];
        for (int i = 0; i < Fixture.GetProperty("cases").GetArrayLength(); i++) data.Add(i);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_port_gives_the_values_and_the_pulses_of_the_original(int index)
    {
        JsonElement c = Fixture.GetProperty("cases")[index];
        int ticks = c.GetProperty("ticks").GetInt32();
        float knob = F(c, "dejaVu");
        string on = c.GetProperty("dejaVuOn").GetString()!;
        float dejaVu = MarblesGenerator.DejaVuOfKnob(knob);
        MarblesSettings settings = new(
            (MarblesModel)Array.IndexOf(Ample.Audio.Engine.MarblesNotes.Models, c.GetProperty("model").GetString()),
            F(c, "tBias"), F(c, "jitter"), on == "x" ? 0.0f : dejaVu, on == "t" ? 0.0f : dejaVu, c.GetProperty("length").GetInt32(),
            F(c, "spread"), F(c, "xBias"), F(c, "steps"), MarblesScale.Of(c.GetProperty("scale").GetString()!),
            Enum.Parse<MarblesRange>(c.GetProperty("range").GetString()!, ignoreCase: true));
        uint[] seeds = [.. c.GetProperty("seeds").EnumerateArray().Select(e => e.GetUInt32())];
        List<float> durations = [];
        List<MarblesEvent> port = MarblesGenerator.Run(settings, seeds[0], seeds[1], seeds[2], seeds[3], ticks + 20, [true, true, true], durations);

        // the module's ramps are floats summed sample by sample, so a pulse of a divider can sit a few samples off the exact ratio (at most
        // 0.0033 of a step in these cases): places are compared within 0.005 of a step, every value bit for bit
        int last = ticks - 4;
        for (int channel = 0; channel < 3; channel++)
        {
            List<JsonElement> expected = [.. c.GetProperty("events").EnumerateArray()
                .Where(e => e[0].GetInt32() == channel && At(e) >= -0.005 && At(e) < last)];
            List<MarblesEvent> mine = [.. port.Where(e => e.Channel == channel)];
            Assert.True(expected.Count > 0, $"case {index} channel {channel}: the original gave no pulses");
            Assert.True(mine.Count >= expected.Count, $"case {index} channel {channel}: {mine.Count} pulses, the original {expected.Count}");
            if (mine.Count > expected.Count) Assert.True(mine[expected.Count].Step + mine[expected.Count].Fraction >= last - 0.005);
            for (int i = 0; i < expected.Count; i++)
            {
                JsonElement e = expected[i];
                MarblesEvent a = mine[i];
                string where = $"case {index} channel {channel} pulse {i}";
                Assert.True(Math.Abs(a.Step + a.Fraction - At(e)) < 0.005, $"{where}: at {a.Step} + {a.Fraction}, the original {e[1]} + {e[2]}");
                Assert.True(e[3].GetSingle() == a.Voltage, $"{where}: X {a.Voltage:R}, the original {e[3]}");
                Assert.True(e[4].GetSingle() == a.Quantized, $"{where}: quantized {a.Quantized:R}, the original {e[4]}");
            }
        }

        JsonElement samples = c.GetProperty("stepSamples");
        for (int k = 0; k < Math.Min(samples.GetArrayLength(), durations.Count) - 1; k++)
        {
            double original = samples[k].GetInt32() / 16000.0;
            Assert.True(Math.Abs(durations[k] - original) <= 0.0004 * original, $"case {index} step {k - 1}: {durations[k]}, the original {original}");
        }
    }

    [Fact]
    public void The_dead_band_of_the_deja_vu_knob_locks_the_loop_in_the_middle()
    {
        Assert.Equal(0.5f, MarblesGenerator.DejaVuOfKnob(0.5f));
        Assert.Equal(0.5f, MarblesGenerator.DejaVuOfKnob(0.52f));
        Assert.Equal(0.0f, MarblesGenerator.DejaVuOfKnob(0.0f));
        Assert.True(MarblesGenerator.DejaVuOfKnob(1.0f) >= 0.99f);
    }

    [Fact]
    public void A_sequence_with_the_loop_locked_repeats_its_length()
    {
        MarblesSequence sequence = new(new MarblesRandomStream(5));
        sequence.SetLength(4);
        sequence.SetDejaVu(0.5f);
        sequence.Reset();
        float[] values = [.. Enumerable.Range(0, 12).Select(_ => sequence.NextValue())];
        for (int i = 4; i < 12; i++) Assert.Equal(values[i - 4], values[i]);
    }

    private static double At(JsonElement e) => e[1].GetInt32() + e[2].GetDouble();

    private static float F(JsonElement c, string name) => (float)c.GetProperty(name).GetDouble();

    private static JsonElement Load()
    {
        string? root = global::Ample.Testing.RepoRoot.FolderOrNull;
        string path = Path.Combine(root ?? throw new DirectoryNotFoundException("spec-tests"), "spec-tests", "marbles", "reference.json");
        return JsonDocument.Parse(File.ReadAllText(path, System.Text.Encoding.UTF8)).RootElement.Clone();
    }
}
