using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A drums block that takes its voices from a drum-voice block of the song (<c>kit synth:pad</c>, or <c>voice kick { source synth:pad.kick }</c>) has a live twin when the
/// song's drum-voice blocks are given to Create: the voices are made with DrumVoice.Render off the audio thread, as Build makes them, and the twin adds the hits of
/// Build's KitHitsOf. What the voices are made from (the text of the drum-voice blocks) is part of the segment key: a change in the drum-voice block is another key.
/// A lane that takes a synth block still plays the take, and so does a twin made without the song's blocks.
/// </summary>
public sealed class PulseDrumVoiceBlockTests
{
    private const int Bars = 4;

    private const string Pad = "drum-voice pad {\n  voice kick {\n    preset 808-kick\n    decay DECAY\n  }\n  voice snare {\n    preset 909-snare\n  }\n  voice hat {\n    preset 808-hat\n  }\n}\n";

    private const string Pattern = "  pattern \"kick:x...x...x..x.... snare:....x.......x... hat:x.x.x.x.x.x.x.x.\"\n  humanize 25 %\n";

    private static string Song(string drums, string decay = "300ms", string meter = "", int at = 1, int bars = Bars) =>
        P.Header2(meter) + Pad.Replace("DECAY", decay, StringComparison.Ordinal) + $"drums beat at {at} for {bars} {{\n{drums}{Pattern}}}\n";

    private static AmpleDocument Parse(string song)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return EngineRig.Parse(song);
    }

    private sealed record Built(AmpleDocument Doc, short[][] Take, string Root);

    private static async Task<Built> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return new Built(AmpleVersions.ForBuild(doc), P.Take(rig, report, "beat"), rig.ProjectRoot);
    }

    private static IStreamingInstrument? TwinOf(AmpleDocument doc, string root, bool withBlocks = true)
    {
        BlockNode node = doc.Blocks.Single(b => b.Name == "beat");
        return StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], null, Ample.Testing.TwinTimings.Sixteen(1, P.Bar, P.Rate, P.Rate), Bars, BuildEngine.SongSeed(doc, node), root,
            voiceBlocks: withBlocks ? DrumKitSources.VoiceBlocks(doc.Blocks) : null);
    }

    // the twin as the live chain makes it: the song's bar length and meter, the block's first bar, the device rate (the song builds at 44.1 kHz)
    private static IStreamingInstrument TwinFor(AmpleDocument doc, string root, int bars, int firstBar = 1, int deviceRate = P.Rate)
    {
        BlockNode node = doc.Blocks.Single(b => b.Name == "beat");
        (int rate, int perBar) = BuildEngine.Clock(doc);
        StreamTiming timing = new StreamTiming(firstBar, perBar, rate, deviceRate, doc.Project?.MeterNumerator ?? 4, Ample.Language.AmpleVersions.Current, false, false);
        return StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], null, timing, bars, BuildEngine.SongSeed(doc, node), root, voiceBlocks: DrumKitSources.VoiceBlocks(doc.Blocks))
            ?? throw new InvalidOperationException("no twin");
    }

    private static short[][] Play(IStreamingInstrument twin, long to, int buffer)
    {
        short[][] y = [new short[to], new short[to]];
        int[] chunk = new int[2 * buffer];
        for (long at = 0; at < to; at += buffer)
        {
            int n = (int)Math.Min(buffer, to - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                y[0][at + f] = (short)chunk[2 * f];
                y[1][at + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return y;
    }

    public static TheoryData<string> Drums => new()
    {
        "  kit synth:pad\n",
        "  kit synth:pad\n  voice kick { gain -4 dB  pan -25 % }\n",
        "  kit 808\n  voice kick { source synth:pad.kick  gain -2 dB }\n  voice snare { source synth:pad.snare  pan 30 % }\n",
    };

    [Theory]
    [MemberData(nameof(Drums))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_makes_the_voices_and_plays_the_take_bit_for_bit_in_any_buffer_size(string drums)
    {
        Built built = await BuildAsync(Song(drums));
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "beat");
        IReadOnlyDictionary<string, BlockNode> voices = DrumKitSources.VoiceBlocks(built.Doc.Blocks);
        Assert.Null(StreamingInstruments.DrumsTakeReason(node, built.Root, voices));
        Assert.NotNull(StreamingInstruments.DrumsTakeReason(node, built.Root));   // without the song's blocks the reason stays
        Assert.Null(TwinOf(built.Doc, built.Root, withBlocks: false));
        Assert.Contains(built.Take[0], v => v != 0);
        long length = built.Take[0].LongLength;
        foreach (int buffer in new[] { 777, 1, 4410 })
        {
            IStreamingInstrument twin = TwinOf(built.Doc, built.Root) ?? throw new InvalidOperationException("no twin");
            long to = buffer == 1 ? 20000 : length;
            Assert.Equal(0, P.Differ(Play(twin, to, buffer), built.Take, 0, to));
        }
    }

    [Fact]
    public async Task The_planner_plays_a_range_and_jumps_from_the_twin_with_no_take()
    {
        Built built = await BuildAsync(Song("  kit synth:pad\n  voice kick { gain -4 dB }\n"));
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
        long length = (long)Bars * P.Bar;
        Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, built.Doc, none, Bars, P.FromStart) { ProjectRoot = built.Root }.Range("beat", 0, length), built.Take, 0, length));
        foreach (long a in new[] { (1L * P.Bar) + 4097, (3L * P.Bar) + 11 })
        {
            Planner jump = new(EngineRig.Spec, built.Doc, none, Bars, P.FromStart, Start.Reconstruct) { ProjectRoot = built.Root };
            Assert.Equal(0, P.Differ(jump.Range("beat", a, a + P.Bar), built.Take, a, a + P.Bar));
        }
    }

    // CLAUDE.md: a key must name everything the sound was made from. Two songs that differ only in the drum-voice block are two keys; the same song twice is one.
    [Theory]
    [InlineData("  kit synth:pad\n")]
    [InlineData("  kit 808\n  voice kick { source synth:pad.kick }\n")]
    public void Two_songs_that_differ_only_in_the_drum_voice_block_have_two_keys(string drums)
    {
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
        string Key(string decay) => new Planner(
            EngineRig.Spec, Parse(Song(drums, decay)), none, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()).SegKey("beat", P.Bar, 2 * P.Bar);
        Assert.NotEqual(Key("300ms"), Key("60ms"));
        Assert.Equal(Key("300ms"), Key("300ms"));
    }

    [Fact]
    public async Task A_new_drum_voice_text_is_a_retune_the_new_twin_takes_over()
    {
        Built long_ = await BuildAsync(Song("  kit synth:pad\n", "600ms"));
        Built short_ = await BuildAsync(Song("  kit synth:pad\n", "40ms"));
        Assert.NotEqual(0, P.Differ(short_.Take, long_.Take, 0, long_.Take[0].LongLength));
        IStreamingInstrument playing = TwinOf(long_.Doc, long_.Root)!;
        Play(playing, 5000, 777);
        IStreamingInstrument fresh = TwinOf(short_.Doc, short_.Root)!;
        Assert.True(((IRetunableInstrument)fresh).TakeOver(playing));
    }

    [Fact]
    public void A_lane_that_takes_a_synth_block_still_plays_its_take()
    {
        BlockNode node = Parse(P.Header2() + "synth bell at 1 for 1 {\n  wave sine\n}\n"
            + "drums beat at 1 for 4 {\n  voice cowbell { source synth:bell  note C5 }\n  pattern \"cowbell:x...\"\n}\n").Blocks.Single(b => b.Name == "beat");
        IReadOnlyDictionary<string, BlockNode> none = new Dictionary<string, BlockNode>(StringComparer.Ordinal);
        Assert.Contains("synth:", StreamingInstruments.DrumsTakeReason(node, null, none), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_twin_makes_no_garbage_once_it_plays()
    {
        Built built = await BuildAsync(Song("  kit synth:pad\n  voice kick { gain -4 dB }\n"));
        IStreamingInstrument twin = TwinOf(built.Doc, built.Root)!;
        int[] work = new int[2 * 480];
        for (int k = 0; k < 100; k++) twin.Render(work, 480, 2);
        Assert.Equal(0, SteadyAllocation.Minimum(() =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < 100; k++) twin.Render(work, 480, 2);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }));
    }

    // rule 7 (twins): a default written is the sound of leaving it out; a value that is given changes the sound
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_voice_that_writes_its_defaults_on_a_synth_kit_plays_as_one_that_does_not()
    {
        Built written = await BuildAsync(Song("  kit synth:pad\n  voice kick { gain 0 dB  pan 0 % }\n"));
        Built omitted = await BuildAsync(Song("  kit synth:pad\n"));
        long length = written.Take[0].LongLength;
        Assert.Contains(written.Take[0], v => v != 0);
        Assert.Equal(0, P.Differ(written.Take, omitted.Take, 0, length));
        Assert.Equal(0, P.Differ(Play(TwinFor(written.Doc, written.Root, Bars), length, 777), Play(TwinFor(omitted.Doc, omitted.Root, Bars), length, 777), 0, length));
    }

    [Fact]
    public async Task The_text_of_the_drum_voice_block_changes_what_the_twin_plays()
    {
        Built slow = await BuildAsync(Song("  kit synth:pad\n", "300ms"));
        Built quick = await BuildAsync(Song("  kit synth:pad\n", "40ms"));
        long length = slow.Take[0].LongLength;
        Assert.NotEqual(0, P.Differ(Play(TwinFor(slow.Doc, slow.Root, Bars), length, 777), Play(TwinFor(quick.Doc, quick.Root, Bars), length, 777), 0, length));
    }

    [Theory]
    [InlineData("  meter 3/4", 1)]
    [InlineData("", 3)]
    [InlineData("  meter 3/4", 3)]
    public async Task The_twin_plays_the_take_in_3_4_and_in_a_block_that_starts_after_bar_1(string meter, int at)
    {
        Built built = await BuildAsync(Song("  kit synth:pad\n  voice kick { gain -4 dB }\n", "300ms", meter, at, 2));
        Assert.Equal(meter.Length == 0 ? P.Bar : 66150, BuildEngine.Clock(built.Doc).SamplesPerBar);
        long length = built.Take[0].LongLength;
        Assert.Contains(built.Take[0], v => v != 0);
        Assert.Equal(0, P.Differ(Play(TwinFor(built.Doc, built.Root, 2, at), length, 777), built.Take, 0, length));
    }

    [Fact]
    public async Task At_a_device_rate_of_48_kHz_a_default_written_is_left_out_and_the_text_of_the_block_still_changes_the_sound()
    {
        Built written = await BuildAsync(Song("  kit synth:pad\n  voice kick { gain 0 dB  pan 0 % }\n"));
        Built omitted = await BuildAsync(Song("  kit synth:pad\n"));
        Built quick = await BuildAsync(Song("  kit synth:pad\n", "40ms"));
        IStreamingInstrument a = TwinFor(written.Doc, written.Root, Bars, 1, 48000);
        long length = a.LengthFrames;
        Assert.True(length > written.Take[0].LongLength, "at 48 kHz the same bars are more frames");
        short[][] heard = Play(a, length, 777);
        Assert.Contains(heard[0], v => v != 0);
        Assert.Equal(0, P.Differ(heard, Play(TwinFor(omitted.Doc, omitted.Root, Bars, 1, 48000), length, 777), 0, length));
        Assert.NotEqual(0, P.Differ(heard, Play(TwinFor(quick.Doc, quick.Root, Bars, 1, 48000), length, 777), 0, length));
    }
}
