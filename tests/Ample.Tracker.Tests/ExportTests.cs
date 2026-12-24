using System.Text.Json;
using Ample.Testing;

namespace Ample.Tracker.Tests;

/// <summary>The files that AMPLE writes, held to what libopenmpt makes of them (spec-tests/tracker/exports.json). A reader and a writer that
/// share a mistake agree with each other, and not with these numbers. tracker-exports.mjs does the same in JavaScript.</summary>
public sealed class ExportTests
{
    private const int Rate = 48000;
    private static readonly TrackerFormat[] Formats = [TrackerFormat.Mod, TrackerFormat.S3m, TrackerFormat.Xm, TrackerFormat.It, TrackerFormat.Mptm];
    private static readonly string Demos = Path.Combine(RepoRoot.Folder, "demo-projects");

    /// <summary>The demo with a sample of 176400 Hz, the tune of every format, and the full songs.</summary>
    public static TheoryData<string> Sources => new(["signal-lamp", "tune.mod", "tune.s3m", "tune.xm", "tune.it", "tune.mptm", .. Songs.Names]);

    [Theory]
    [MemberData(nameof(Sources))]
    [Trait("Matrix", "KF-22")]
    [Trait("Speed", "Slow")]
    public void The_files_of_a_song_sound_here_as_in_libopenmpt(string name)
    {
        JsonElement stored = Corpus.Json("exports.json");
        TrackerModule module = Source(name);
        foreach (TrackerFormat format in Formats)
        {
            JsonElement one = stored.List("files").FirstOrDefault(f => f.Str("name") == name && f.Str("format") == format.ToString());
            byte[]? file = Written(module, format);
            string where = $"{name} as {format}";
            Assert.True(file is null == (one.ValueKind == JsonValueKind.Undefined), where);
            if (file is null) continue;
            double[][] wanted = [.. one.List("halves").Select(Pair)];
            double[] apart = Pair(one.GetProperty("apart"));
            List<double[]> own = Measure(Sound(file, format));
            Assert.True(own.Count <= wanted.Length && own.Count >= wanted.Length - 1, $"{where}: {own.Count} halves of a second, not {wanted.Length}");
            for (int i = 0; i < own.Count; i++)
            {
                if (Math.Max(own[i][0], wanted[i][0]) < -50) continue;
                double level = Math.Abs(own[i][0] - wanted[i][0]), cents = own[i][1] == 0 || wanted[i][1] == 0 ? 9999 : Math.Abs(1200 * Math.Log2(own[i][1] / wanted[i][1]));
                Assert.True(level <= apart[0] && cents <= apart[1], $"{where}, half second {i}: {level:F2} dB and {cents:F1} cents apart");
            }
        }
    }

    [Fact]
    [Trait("Matrix", "KF-22")]
    public void No_sample_in_an_S3M_has_a_rate_over_16_bits()
    {
        TrackerModule song = Source("signal-lamp");
        foreach (int rate in new[] { 65535, 65536, 65537, 131071, 131072, 176400, 16_777_215 })
        {
            TrackerModule high = song with { Samples = [.. song.Samples.Select(s => s with { C5Rate = rate })] };
            byte[] file = Assert.IsType<byte[]>(Written(high, TrackerFormat.S3m));
            int heads = 0x60 + BitConverter.ToUInt16(file, 0x20), count = BitConverter.ToUInt16(file, 0x22);
            Assert.Equal(8, count);
            for (int i = 0; i < count; i++)
            {
                uint written = BitConverter.ToUInt32(file, BitConverter.ToUInt16(file, heads + i * 2) * 16 + 0x20);
                Assert.InRange(written, 32768u, 65535u);
            }
        }
    }

    private static double[] Pair(JsonElement list) => [.. list.EnumerateArray().Select(x => x.GetDouble())];

    private static TrackerModule Source(string name)
    {
        if (Songs.Names.Contains(name)) return Songs.Module(name);
        if (name != "signal-lamp") return Back(File.ReadAllBytes(Path.Combine(Demos, "tracker-five-formats", "trackers", name)));
        string folder = Path.Combine(Demos, "tracker-signal-lamp", "trackers");
        TrackerParse read = TrackerText.Parse(File.ReadAllText(Path.Combine(folder, "signal-lamp.ampletracker")),
            path => new TrackerSampleBytes(File.ReadAllBytes(Path.Combine(folder, path)), ""), TrackerLimits.Default, CancellationToken.None);
        return Assert.IsType<TrackerModule>(read.Module);
    }

    private static TrackerModule Back(byte[] file) =>
        Assert.IsType<TrackerModule>(TrackerFormats.Read(file, TrackerLimits.Default, CancellationToken.None).Module);

    private static byte[]? Written(TrackerModule module, TrackerFormat format)
    {
        TrackerWriteOptions options = new(format);
        TrackerWritePlan plan = TrackerFormats.PlanWrite(module, options, CancellationToken.None);
        return plan.Refusals.Count > 0 ? null : TrackerFormats.Write(module, options, plan.PlanId, CancellationToken.None);
    }

    // Nothing between the points of a sample, and the glides of each program: OpenMPT spreads a change of a volume over the whole tick whatever its setting is, and we do
    // so with our own ones only. A MOD has none. The ticks are those of OpenMPT, or the two drift apart (TA-05).
    private static float[] Sound(byte[] file, TrackerFormat format) => Songs.Whole(Songs.Plan(Back(file), new TrackerPlayOptions
    {
        SampleRate = Rate,
        Tail = TrackerTail.Cut,
        Interpolation = TrackerInterpolation.None,
        Ramping = format == TrackerFormat.Mod ? TrackerRamping.Off : TrackerRamping.Song,
        Ticks = TrackerTicks.OpenMpt,
    }));

    // How fast a signal goes up and down: the frequency of a sine whose steps are as large against its level.
    private static double Speed(double steps, double power) => power < 1e-12 ? 0 : Rate / Math.PI * Math.Asin(Math.Min(1, Math.Sqrt(steps / power) / 2));

    // For each half second: the level in dB, and the pitch in Hz of what is left of the mix under about 230 Hz.
    private static List<double[]> Measure(float[] sound)
    {
        List<double[]> all = [];
        const int count = Rate / 2;
        const double keep = 0.03;
        for (int at = 0; at + count <= sound.Length / 2; at += count)
        {
            double power = 0, low = 0, steps = 0, once = 0, twice = 0, before = 0;
            for (int i = at; i < at + count; i++)
            {
                double x = ((double)sound[i * 2] + sound[i * 2 + 1]) / 2;
                once += (x - once) * keep;
                twice += (once - twice) * keep;
                if (i > at) steps += (twice - before) * (twice - before);
                power += x * x;
                low += twice * twice;
                before = twice;
            }

            all.Add([10 * Math.Log10(power / count + 1e-12), Speed(steps, low)]);
        }

        return all;
    }
}
