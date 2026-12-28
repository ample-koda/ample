using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// The sequencer plays live: its twin makes every channel as Build does (sample-set notes, tones, strums, drum and loop samples, a gm soundfont, a Delay Llama) and sums them in
/// Build's order. In ample 2 it gives the 16-bit take bit for bit, in ample 3 the floats of the float take, for the mix and for the lanes, from a seek and after a knob.
/// </summary>
[Trait("Category", "Sequencer")]
public sealed class SequencerTwinTests
{
    private const int Bars = 3;

    private const string Common =
        "sequencer 1\n"
        + "channel kick drum sample=samples/kick.wav vol=-3 pan=-20\n"
        + "channel hat drum sample=samples/hat.wav pan=30\n"
        + "channel lead notes wave=square vol=-6\n"
        + "channel bass bass wave=saw\n"
        + "channel keys piano wave=triangle pan=10\n"
        + "channel pad notes set=samples/pn vol=-4\n"
        + "channel gtr guitar set=samples/gtr vol=-5 pan=15\n"
        + "channel drumfont gm file=tiny.sf2 program=5 vol=-8\n"
        + "pattern a bars=2\n"
        + "  kick x...x...x...x... | x.x.x...x...x.x.\n"
        + "  hat ..x...x...x...x.\n"
        + "  lead 1:0:1:60:100 1:2:1:64:90 2:0:2:67:100\n"
        + "  bass 1:0:2:36:110 2:1:1:43:100\n"
        + "  keys 1:1:1:72:80 2:2:1:76:90\n"
        + "  pad 1:0:2:60:100 2:2:2:64:90\n"
        + "  gtr D...D.u.D.u.D.u. chords Am F\n"
        + "  drumfont 1:0:1:61:91 1:2:1:65:77 2:1:2:60:100\n"
        + "pattern b bars=1\n"
        + "  kick x.x.x.x.x.x.x.x.\n"
        + "  lead 1:0:1:55:100\n"
        + "  pad 1:1:1:62:80\n";

    private const string Playlist = "playlist\n  clip a track=1 at=1 for=2\n  clip b track=2 at=2 for=1\n  clip b track=1 at=3 for=1\n";

    private const string Llama = "channel choir llama vowel=30 voice=60 glide=120 unison=3 echo=20\n";

    private const string LlamaRows = "  choir 1:0:1:60:96 1:2:2:64:96 2:0:1:62:90\n";

    private static string Seq(string channels, string rows) => Common.Replace("pattern a bars=2\n", channels + "pattern a bars=2\n" + rows, StringComparison.Ordinal) + Playlist;

    private static byte[] Wave(Func<int, double> shape, int frames) => Wav.Encode([.. Enumerable.Range(0, frames).Select(i => (short)Math.Clamp(Math.Round(shape(i)), -32000, 32000))], 44100);

    private static async Task<EngineRig> RigAsync(string seq, bool stereoLoop, bool panned)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        string root = rig.ProjectRoot;
        Directory.CreateDirectory(Path.Combine(root, "sequences"));
        Directory.CreateDirectory(Path.Combine(root, "samples", "pn"));
        Directory.CreateDirectory(Path.Combine(root, "samples", "gtr"));
        File.WriteAllText(Path.Combine(root, "sequences", "a.seq"), seq);
        File.WriteAllBytes(Path.Combine(root, "samples", "kick.wav"), Wave(i => 20000 * Math.Exp(-i / 900.0) * Math.Sin(i / 20.0), 6000));
        File.WriteAllBytes(Path.Combine(root, "samples", "hat.wav"), Wave(i => 9000 * Math.Exp(-i / 300.0) * Math.Sin(i * i / 4000.0), 2500));
        foreach (string note in new[] { "c3", "c4", "c5" }) File.WriteAllBytes(Path.Combine(root, "samples", "pn", note + ".wav"), Wave(i => 9000 * Math.Sin(i / 7.0) * Math.Exp(-i / 6000.0), 9000));
        foreach (string note in new[] { "e2", "a2", "c3", "e3", "a3", "c4" }) File.WriteAllBytes(Path.Combine(root, "samples", "gtr", note + ".wav"), Wave(i => 8000 * Math.Sin(i / 9.0), 4000));
        if (stereoLoop)
        {
            short[] l = [.. Enumerable.Range(0, 60000).Select(i => (short)(7000 * Math.Sin(i / 31.0)))], r = [.. Enumerable.Range(0, 60000).Select(i => (short)(5000 * Math.Sin(i / 23.0)))];
            File.WriteAllBytes(Path.Combine(root, "samples", "loop.wav"), StereoWav.Encode(new StereoBuffer(l, r), 44100));
        }

        // the font: one looped saw sample; with a pan generator (17) it is stereo and the build plays the sequencer in two passes
        Sf2Fixture.Zone zone = panned ? new Sf2Fixture.Zone((17, 250), (Sf2Fixture.SampleId, 0)) : new Sf2Fixture.Zone((Sf2Fixture.SampleId, 0));
        File.WriteAllBytes(Path.Combine(root, "tiny.sf2"), Sf2Fixture.Build([("saw", 100, (10u, 90u), 60)], [("lead", [zone])], [("Lead", 5, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])]));
        return rig;
    }

    private static string Song(int ample, string block = "") =>
        $"composition \"s\" {{ ample {ample}  tempo 120  master-seed 1 }}\nsequencer sq at 1 for {Bars} {{\n  file sequences/a.seq\n  gain -2 dB\n"
        + "  lanes \"lane1=kick+hat lane2=lead+gtr+drumfont lane3=all\"\n" + block + "}\n"
        + "master master {\n  from sq.audio -> audio\n}\n";

    private sealed record Built(EngineRig Rig, AmpleDocument Doc, Dictionary<string, byte[]> Takes);

    private static async Task<Built> BuildAsync(EngineRig rig, int ample, string block = "")
    {
        AmpleDocument doc = EngineRig.Parse(Song(ample, block));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult result = report.Blocks.Single(b => b.Block == "sq");
        Assert.True(result.TakeId is not null, $"sq: {result.Status} {result.Message}");
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        Dictionary<string, byte[]> takes = [];
        foreach (TakeDataRef d in take.Data.Where(d => d.Role is "mix" or "lane1" or "lane2" or "lane3"))
        {
            using Stream data = rig.Bank.OpenData(d.DataId);
            using MemoryStream ms = new();
            data.CopyTo(ms);
            takes[d.Role] = ms.ToArray();
        }

        return new Built(rig, doc, takes);
    }

    private static IStreamingInstrument? TwinOf(Built built, string output)
    {
        BlockNode node = AmpleVersions.ForBuild(built.Doc).Blocks.Single(b => b.Name == "sq");   // an older song is played as the build reads it
        int bar = PulseSegmentPlannerTests.Bar, rate = PulseSegmentPlannerTests.Rate;
        StreamTiming timing = new(1, bar, rate, rate, 4, AmpleVersions.Of(built.Doc), false, FloatTake.Is(built.Takes["mix"]));
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], null, timing, Bars, BuildEngine.RenderSeed(built.Doc, node), built.Rig.ProjectRoot, output: output);
    }

    // the frames [from, to) of a twin as 16-bit integers, in buffers of an odd size
    private static short[][] Play(IStreamingInstrument twin, long from, long to, int buffer = 777)
    {
        short[][] got = [new short[to - from], new short[to - from]];
        int[] chunk = new int[2 * buffer];
        for (long at = from; at < to; at += buffer)
        {
            int n = (int)Math.Min(buffer, to - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                got[0][at - from + f] = (short)chunk[2 * f];
                got[1][at - from + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return got;
    }

    private static float[] PlayFloat(IFloatInstrument twin, long frames, int buffer = 777)
    {
        float[] got = new float[frames * 2];
        for (long at = 0; at < frames; at += buffer)
        {
            int n = (int)Math.Min(buffer, frames - at);
            twin.RenderFloat(got.AsSpan((int)(at * 2), n * 2), n, 2);
        }

        return got;
    }

    private static short[][] Pcm(byte[] take)
    {
        (StereoBuffer both, _) = ChannelAudio.Decode(take);
        return [both.Left, ChannelAudio.IsStereo(take) ? both.Right : both.Left];
    }

    private static void AssertTwin16(Built built, string role, string output, string name)
    {
        IStreamingInstrument twin = TwinOf(built, output) ?? throw new InvalidOperationException($"{name}: no twin for {output}");
        short[][] want = Pcm(built.Takes[role]);
        long length = want[0].LongLength;
        Assert.Contains(want[0], v => v != 0);
        Assert.Equal(0, PulseSegmentPlannerTests.Differ(Play(twin, 0, length), want, 0, length));
    }

    private static void AssertTwinFloat(Built built, string role, string output, string name)
    {
        IStreamingInstrument twin = TwinOf(built, output) ?? throw new InvalidOperationException($"{name}: no twin for {output}");
        IFloatInstrument floating = Assert.IsAssignableFrom<IFloatInstrument>(twin);
        Assert.True(floating.GivesFloat, name);
        (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(built.Takes[role]);
        Assert.Contains(left, v => v != 0);
        float[] got = PlayFloat(floating, left.Length);
        for (int i = 0; i < left.Length; i++)
        {
            Assert.True(got[i * 2] == left[i], $"{name} {output} left at {i}: {got[i * 2]} against {left[i]}");
            Assert.True(got[(i * 2) + 1] == (stereo ? right[i] : left[i]), $"{name} {output} right at {i}");
        }
    }

    public static TheoryData<string, string, bool, bool> Songs() => new()
    {
        { "sets, tones, strums, drums, gm and a llama (mono)", Seq(Llama, LlamaRows), false, false },
        { "the same with a stereo gm font and a stereo loop (two passes)", Seq(Llama + "channel pads loop file=samples/loop.wav bars=1 vol=-10\n", LlamaRows + "  pads x\n"), true, true },
    };

    [Theory]
    [MemberData(nameof(Songs))]
    [Trait("Speed", "Slow")]
    public async Task In_ample_2_the_mix_and_the_lanes_are_the_16_bit_takes_bit_for_bit(string name, string seq, bool stereoLoop, bool panned)
    {
        using EngineRig rig = await RigAsync(seq, stereoLoop, panned);
        Built built = await BuildAsync(rig, 2);
        Assert.False(FloatTake.Is(built.Takes["mix"]), name);
        AssertTwin16(built, "mix", "audio", name);
        foreach (string lane in new[] { "lane1", "lane2", "lane3" }) AssertTwin16(built, lane, lane, name);
    }

    [Theory]
    [MemberData(nameof(Songs))]
    [Trait("Speed", "Slow")]
    public async Task In_ample_3_the_twin_gives_the_floats_of_the_float_takes(string name, string seq, bool stereoLoop, bool panned)
    {
        using EngineRig rig = await RigAsync(seq, stereoLoop, panned);
        Built built = await BuildAsync(rig, 3);
        Assert.True(FloatTake.Is(built.Takes["mix"]), name);
        AssertTwinFloat(built, "mix", "audio", name);
        foreach (string lane in new[] { "lane1", "lane2", "lane3" }) AssertTwinFloat(built, lane, lane, name);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [Trait("Speed", "Slow")]
    public async Task A_channel_whose_notes_bend_is_played_as_the_channel_Build_makes(int ample)
    {
        string seq = Seq(string.Empty, string.Empty).Replace("  lead 1:0:1:60:100 ", "  lead 1:0:1:60:100;bend=300 ", StringComparison.Ordinal);
        using EngineRig rig = await RigAsync(seq, false, false);
        Built built = await BuildAsync(rig, ample);
        if (ample == 2) AssertTwin16(built, "mix", "audio", "bend");
        else AssertTwinFloat(built, "mix", "audio", "bend");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task A_channel_without_a_sound_yet_has_a_twin_that_is_silent_as_in_the_build(int ample)
    {
        using EngineRig rig = await RigAsync(Seq("channel new drum\nchannel hum loop bars=2\n", "  new x.x.\n  hum x\n"), false, false);
        Built built = await BuildAsync(rig, ample);
        if (ample == 2) AssertTwin16(built, "mix", "audio", "a new channel");
        else AssertTwinFloat(built, "mix", "audio", "a new channel");
    }

    [Fact]
    public async Task A_lane_that_is_not_named_has_no_twin_and_a_sequence_that_is_not_there_has_none()
    {
        using EngineRig rig = await RigAsync(Seq(string.Empty, string.Empty), false, false);
        Built built = await BuildAsync(rig, 2);
        Assert.Null(TwinOf(built, "lane5"));
        Assert.Null(TwinOf(built, "lane9"));
        File.Delete(Path.Combine(rig.ProjectRoot, "sequences", "a.seq"));
        Assert.Null(TwinOf(built, "audio"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_seek_into_the_middle_gives_the_frames_of_the_take(int ample)
    {
        using EngineRig rig = await RigAsync(Seq(string.Empty, string.Empty), false, true);
        Built built = await BuildAsync(rig, ample);
        long from = (long)PulseSegmentPlannerTests.Bar + 12345;   // in the middle of the second bar, inside sounding notes and strums
        foreach (string output in new[] { "audio", "lane2" })
        {
            IStreamingInstrument twin = TwinOf(built, output)!;
            ISeekableInstrument seekable = Assert.IsAssignableFrom<ISeekableInstrument>(twin);
            Assert.True(seekable.HasNoState);
            Assert.True(seekable.SkipTo(from));
            Assert.Equal(from, seekable.Position);
            string role = output == "audio" ? "mix" : output;
            if (ample == 2)
            {
                short[][] want = Pcm(built.Takes[role]);
                long to = Math.Min(want[0].LongLength, from + 70000);
                Assert.Equal(0, PulseSegmentPlannerTests.Differ(Play(twin, from, to), [want[0][(int)from..(int)to], want[1][(int)from..(int)to]], 0, to - from));
            }
            else
            {
                (float[] left, _, _, _) = FloatTake.Decode(built.Takes[role]);
                float[] got = new float[70000 * 2];
                ((IFloatInstrument)twin).RenderFloat(got, 70000, 2);
                for (int i = 0; i < 70000; i++) Assert.True(got[i * 2] == left[from + i], $"{output} at {from + i}");
            }
        }
    }

    [Fact]
    public async Task A_llama_channel_seeks_with_the_state_it_saved_and_leaves_no_retune()
    {
        using EngineRig rig = await RigAsync(Seq(Llama, LlamaRows), false, false);
        Built built = await BuildAsync(rig, 2);
        long at = PulseSegmentPlannerTests.Bar;
        ISeekableInstrument first = Assert.IsAssignableFrom<ISeekableInstrument>(TwinOf(built, "audio"));
        Assert.False(first.HasNoState);
        Play(first, 0, at);
        long[] state = first.SaveState();
        ISeekableInstrument second = Assert.IsAssignableFrom<ISeekableInstrument>(TwinOf(built, "audio"));
        Assert.False(second.SkipTo(at));
        second.RestoreState(state);
        short[][] want = Pcm(built.Takes["mix"]);
        long to = at + 50000;
        Assert.Equal(0, PulseSegmentPlannerTests.Differ(Play(second, at, to), [want[0][(int)at..(int)to], want[1][(int)at..(int)to]], 0, to - at));
        Assert.False(Assert.IsAssignableFrom<IRetunableInstrument>(TwinOf(built, "audio")).TakeOver(first));
    }

    [Fact]
    public async Task A_knob_gives_a_new_twin_that_takes_over_in_the_middle_of_the_take()
    {
        using EngineRig rig = await RigAsync(Seq(string.Empty, string.Empty), false, false);
        Built before = await BuildAsync(rig, 2);
        Built after = await BuildAsync(rig, 2, "  gain -9 dB\n");
        Assert.NotEqual(before.Takes["mix"], after.Takes["mix"]);
        IStreamingInstrument playing = TwinOf(before, "audio")!;
        long half = (long)PulseSegmentPlannerTests.Bar + 4001;
        Play(playing, 0, half);
        IRetunableInstrument fresh = Assert.IsAssignableFrom<IRetunableInstrument>(TwinOf(after, "audio"));
        Assert.True(fresh.TakeOver(playing));
        Assert.Equal(half, fresh.Position);
        short[][] want = Pcm(after.Takes["mix"]);
        long to = Math.Min(want[0].LongLength, half + 60000);
        Assert.Equal(0, PulseSegmentPlannerTests.Differ(Play(fresh, half, to), [want[0][(int)half..(int)to], want[1][(int)half..(int)to]], 0, to - half));
        Assert.False(Assert.IsAssignableFrom<IRetunableInstrument>(TwinOf(after, "lane1")).TakeOver(playing));   // another output
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_planner_plays_the_main_output_and_two_lanes_from_the_twin_with_no_take()
    {
        using EngineRig rig = await RigAsync(Seq(Llama, LlamaRows), false, true);
        string song = Song(2).Replace("master master {\n  from sq.audio -> audio\n}\n", string.Empty, StringComparison.Ordinal)
            + "mixer mix {\n  from sq.audio -> audio1\n  from sq.lane1 -> audio2\n  from sq.lane2 -> audio3\n}\nmaster master {\n  from mix.audio -> audio\n}\n";
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        short[][] want = PulseSegmentPlannerTests.Take(rig, report, "mix");
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);   // no takes: a block without a twin could not play
        long length = (long)Bars * PulseSegmentPlannerTests.Bar;
        Planner whole = new(EngineRig.Spec, doc, none, Bars, PulseSegmentPlannerTests.FromStart) { ProjectRoot = rig.ProjectRoot };
        Assert.Equal(0, PulseSegmentPlannerTests.Differ(whole.Range("mix", 0, length), want, 0, length));
        long a = (long)PulseSegmentPlannerTests.Bar + 4097;
        Planner jump = new(EngineRig.Spec, doc, none, Bars, PulseSegmentPlannerTests.FromStart, Start.Reconstruct) { ProjectRoot = rig.ProjectRoot };
        Assert.Equal(0, PulseSegmentPlannerTests.Differ(jump.Range("mix", a, a + PulseSegmentPlannerTests.Bar), want, a, a + PulseSegmentPlannerTests.Bar));
    }

    [Fact]
    public async Task The_twin_makes_no_garbage_once_it_plays()
    {
        using EngineRig rig = await RigAsync(Seq(string.Empty, string.Empty), false, true);
        Built built = await BuildAsync(rig, 2);
        IStreamingInstrument twin = TwinOf(built, "audio")!;
        int[] work = new int[2 * 480];
        for (int k = 0; k < 100; k++) twin.Render(work, 480, 2);
        Assert.Equal(0, SteadyAllocation.Minimum(() =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < 100; k++) twin.Render(work, 480, 2);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }));
    }

    [Fact]
    public void The_sequencer_is_a_live_instrument_with_lanes_as_outputs()
    {
        Assert.Contains("sequencer", StreamingInstruments.Types);
        Assert.Contains("sequencer", StreamingInstruments.OwnText);
        Assert.True(StreamingInstruments.PlaysOutput("sequencer", "audio"));
        Assert.True(StreamingInstruments.PlaysOutput("sequencer", "lane8"));
        Assert.False(StreamingInstruments.PlaysOutput("sequencer", "lane9"));
    }
}
