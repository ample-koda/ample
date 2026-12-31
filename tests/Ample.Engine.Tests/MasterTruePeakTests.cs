using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary><c>true-peak on</c> of the master: its ceiling holds the peaks between the samples in the build, live and in the export, and without it nothing changes.</summary>
[Trait("Category", "Engine")]
public sealed class MasterTruePeakTests
{
    private const int Rate = LiveTwinRig.Rate, Bar = 88200;

    private static BlockNode Master(string lines) =>
        Parser.Parse("composition \"x\" { ample 4  tempo 120  master-seed 7 }\n\nmaster out {\n  tail off\n" + lines + "}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "out");

    private static LiveTwinRig.Place At(int version) => new(version, version >= 3, Bar, 1);

    // three sounds whose peaks lie between the samples: a sine at a quarter of the rate, one with another at a third of the rate, and bright hits that die out
    private static LiveTwinRig.Sound Sound(string name)
    {
        float[] x = new float[Bar], y = new float[Bar];
        uint state = 7;
        for (int i = 0; i < Bar; i++)
        {
            double v;
            if (name == "quarter")
            {
                v = 0.95 * Math.Sin((Math.PI / 2 * i) + (Math.PI / 4));
            }
            else if (name == "thirds")
            {
                v = 0.55 * (Math.Sin((Math.PI / 2 * i) + (Math.PI / 4)) + Math.Sin((2 * Math.PI / 3 * i) + (Math.PI / 3)));
            }
            else
            {
                state = (state * 1664525u) + 1013904223u;
                double noise = ((state >> 16) / 32768.0) - 1;
                v = Math.Clamp(1.6 * Math.Exp(-(i % 11025) / 900.0) * ((0.5 * noise) + (0.5 * Math.Sin(2 * Math.PI * 7300 * i / Rate))), -0.999, 0.999);
            }

            x[i] = MathF.Round((float)v * 32768f) / 32768f;   // whole steps, so a 16-bit take holds the same sound
            y[i] = x[Math.Max(0, i - 3)];
        }

        return new LiveTwinRig.Sound(x, y);
    }

    public static TheoryData<string, int> Cases
    {
        get
        {
            TheoryData<string, int> cases = [];
            foreach (string sound in new[] { "quarter", "thirds", "hits" })
            {
                foreach (int version in new[] { 1, 2, 3, 4 }) cases.Add(sound, version);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_true_peak_stays_under_the_ceiling(string name, int version)
    {
        LiveTwinRig.Sound sound = Sound(name);
        (float[] offLeft, float[] offRight) = await LiveTwinRig.BuildAsync(Master("  limiter -2 dB\n"), At(version), sound);
        (float[] onLeft, float[] onRight) = await LiveTwinRig.BuildAsync(Master("  limiter -2 dB\n  true-peak on\n"), At(version), sound);
        Assert.True(Loudness.TruePeakDb([offLeft, offRight]) > -1.5, "the sound has no peak between its samples: it proves nothing");
        Assert.InRange(Loudness.TruePeakDb([onLeft, onRight]), -3, -2 + MasterTruePeak.ToleranceDb);   // the meter of the report (BS.1770)
        double[] fine = TruePeak.Levels([.. onLeft.Select(v => (double)v)], 8, 64);                     // a much finer one still finds a little more in noise
        Assert.InRange(20 * Math.Log10(fine.Max()), -3, -2 + 0.35);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Off_or_not_written_gives_the_same_bytes(string name, int version)
    {
        LiveTwinRig.Sound sound = Sound(name);
        (float[] plain, _) = await LiveTwinRig.BuildAsync(Master("  limiter -2 dB\n"), At(version), sound);
        (float[] off, _) = await LiveTwinRig.BuildAsync(Master("  limiter -2 dB\n  true-peak off\n"), At(version), sound);
        Assert.Equal(plain, off);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_live_master_gives_the_build_a_filter_later(string name, int version)
    {
        LiveTwinRig.Sound sound = Sound(name);
        BlockNode block = Master("  limiter -2 dB\n  true-peak on\n");
        (float[] left, float[] right) = await LiveTwinRig.BuildAsync(block, At(version), sound);
        IStreamingEffect twin = LiveTwinRig.Twin(block, At(version), sound)!;
        Assert.Equal(FloatMaster.LookFrames(Rate) + 16, twin.LatencyFrames);
        int total = Bar + twin.LatencyFrames;
        float[] liveLeft = new float[total], liveRight = new float[total];
        LiveTwinRig.Play(twin, At(version).Floats, sound, 0, total, [441, 1, 777, 64], liveLeft, liveRight);
        Assert.All(liveLeft[..twin.LatencyFrames], v => Assert.Equal(0, v));
        Assert.Null(LiveTwinRig.Differs((left, right), liveLeft, liveRight, 0, twin.LatencyFrames));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void A_live_master_goes_on_from_a_saved_state_and_starts_afresh_after_a_reset(int version)
    {
        LiveTwinRig.Sound sound = Sound("hits");
        BlockNode block = Master("  limiter -2 dB\n  true-peak on\n");
        const int middle = 23457;
        float[] whole = new float[Bar], again = new float[Bar], other = new float[Bar];
        IStreamingEffect first = LiveTwinRig.Twin(block, At(version), sound)!, second = LiveTwinRig.Twin(block, At(version), sound)!;
        LiveTwinRig.Play(first, At(version).Floats, sound, 0, middle, [333], whole, other);
        long[] state = ((IStatefulEffect)first).SaveState();
        LiveTwinRig.Play(first, At(version).Floats, sound, middle, Bar, [333], whole, other);
        ((IStatefulEffect)second).RestoreState(state);
        LiveTwinRig.Play(second, At(version).Floats, sound, middle, Bar, [500], again, other);
        Assert.Equal(whole[middle..], again[middle..]);
        first.Reset();
        LiveTwinRig.Play(first, At(version).Floats, sound, 0, Bar, [333], again, other);
        Assert.Equal(whole, again);
    }

    [Fact]
    public void A_master_with_and_one_without_it_do_not_take_each_others_values()
    {
        LiveTwinRig.Sound sound = Sound("hits");
        IRetunableEffect on = (IRetunableEffect)LiveTwinRig.Twin(Master("  true-peak on\n"), At(4), sound)!;
        Assert.False(on.TryRetune(LiveTwinRig.Twin(Master(string.Empty), At(4), sound)!));
        Assert.True(on.TryRetune(LiveTwinRig.Twin(Master("  limiter -4 dB\n  true-peak on\n"), At(4), sound)!));
    }

    [Fact]
    public void The_export_of_the_float_mix_holds_it_too()
    {
        LiveTwinRig.Sound sound = Sound("hits");
        byte[] mix = FloatTake.Encode(sound.Left, sound.Right, Rate);
        double Peak(bool limiter, bool truePeak)
        {
            (float[] l, float[] r, _, _) = FloatTake.Decode(FloatExport.Render(mix, -200, limiter, ExportDepth.FloatingPoint32, false, 0, 0, truePeak));
            return Loudness.TruePeakDb([l, r]);
        }

        Assert.True(Peak(true, false) > -1.5);
        Assert.InRange(Peak(true, true), -3, -2 + MasterTruePeak.ToleranceDb);
        Assert.Equal(Peak(false, false), Peak(false, true));   // without the limiter there is no ceiling to hold
        Assert.Equal(FloatMaster.RenderFloat(mix, -200, true), FloatExport.Render(mix, -200, true, ExportDepth.FloatingPoint32, false, 0, 0, true));
    }

    // one detector: frame by frame it gives the levels of the whole sound (whose last frame looks into the silence only here)
    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void The_detector_that_goes_frame_by_frame_reads_what_the_whole_one_reads(int taps)
    {
        double[] x = [.. Sound("hits").Left.Take(3000).Select(v => (double)v)];
        double[] whole = TruePeak.Levels(x, 4, taps);
        TruePeak.Follower follower = new(1, 4, taps);
        for (int i = 0; i < x.Length + follower.Late; i++)
        {
            follower.Take(0, i < x.Length ? x[i] : 0);
            double level = follower.Next();
            if (i - follower.Late is >= 0 and var at && at < x.Length - 1) Assert.Equal(whole[at], level);
        }
    }

    // the same sum in web/lib/test/true-peak-master.test.mjs: the browser twin gives these samples
    [Fact]
    public void The_master_of_the_shared_case_gives_the_samples_of_the_browser_twin()
    {
        static float[] Shared(int frames, double amplitude, long step) => [.. Enumerable.Range(0, frames).Select(i => (float)(((i * step % 20001) - 10000) / 10000.0 * amplitude))];
        float[][] y = FloatMaster.Limit(-150, Rate, true, Shared(9000, 1.7, 7919), Shared(9000, 1.1, 104729));
        byte[] bytes = [.. y.SelectMany(c => c).SelectMany(BitConverter.GetBytes)];
        Assert.Equal("d54a90025b14982f7d7df66d720cf57e7e4579e72f5468e302f11ea2eb4fdacb", Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    // Pulse makes a part of the song from its middle: it takes the longer look ahead into account and starts early enough
    [Theory]
    [InlineData(2, "on")]
    [InlineData(4, "on")]
    [InlineData(4, "off")]
    public async Task Pulse_plays_a_part_of_the_song_as_the_build_does(int version, string truePeak)
    {
        string song = $"composition \"x\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip chords at 1 for 4 {{\n  chords Am F C G\n}}\nbass synth at 1 for 4 {{\n"
            + $"  from chords.notes -> notes\n}}\nvolume loud {{\n  gain 24 dB\n  from synth.audio -> audio\n}}\nmaster out {{\n  tail off\n  true-peak {truePeak}\n  from loud.audio -> audio\n}}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport built = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, built, "chords") };
        SegmentPlanner planner = new(EngineRig.Spec, doc, notes, 4, P.FromStart);
        using Stream data = rig.Bank.OpenData(rig.Bank.GetTake(built.MasterTakeId!).Data[0].DataId);
        using MemoryStream bytes = new();
        await data.CopyToAsync(bytes);
        (float[] left, float[] right, _, _) = FloatTake.Decode(bytes.ToArray());
        const int from = P.Bar + 4321, to = (2 * P.Bar) + 4321;
        double worst = 0;
        if (version == 2)
        {
            short[][] got = planner.Range("out", from, to);
            for (int i = from; i < to; i++) worst = Math.Max(worst, Math.Max(Math.Abs((got[0][i - from] / 32768.0) - left[i]), Math.Abs((got[1][i - from] / 32768.0) - right[i])));
            Assert.Equal(0, worst);
        }
        else
        {
            float[][] got = planner.RangeFloat("out", from, to);
            for (int i = from; i < to; i++) worst = Math.Max(worst, Math.Max(Math.Abs(got[0][i - from] - (double)left[i]), Math.Abs(got[1][i - from] - (double)right[i])));
            Assert.InRange(worst, 0, 3e-4);   // the synth and Build differ by up to 1e-4 (PulseFloatSegmentTests), 24 dB louder here; "off" has the same distance
        }

        Assert.True(left[from..to].Max(Math.Abs) > 0.5, "the part is quiet: it proves nothing");
    }

    [Theory]
    [InlineData("", -0.95, null)]
    [InlineData("", -0.4, "the true peak is -0.4 dBTP, over the ceiling of -1 dB; write true-peak on in the master to hold it")]
    [InlineData("  limiter -3 dB\n", 0.62, "the true peak is 0.6 dBTP, over the ceiling of -3 dB; it is over full scale, so a player or an MP3 can clip; write true-peak on in the master to hold it")]
    [InlineData("  true-peak on\n", -0.4, "the true peak is -0.4 dBTP, over the ceiling of -1 dB; lower its limiter")]
    [InlineData("  true-peak on\n", -0.75, null)]
    [InlineData("  limiter 0 dB\n  true-peak on\n", 0.04, null)]
    [InlineData("  limiter 0 dB\n  true-peak on\n", 0.2,
        "the true peak is 0.2 dBTP, over the ceiling of 0 dB; it is over full scale, so a player or an MP3 can clip; lower its limiter")]
    [InlineData("", double.NegativeInfinity, null)]
    public void A_true_peak_over_the_ceiling_is_one_warning(string lines, double truePeak, string? says) =>
        Assert.Equal(says, MasterTruePeak.Warning(Master(lines), truePeak));

    [Fact]
    public async Task The_sound_report_says_the_true_peak_and_warns_when_it_is_over_the_ceiling()
    {
        const string song = "composition \"x\" { ample 3  tempo 120  master-seed 7 }\ndrums beat at 1 for 2 {\n  kit 909\n  pattern beat-B\n  humanize 0\n}\n"
            + "volume loud {\n  gain 12 dB\n  from beat.audio -> audio\n}\nmaster out {\n  tail off\n  from loud.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport built = await rig.Engine.BuildAsync(doc);
        (IReadOnlyList<SoundFinding> found, MasterLevels? levels) = await SoundAnalysis.AnalyseAsync(doc, EngineRig.Spec, rig.Bank, built, CancellationToken.None);
        Assert.True(levels!.TruePeakDb > levels.PeakDbfs);
        SoundFinding warning = Assert.Single(found, f => f.Code == "sound.true-peak");
        Assert.Equal(("warning", "out"), (warning.Severity, warning.Block));
    }
}
