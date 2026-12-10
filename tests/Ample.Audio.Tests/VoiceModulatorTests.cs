using System.Text.Json;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>The envelopes and LFOs of the voice engine (plan instrument-depth ID04): the shared corpus that web/lib/test/voice-modulators.test.mjs reads too.</summary>
public sealed class VoiceModulatorTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "voice-modulators", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/voice-modulators/cases.json not found");
    }

    private static string S(JsonElement e, string name, string fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetString()! : fallback;

    private static double D(JsonElement e, string name, double fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetDouble() : fallback;

    private static EnvelopePoint Point(JsonElement p) =>
        new(p.GetProperty("ms").GetDouble(), p.GetProperty("level").GetDouble(), S(p, "curve", "linear"), D(p, "tension", 0.5));

    private static MultiEnvelopeSpec Envelope(JsonElement e) => new(
        [.. e.GetProperty("points").EnumerateArray().Select(Point)], (int)D(e, "loopStart", -1), (int)D(e, "loopEnd", -1), (int)D(e, "sustainPoint", -1), (int)D(e, "loopCount", 0));

    private static LfoSpec Lfo(JsonElement e) => new(
        S(e, "shape", "sine"), D(e, "rateHz", 1), S(e, "sync", string.Empty), D(e, "width", 0.5), D(e, "phase", 0), D(e, "delayMs", 0), D(e, "fadeInMs", 0),
        S(e, "retrigger", "note"), S(e, "output", "bipolar"),
        e.TryGetProperty("points", out JsonElement points) ? [.. points.EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble()))] : null,
        (ulong)D(e, "seed", 0));

    [Fact]
    public void Every_envelope_lfo_synced_time_and_output_of_the_corpus_gives_the_same_value()
    {
        using JsonDocument doc = Read();
        JsonElement root = doc.RootElement;
        int rate = root.GetProperty("rate").GetInt32();
        long[] frames = [.. root.GetProperty("frames").EnumerateArray().Select(f => f.GetInt64())];
        foreach (JsonElement c in root.GetProperty("envelopes").EnumerateArray())
        {
            MultiEnvelopeSpec e = Envelope(c.GetProperty("env"));
            long gateOff = c.GetProperty("gateOff").GetInt64();
            double[] values = [.. c.GetProperty("values").EnumerateArray().Select(v => v.GetDouble())];
            for (int i = 0; i < frames.Length; i++)
            {
                double y = Modulators.Level(e, frames[i], gateOff, rate, D(c, "start", 0));
                Assert.True(Math.Abs(y - values[i]) <= 1e-9, $"{c.GetProperty("id").GetString()} {frames[i]}: {y} against {values[i]}");
            }
        }

        foreach (JsonElement c in root.GetProperty("lfos").EnumerateArray())
        {
            LfoSpec s = Lfo(c.GetProperty("spec"));
            double[] values = [.. c.GetProperty("values").EnumerateArray().Select(v => v.GetDouble())];
            for (int i = 0; i < frames.Length; i++)
            {
                double y = Modulators.Lfo(s, frames[i], frames[i] + 12345, rate, 128, 3);
                Assert.True(Math.Abs(y - values[i]) <= 1e-9, $"{c.GetProperty("spec")} {frames[i]}: {y} against {values[i]}");
            }
        }

        foreach (JsonElement s in root.GetProperty("synced").EnumerateArray())
        {
            Assert.Equal(s.GetProperty("seconds").GetDouble(), Modulators.SyncedSeconds(s.GetProperty("text").GetString()!, 128, 3), 9);
        }

        foreach (JsonElement o in root.GetProperty("outputs").EnumerateArray())
        {
            double value = Modulators.Output(o.GetProperty("level").GetDouble(), o.GetProperty("bipolar").GetBoolean(), o.GetProperty("invert").GetBoolean());
            Assert.Equal(o.GetProperty("value").GetDouble(), value, 12);
        }
    }

    [Theory]
    [InlineData("1/128")]
    [InlineData("33/1")]
    [InlineData("0 bars")]
    [InlineData("33 bars")]
    [InlineData("fast")]
    [InlineData("1/0")]
    public void A_synced_time_outside_1_64_to_32_bars_is_refused(string text) => Assert.Throws<ArgumentException>(() => Modulators.SyncedSeconds(text, 120));

    [Fact]
    public void An_envelope_over_32_points_is_refused() =>
        Assert.Throws<ArgumentException>(() => Modulators.Level(new MultiEnvelopeSpec([.. Enumerable.Repeat(new EnvelopePoint(1, 1), 33)]), 0, 1, 1000));

    [Theory]
    [InlineData("smooth-random")]
    [InlineData("sample-hold")]
    [InlineData("saw-up")]
    [InlineData("triangle")]
    public void A_one_shot_holds_the_end_of_its_cycle_and_never_starts_a_second_one(string shape)
    {
        LfoSpec s = new(shape, 1, Output: "one-shot", Seed: 3);
        double[] after = [.. new long[] { 1000, 1001, 1500, 44100, 10_000_000 }.Select(f => Modulators.Lfo(s, f, 0, 1000))];
        Assert.All(after, v => Assert.Equal(after[0], v, 12));
        Assert.Equal(after[0], Modulators.Lfo(s, 999, 0, 1000), 1);
    }

    [Fact]
    public void A_random_lfo_draws_from_the_seed_and_another_seed_gives_another_line()
    {
        LfoSpec a = new("sample-hold", 8, Seed: 1), b = a with { Seed = 2 };
        double[] one = [.. Enumerable.Range(0, 20).Select(i => Modulators.Lfo(a, i * 125, 0, 1000))];
        Assert.True(one.SequenceEqual(Enumerable.Range(0, 20).Select(i => Modulators.Lfo(a, i * 125, 0, 1000))));
        Assert.False(one.SequenceEqual(Enumerable.Range(0, 20).Select(i => Modulators.Lfo(b, i * 125, 0, 1000))));
        Assert.All(one, v => Assert.InRange(v, -1, 1));
    }
}
