using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A mixer or bus with more than 16 inputs (up to 512): the sum is the hand-made sum in 16 bits and in float, the level, pan, mute, solo and curve of an input far beyond the 16 of the template
/// work, the segment planner plays what Build makes, and a mixer of 16 inputs or fewer keeps the identity of its takes.
/// </summary>
public sealed class MixerManyInputsTests(ITestOutputHelper output)
{
    private const int Rate = 16000;   // one bar is one second

    // the constant that input k gives: small, so that 512 of them stay under full scale
    private static int Constant(int k) => 10 + (k % 40);

    private static async Task<byte[]> MixAsync(string type, int inputs, Dictionary<string, string> parameters, int version = 1, int bars = 2)
    {
        BlockNode block = new() { Type = type, Name = "scene" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        Dictionary<string, byte[]> sounds = [];
        for (int k = 1; k <= inputs; k++)
        {
            sounds["in" + k] = Wav.Encode([.. Enumerable.Repeat((short)Constant(k), bars * Rate)], Rate);
            block.Froms.Add(new FromLine("s" + k, "audio", "in" + k, k, "s" + k, "audio", "in" + k));
        }

        TemplateSpec template = BlockTemplates.Wider(EngineRig.Spec.Templates[type], block)!;
        RenderRequest request = new(block, template, Rate, Rate, 1, bars, new HashSet<int>(Enumerable.Range(1, bars)), sounds, 1, Path.GetTempPath())
        {
            AmpleVersion = version,
            FloatTakes = version >= 2,
        };
        return (await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "mix").Data;
    }

    private static Dictionary<string, string> Settings(int inputs, bool own300 = false)
    {
        // every fifth input is muted, the level of three inputs is its own parameter, the others hold the list
        Dictionary<string, string> p = new() { ["inputs"] = inputs.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        p["mutes"] = "\"" + string.Join(' ', Enumerable.Range(1, inputs).Select(k => k % 5 == 0 ? "on" : "off")) + "\"";
        p["gains"] = "\"" + string.Join(' ', Enumerable.Range(1, inputs).Select(k => k % 3 == 0 ? "-6" : "0")) + "\"";
        p["gain17"] = "-3 dB";
        if (own300) p["gain300"] = "-12 dB";
        if (inputs >= 40) p["gain40"] = "6 dB";
        return p;
    }

    // the level of input k as the build reads it: its own parameter, else its item of the list; a mute is no level
    private static int Gain(int k, Dictionary<string, string> p)
    {
        if (k % 5 == 0) return 0;
        string text = p.TryGetValue("gain" + k, out string? own) ? own : k % 3 == 0 ? "-6" : "0";
        return FixedAudio.GainFromCentiDb(Decibels.Hundredths(text, 0));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(512)]
    public async Task The_sum_of_many_inputs_is_the_hand_made_sum_in_16_bits(int inputs)
    {
        Dictionary<string, string> p = Settings(inputs, own300: inputs >= 300);
        short[] mix = Wav.Decode(await MixAsync("mixer", inputs, p)).Samples;
        long want = 0;
        for (int k = 1; k <= inputs; k++) want += (long)Constant(k) * Gain(k, p) / 32768;
        Assert.Equal(2 * Rate, mix.Length);
        Assert.Equal(Math.Clamp(want, short.MinValue, short.MaxValue), mix[0]);
        Assert.Equal(mix[0], mix[^1]);
        Assert.True(want != 0, "the hand-made sum is not zero");
        output.WriteLine($"{inputs} inputs: {want}");
    }

    [Theory]
    [InlineData(40)]
    [InlineData(512)]
    public async Task The_sum_of_many_inputs_is_the_hand_made_sum_in_float(int inputs)
    {
        Dictionary<string, string> p = Settings(inputs, own300: inputs >= 300);
        byte[] take = await MixAsync("mixer", inputs, p, version: 2);
        Assert.True(FloatTake.Is(take));
        double want = 0;
        for (int k = 1; k <= inputs; k++) want += (Constant(k) / 32768.0) * (Gain(k, p) / 32768.0);   // in the order of the inputs
        Assert.Equal((float)want, FloatTake.Read(take, 0, 0, false), 1e-6);
    }

    [Fact]
    public async Task A_solo_far_beyond_the_sixteenth_input_silences_the_others()
    {
        const int Inputs = 300;
        Dictionary<string, string> p = new()
        {
            ["inputs"] = "300",
            ["solos"] = "\"" + string.Join(' ', Enumerable.Range(1, Inputs).Select(k => k is 200 or 300 ? "on" : "off")) + "\"",
            ["mutes"] = "\"" + string.Join(' ', Enumerable.Range(1, Inputs).Select(k => k == 300 ? "on" : "off")) + "\"",   // a mute wins over a solo
        };
        short[] mix = Wav.Decode(await MixAsync("mixer", Inputs, p)).Samples;
        Assert.Equal(Constant(200), mix[0]);
    }

    // a mixer took 16 inputs at most: such a song may say more inputs and a solo there, and nothing was silent. It keeps its sound
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_solo_past_the_inputs_that_have_a_cable_silences_nothing(int version)
    {
        string list = "\"" + string.Join(' ', Enumerable.Range(1, 20).Select(k => k == 18 ? "on" : "off")) + "\"";
        byte[] with = await MixAsync("mixer", 3, new() { ["inputs"] = "20", ["solos"] = list, ["gain19"] = "-3 dB" }, version);
        byte[] without = await MixAsync("mixer", 3, new() { ["inputs"] = "20", ["gain19"] = "-3 dB" }, version);
        Assert.Equal(without, with);
        byte[] cabled = await MixAsync("mixer", 19, new() { ["inputs"] = "20", ["solos"] = list }, version);
        byte[] alone = await MixAsync("mixer", 19, new() { ["inputs"] = "20", ["mutes"] = list.Replace("off", "x").Replace("on", "off").Replace("x", "on") }, version);
        Assert.Equal(alone, cabled);
        Assert.NotEqual(without, cabled);
    }

    [Fact]
    public void The_highest_input_with_a_cable_says_which_solos_count()
    {
        BlockNode mixer = new() { Type = "mixer", Name = "m" };
        mixer.Parameters.Add(new Parameter("inputs", "300", 0));
        mixer.Froms.Add(new FromLine("a", "audio", "in3", 0, "a", "audio", "in3"));
        Assert.Equal(16, MixChannels.SoloTop(mixer));
        mixer.Froms.Add(new FromLine("b", "audio", "audio40", 0, "b", "audio", "audio40"));
        Assert.Equal(40, MixChannels.SoloTop(mixer));
        Assert.Equal(16, MixChannels.SoloTop(0));
    }

    [Fact]
    public async Task A_pan_of_an_input_beyond_the_sixteenth_makes_the_mix_stereo_and_places_it()
    {
        Dictionary<string, string> p = new() { ["inputs"] = "20", ["pan20"] = "l" };
        (short[] left, short[] right) = StereoPair(await MixAsync("mixer", 20, p));
        long sumLeft = 0, sumRight = 0;
        for (int k = 1; k <= 20; k++)
        {
            int scaleLeft = k == 20 ? ChannelCurves.Scales(-(PanTable.Range * 100)).Left : 32768, scaleRight = k == 20 ? ChannelCurves.Scales(-(PanTable.Range * 100)).Right : 32768;
            sumLeft += (long)PanTable.Apply(Constant(k), scaleLeft) * 32768 / 32768;
            sumRight += (long)PanTable.Apply(Constant(k), scaleRight) * 32768 / 32768;
        }

        Assert.Equal(sumLeft, left[0]);
        Assert.Equal(sumRight, right[0]);
        Assert.True(right[0] < left[0], "the far side is quieter");
    }

    private static (short[] Left, short[] Right) StereoPair(byte[] wav)
    {
        (StereoBuffer both, _) = ChannelAudio.Decode(wav);
        return (both.Left, both.Right);
    }

    [Fact]
    public async Task A_curve_on_input_300_is_read_at_every_sample()
    {
        const int Inputs = 300;
        Dictionary<string, string> p = new() { ["inputs"] = "300", ["gain300"] = "auto(1:0, 2:-6)" };
        short[] mix = Wav.Decode(await MixAsync("mixer", Inputs, p)).Samples;
        ChannelCurves curves = ChannelCurves.Of(name => p.GetValueOrDefault(name), Rate, Rate)!;
        Assert.True(curves.LevelMoves(300));
        Assert.False(curves.LevelMoves(299));
        foreach (int i in new[] { 0, 4000, Rate, Rate + 5 })
        {
            long want = 0;
            for (int k = 1; k <= Inputs; k++) want += (long)Constant(k) * (k == 300 ? curves.Gain(300, i, 32768) : 32768) / 32768;
            Assert.Equal(Math.Clamp(want, short.MinValue, short.MaxValue), mix[i]);
        }

        Assert.NotEqual(mix[0], mix[Rate]);
    }

    [Fact]
    public void A_mixer_of_four_looks_at_sixteen_inputs_and_one_of_many_at_all_of_them()
    {
        BlockNode small = new() { Type = "mixer", Name = "small" }, big = new() { Type = "mixer", Name = "big" };
        small.Froms.Add(new FromLine("a", "audio", "in2", 0, "a", "audio", "in2"));
        big.Parameters.Add(new Parameter("inputs", "300", 0));
        Assert.Equal(16, MixChannels.Top(small));
        Assert.Equal(300, MixChannels.Top(big));
        Assert.Same(EngineRig.Spec.Templates["mixer"], BlockTemplates.Wider(EngineRig.Spec.Templates["mixer"], small));   // the template of 16 or fewer is the one of the spec itself
        big.Parameters.Add(new Parameter("gain400", "-6", 0));
        Assert.Equal(400, MixChannels.Reach(big));
    }

    private static string WideSong() => P.Header()
        + "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n"
        + "synth lead at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "piano keys at 1 for 4 {\n  from chords.notes -> notes\n}\n"
        + "mixer mix {\n  inputs 20\n  gains \"0 -3 -6 0 0 0 0 0 0 0 0 0 0 0 0 0 -2 -4 -6 -8\"\n  gain19 auto(1:0, 3:-6)\n  pan17 l\n  pan20 r\n"
        + string.Concat(Enumerable.Range(1, 20).Select(k => $"  from {(k % 3 == 0 ? "lead" : k % 3 == 1 ? "low" : "keys")}.audio -> audio{k}\n"))
        + "}\n"
        + "master master {\n  from mix.audio -> audio\n}\n";

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_mixer_with_twenty_inputs_plays_through_the_segment_path_as_Builds_take()
    {
        const int Bars = 4;
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(WideSong());
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] want = P.Take(rig, report, "mix");
        SegmentStore store = new(1L << 29, P.Bar);
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
        using SegmentScheduler scheduler = new(2);
        SegmentJobs jobs = new(scheduler, store, planner, (b, a, z) => planner.SegKey(b, a, z));
        long length = planner.Length("mix");
        Assert.Equal(want[0].LongLength, length);
        SegmentInput input = new(store, (a, z) => jobs.KeyOf("mix", a, z), length, windowBars: 4);
        input.Feed();
        SegmentTicket? first = jobs.Ensure("mix", input, ["mix"], SegmentClass.Interactive, 0);
        if (first is not null)
        {
            Assert.True(first.Wait(TimeSpan.FromSeconds(60)), "first window");
            Assert.True(first.End == SegmentJobEnd.Done, $"{first.End} {first.Error}");
        }

        short[] l = new short[length], r = new short[length];
        int got = 0;
        DateTime end = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (got < length)
        {
            Assert.True(DateTime.UtcNow < end, "timed out");
            got += input.Pull(l.AsSpan(got, (int)Math.Min(4096, length - got)), r.AsSpan(got, (int)Math.Min(4096, length - got)));
            jobs.Pump("mix", input, ["mix"], SegmentClass.Interactive, 0);
            Thread.Sleep(1);   // test-pattern-ok: gives the workers of the scheduler a turn; the loop has its own limit
        }

        Assert.Equal(0, P.Differ([l, r], want, 0, length));
    }

    // the identity of the takes of a mixer of 4 inputs and one of 16 is what it was before the mixer took more: old songs keep their takes
    private const string SongOfFour = "composition \"id\" { ample 3  tempo 120  master-seed 7 }\n"
        + "midi-clip chords at 1 for 2 {\n  chords Am F\n}\nsynth lead at 1 for 2 {\n  from chords.notes -> notes\n}\nbass low at 1 for 2 {\n  from chords.notes -> notes\n}\n"
        + "mixer four {\n  gains \"0 -3\"\n  pan \"l r\"\n  from lead.audio -> audio1\n  from low.audio -> audio2\n}\n"
        + "mixer sixteen {\n  inputs 16\n  gain16 -4 dB\n  from lead.audio -> audio1\n  from low.audio -> audio16\n}\n"
        + "bus group {\n  gain -2\n  from lead.audio -> audio1\n  from low.audio -> audio4\n}\n"
        + "master master {\n  from four.audio -> audio\n}\n";

    [Fact]
    public async Task The_identity_of_the_takes_of_a_mixer_with_sixteen_inputs_or_fewer_is_what_it_was()
    {
        // the id of the project and the folder are the same in every run; the rest of the identity is the block
        EngineBuild.Override = "pinned-code-id";   // the id of the code is in every identity: a changed engine would change it
        Guid project = new("11111111-2222-3333-4444-555555555555");
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildEngine engine = new(rig.Bank, EngineRig.Spec, project, "/ample-pin/proj");
        BuildReport report = await engine.BuildAsync(EngineRig.Parse(SongOfFour));
        string Take(string block) => report.Blocks.Single(b => b.Block == block).TakeId ?? "none";
        // computed on the commit before the mixer took more than 16 inputs
        Assert.Equal("sha256:0145ceb050a419debdb4858b84424c92753013e88528ffcf80ac9fa8b3798f84", Take("four"));
        Assert.Equal("sha256:5c3c95a8e5dd3075d1a59ff1fe9eb0251d201b1f946d3347a8b9e09faf885591", Take("sixteen"));
        Assert.Equal("sha256:65676da0750d16796947589890e03d238111af8dd14a38fc1a3673ade8e9b093", Take("group"));
    }
}
