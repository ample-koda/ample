using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A sampler 2.0 that is cut by notes (an input <c>choke</c> from a clip, or the notes of the samplers of its choke group) has a live twin in Pulse: the planner reads the
/// notes of those clips as it reads the notes of the sampler, gives them to Create as the choke inputs, and the twin adds the hits Build makes, cut at the same samples.
/// The cuts are part of the segment key. A sampler that a drum block cuts (the hits of its voices are in its take) still plays the take.
/// </summary>
public sealed class PulseSamplerChokeTests
{
    private const int Bars = 4;

    private static string Song(string cutter, string lead, string extra = "", string meter = "", int at = 1, int bars = Bars) =>
        P.Header2(meter)
        + $"midi-clip chords at {at} for {bars} {{\n  chords Am F C G\n}}\n"
        + $"midi-clip cutter at {at} for {bars} {{\n  chords {cutter}\n}}\n"
        + $"sampler lead at {at} for {bars} {{\n  from chords.notes -> notes\n  file hit.wav\n{lead}}}\n{extra}"
        + "master out {\n  from lead.audio -> audio\n}\n";

    private static AmpleDocument Parse(string song)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return EngineRig.Parse(song);
    }

    private static void WriteFile(string root)
    {
        // a file that rings for two seconds, so a cut inside it is heard; written once (its write time is part of a key)
        if (File.Exists(Path.Combine(root, "hit.wav"))) return;
        short[] x = new short[88200];
        for (int i = 0; i < x.Length; i++) x[i] = (short)(9000 * Math.Exp(-1.5 * i / 44100.0) * Math.Sin(2 * Math.PI * 220 * i / 44100.0));
        File.WriteAllBytes(Path.Combine(root, "hit.wav"), Wav.Encode(x, 44100));
    }

    private sealed record Made(EngineRig Rig, AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Take)
    {
        public Planner Planner(Start mode = Start.Sequential) =>
            new(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, mode) { ProjectRoot = Rig.ProjectRoot };
    }

    private static async Task<Made> BuildAsync(string song, params string[] clips) => await BuildAsync(await EngineRig.CreateAsync(), song, clips);

    // the same rig (one project folder) for songs whose keys are compared: the folder is part of a key
    private static async Task<Made> BuildAsync(EngineRig rig, string song, params string[] clips)
    {
        WriteFile(rig.ProjectRoot);
        AmpleDocument doc = Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        foreach (string clip in clips) notes[clip] = P.NotesOf(rig, report, clip);
        return new Made(rig, doc, notes, P.Take(rig, report, "lead"));
    }

    private const string Section = "  choke { }\n";

    private const string Cut = "  from cutter.notes -> choke\n" + Section;   // the lead cut by the notes of the clip cutter

    private const string SoloMaster = "master out {\n  from lead.audio -> audio\n}\n";

    private const string MixerMaster =
        "mixer mix {\n  from lead.audio -> audio1\n  from other.audio -> audio2\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public async Task A_sampler_cut_by_the_notes_of_a_clip_plays_from_the_twin_bit_for_bit()
    {
        const string lead = "  from cutter.notes -> choke\n" + Section;
        Made cut = await BuildAsync(Song("Dm Bb F C", lead), "chords", "cutter");
        Made plain = await BuildAsync(Song("Dm Bb F C", Section), "chords", "cutter");
        Assert.NotEqual(0, P.Differ(cut.Take, plain.Take, 0, cut.Take[0].LongLength));   // the cuts are heard
        BlockNode node = cut.Doc.Blocks.Single(b => b.Name == "lead");
        Assert.Null(StreamingInstruments.TakeReason(node, cut.Rig.ProjectRoot, null, cut.Doc.Blocks));
        Assert.NotNull(StreamingInstruments.TakeReason(node, cut.Rig.ProjectRoot));   // a caller that does not give the song's blocks plays the take
        long length = (long)Bars * P.Bar;
        Assert.Equal(0, P.Differ(cut.Planner().Range("lead", 0, length), cut.Take, 0, length));
        foreach (long a in new[] { (1L * P.Bar) + 4097, (2L * P.Bar) + 11, (3L * P.Bar) + (P.Bar / 3) })
        {
            Assert.Equal(0, P.Differ(cut.Planner(Start.Reconstruct).Range("lead", a, a + P.Bar), cut.Take, a, a + P.Bar));
        }
    }

    [Fact]
    public async Task A_sampler_cut_by_the_notes_of_another_sampler_of_its_group_plays_from_the_twin()
    {
        const string extra = "sampler other at 1 for 4 {\n  from cutter.notes -> notes\n  file hit.wav\n  choke { cuts 1 }\n}\n";
        Made made = await BuildAsync(Song("Dm Bb F C", "  choke { group 1 }\n", extra).Replace(SoloMaster, MixerMaster, StringComparison.Ordinal), "chords", "cutter");
        BlockNode node = made.Doc.Blocks.Single(b => b.Name == "lead");
        Assert.Null(StreamingInstruments.TakeReason(node, made.Rig.ProjectRoot, null, made.Doc.Blocks));
        long length = (long)Bars * P.Bar;
        Assert.Equal(0, P.Differ(made.Planner().Range("lead", 0, length), made.Take, 0, length));
    }

    // CLAUDE.md: a key names everything the sound was made from. Two songs that differ only in the clip that cuts are two keys.
    [Fact]
    public async Task Two_songs_that_differ_only_in_the_cutting_clip_have_two_keys()
    {
        const string lead = "  from cutter.notes -> choke\n" + Section;
        EngineRig rig = await EngineRig.CreateAsync();
        Made one = await BuildAsync(rig, Song("Dm Bb F C", lead), "chords", "cutter");
        Made two = await BuildAsync(rig, Song("Em Bb F D", lead), "chords", "cutter");
        string Key(Made m) => new Planner(EngineRig.Spec, m.Doc, m.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { ProjectRoot = m.Rig.ProjectRoot }
            .SegKey("lead", P.Bar, 2 * P.Bar);
        Assert.NotEqual(Key(one), Key(two));
        Assert.Equal(Key(one), Key(await BuildAsync(rig, Song("Dm Bb F C", lead), "chords", "cutter")));   // the control: the same song again is the same key
    }

    // the cuts of a group are links, not written connections: the sampler's own lines do not name the clip that cuts, so only the key can
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_songs_that_differ_only_in_the_clip_of_a_sampler_that_cuts_its_group_have_two_keys()
    {
        const string extra = "sampler other at 1 for 4 {\n  from cutter.notes -> notes\n  file hit.wav\n  choke { cuts 1 }\n}\n";
        EngineRig rig = await EngineRig.CreateAsync();
        async Task<Made> Group(string cutter) => await BuildAsync(rig, Song(cutter, "  choke { group 1 }\n", extra).Replace(
            SoloMaster, MixerMaster, StringComparison.Ordinal),
            "chords", "cutter");
        string Key(Made m) => new Planner(EngineRig.Spec, m.Doc, m.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { ProjectRoot = m.Rig.ProjectRoot }
            .SegKey("lead", P.Bar, 2 * P.Bar);
        Made first = await Group("Dm Bb F C"), second = await Group("Em Bb F D"), again = await Group("Dm Bb F C");
        Assert.NotEqual(Key(first), Key(second));
        Assert.Equal(Key(first), Key(again));   // the control: the same song again is the same key
    }

    // a twin input whose default is "nothing cuts it": the empty choke section and no section at all are the same sound, in the build and in the twin
    [Fact]
    public async Task A_sampler_with_an_empty_choke_section_plays_as_one_without_a_section()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        Made written = await BuildAsync(rig, Song("Dm Bb F C", Section), "chords");
        Made omitted = await BuildAsync(rig, Song("Dm Bb F C", string.Empty), "chords");
        long length = (long)Bars * P.Bar;
        Assert.Contains(written.Take[0], s => s != 0);
        Assert.Equal(0, P.Differ(written.Take, omitted.Take, 0, length));
        Assert.Equal(0, P.Differ(written.Planner().Range("lead", 0, length), omitted.Planner().Range("lead", 0, length), 0, length));
        Assert.Equal(0, P.Differ(written.Planner().Range("lead", 0, length), written.Take, 0, length));
    }

    // the twin as the live chain makes it: the song's bar length and meter, the block's first bar, the device rate (the song builds at 44.1 kHz)
    private static short[][] TwinPlays(Made made, int bars, int firstBar = 1, int deviceRate = P.Rate, bool withCuts = true)
    {
        BlockNode node = made.Doc.Blocks.Single(b => b.Name == "lead");
        (int rate, int perBar) = BuildEngine.Clock(made.Doc);
        StreamTiming timing = new StreamTiming(firstBar, perBar, rate, deviceRate, made.Doc.Project?.MeterNumerator ?? 4, Ample.Language.AmpleVersions.Current, false, false);
        Dictionary<string, byte[]>? cuts = withCuts && StreamingInstruments.ChokeFeeds(node, made.Doc.Blocks).Count > 0
            ? StreamingInstruments.ChokeFeeds(node, made.Doc.Blocks).ToDictionary(f => f.Input, f => made.Notes[f.Block], StringComparer.Ordinal)
            : null;
        IStreamingInstrument twin = StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], made.Notes["chords"], timing, bars, BuildEngine.SongSeed(made.Doc, node), made.Rig.ProjectRoot,
            voiceBlocks: DrumKitSources.VoiceBlocks(made.Doc.Blocks), chokeInputs: cuts) ?? throw new InvalidOperationException("no twin");
        long frames = twin.LengthFrames;
        short[][] y = [new short[frames], new short[frames]];
        int[] chunk = new int[2 * 777];
        for (long at = 0; at < frames; at += 777)
        {
            int n = (int)Math.Min(777, frames - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                y[0][at + f] = (short)chunk[2 * f];
                y[1][at + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return y;
    }

    // rule 7: other meters and a block that does not start at bar 1 (a bar of 3/4 is 66,150 samples)
    [Theory]
    [InlineData("  meter 3/4", 1)]
    [InlineData("", 3)]
    [InlineData("  meter 3/4", 3)]
    public async Task The_cuts_are_the_builds_in_3_4_and_in_a_block_that_starts_after_bar_1(string meter, int at)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        Made made = await BuildAsync(rig, Song("Dm Bb F C", Cut, string.Empty, meter, at, 2), "chords", "cutter");
        Made free = await BuildAsync(rig, Song("Dm Bb F C", Section, string.Empty, meter, at, 2), "chords", "cutter");
        Assert.Equal(meter.Length == 0 ? P.Bar : 66150, BuildEngine.Clock(made.Doc).SamplesPerBar);
        long length = made.Take[0].LongLength;
        // the twin starts at the block's own bar 1, as the planner and the Fuse chain make it (Timing(1, ...), FusePlan.TimingOf): the notes of the
        // clip's take count from the block, and the placement on the song's time is outside the twin
        Assert.Equal(0, P.Differ(TwinPlays(made, 2), made.Take, 0, length));
        Assert.NotEqual(0, P.Differ(made.Take, free.Take, 0, length));   // the cuts are heard in this setting too
    }

    // rule 7: at a device rate of 48 kHz the cuts still change the sound, and no cuts at all is the sound of leaving the choke section out
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task At_a_device_rate_of_48_kHz_the_cuts_change_the_sound_and_an_empty_choke_section_changes_nothing()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        Made cut = await BuildAsync(rig, Song("Dm Bb F C", Cut), "chords", "cutter");
        Made written = await BuildAsync(rig, Song("Dm Bb F C", Section), "chords", "cutter");
        Made omitted = await BuildAsync(rig, Song("Dm Bb F C", string.Empty), "chords", "cutter");
        short[][] heard = TwinPlays(cut, Bars, 1, 48000);
        long length = heard[0].LongLength;
        Assert.True(length > cut.Take[0].LongLength, "at 48 kHz the same bars are more frames");
        Assert.NotEqual(0, P.Differ(heard, TwinPlays(written, Bars, 1, 48000), 0, length));
        Assert.Equal(0, P.Differ(TwinPlays(written, Bars, 1, 48000), TwinPlays(omitted, Bars, 1, 48000), 0, length));
        Assert.Contains(heard[0], v => v != 0);
    }

    // rule 7: the hit file is built at 44.1 kHz above; a file at another rate is resampled by the build and the twin alike
    [Fact]
    public async Task A_sample_file_at_48_kHz_is_cut_as_the_build_cuts_it()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        short[] x = new short[96000];
        for (int i = 0; i < x.Length; i++) x[i] = (short)(9000 * Math.Exp(-1.5 * i / 48000.0) * Math.Sin(2 * Math.PI * 220 * i / 48000.0));
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "hit.wav"), Wav.Encode(x, 48000));
        Made made = await BuildAsync(rig, Song("Dm Bb F C", Cut), "chords", "cutter");
        long length = made.Take[0].LongLength;
        Assert.Equal(0, P.Differ(TwinPlays(made, Bars), made.Take, 0, length));
    }

    [Fact]
    public void A_sampler_that_a_drum_block_cuts_still_plays_its_take()
    {
        const string drums = "drums beat at 1 for 4 {\n  kit 808\n  pattern \"kick:x...x...x...x... open:..x...x...x...x.\"\n  voice open { choke { cuts 1 } }\n}\n";
        string song = Song("Dm Bb F C", "  choke { group 1 }\n", drums);
        AmpleDocument doc = Parse(song);
        BlockNode node = doc.Blocks.Single(b => b.Name == "lead");
        Assert.Contains("drum block", StreamingInstruments.TakeReason(node, null, null, doc.Blocks), StringComparison.Ordinal);
    }
}
