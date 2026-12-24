using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A drums block with voice sections (source, gain and pan of a lane) has a live twin: it adds the very hits Build makes, the sections included (KitHitsOf reads them).
/// Every case builds a song fresh and compares the twin with the take bit for bit, in the planner (a range, a jump), in odd buffer sizes, after a retune (a knob of a
/// section: a new twin from the new text takes over), with the allocation measured. A section that takes its sound from another block (synth:) or cuts a group (choke)
/// still plays the take, and says why.
/// </summary>
public sealed class PulseDrumVoiceSectionTests
{
    private const int Bars = 4;

    private const string Pattern = "  pattern \"kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.\"\n  humanize 20 %\n";

    private static string Song(string sections, string kit = "  kit 808\n", string meter = "", int at = 1, int bars = Bars) =>
        P.Header2(meter) + $"drums beat at {at} for {bars} {{\n{kit}{Pattern}{sections}}}\n";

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
        return new Built(doc, P.Take(rig, report, "beat"), rig.ProjectRoot);
    }

    private static IStreamingInstrument? TwinOf(AmpleDocument doc, string root)
    {
        BlockNode node = doc.Blocks.Single(b => b.Name == "beat");
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], null, Ample.Testing.TwinTimings.Sixteen(1, P.Bar, P.Rate, P.Rate), Bars, BuildEngine.SongSeed(doc, node), root);
    }

    // the twin as the live chain makes it for a song: its own bar length, meter, first bar and device rate (the song itself builds at 44.1 kHz)
    private static IStreamingInstrument TwinFor(AmpleDocument doc, string root, int bars, int firstBar = 1, int deviceRate = P.Rate)
    {
        BlockNode node = doc.Blocks.Single(b => b.Name == "beat");
        (int rate, int perBar) = BuildEngine.Clock(doc);
        StreamTiming timing = new StreamTiming(firstBar, perBar, rate, deviceRate, doc.Project?.MeterNumerator ?? 4, Ample.Language.AmpleVersions.Current, false, false);
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], null, timing, bars, BuildEngine.SongSeed(doc, node), root)
            ?? throw new InvalidOperationException("no twin");
    }

    private static short[][] PlayAll(IStreamingInstrument twin) => Play(twin, 0, twin.LengthFrames);

    private static short[][] Play(IStreamingInstrument twin, long from, long to, int buffer = 777)
    {
        short[][] y = [new short[to - from], new short[to - from]];
        int[] chunk = new int[2 * buffer];
        for (long at = from; at < to; at += buffer)
        {
            int n = (int)Math.Min(buffer, to - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                y[0][at - from + f] = (short)chunk[2 * f];
                y[1][at - from + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return y;
    }

    public static TheoryData<string, string> Sections => new()
    {
        { "  voice kick { gain -6 dB }\n", "  kit 808\n" },
        { "  voice kick { source 909.kick  gain -3 dB  pan -30 % }\n  voice hat { pan 40 % }\n", "  kit 808\n" },
        { "  voice snare { source 909.snare }\n  voice hat { gain 4 dB  pan 20 % }\n", string.Empty },
        { "  voice kick { source 808.kick }\n", "  kit chip\n" },
    };

    [Theory]
    [MemberData(nameof(Sections))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_plays_the_take_bit_for_bit_in_any_buffer_size(string sections, string kit)
    {
        Built built = await BuildAsync(Song(sections, kit));
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "beat");
        Assert.True(node.Sections.Count > 0);
        Assert.Null(StreamingInstruments.DrumsTakeReason(node, built.Root));
        Assert.Null(StreamingInstruments.TakeReason(node, built.Root));
        long length = built.Take[0].LongLength;
        Assert.Contains(built.Take[0], v => v != 0);
        foreach (int buffer in new[] { 777, 1, 4410 })
        {
            IStreamingInstrument twin = TwinOf(built.Doc, built.Root) ?? throw new InvalidOperationException("no twin");
            long to = buffer == 1 ? 20000 : length;
            Assert.Equal(0, P.Differ(Play(twin, 0, to, buffer), built.Take, 0, to));
        }
    }

    [Fact]
    public async Task The_planner_plays_a_range_and_a_jump_from_the_twin_not_from_a_take()
    {
        Built built = await BuildAsync(Song("  voice kick { source 909.kick  gain -3 dB  pan -30 % }\n  voice hat { gain 5 dB }\n"));
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
        long length = (long)Bars * P.Bar;
        // no Takes given: a block with no twin would throw "no live twin for drums and no take"
        Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, built.Doc, none, Bars, P.FromStart) { ProjectRoot = built.Root }.Range("beat", 0, length), built.Take, 0, length));
        foreach (long a in new[] { (1L * P.Bar) + 4097, (3L * P.Bar) + 11 })
        {
            Planner jump = new(EngineRig.Spec, built.Doc, none, Bars, P.FromStart, Start.Reconstruct) { ProjectRoot = built.Root };
            Assert.Equal(0, P.Differ(jump.Range("beat", a, a + P.Bar), built.Take, a, a + P.Bar));
        }
    }

    [Fact]
    public async Task A_knob_of_a_section_is_a_retune_the_new_twin_takes_over_and_plays_the_new_take()
    {
        Built quiet = await BuildAsync(Song("  voice kick { gain -9 dB }\n"));
        Built loud = await BuildAsync(Song("  voice kick { gain 3 dB }\n"));
        Assert.NotEqual(0, P.Differ(loud.Take, quiet.Take, 0, quiet.Take[0].LongLength));
        IStreamingInstrument playing = TwinOf(quiet.Doc, quiet.Root)!;
        Play(playing, 0, 5000);
        IStreamingInstrument fresh = TwinOf(loud.Doc, loud.Root)!;
        Assert.True(((IRetunableInstrument)fresh).TakeOver(playing));
        long length = loud.Take[0].LongLength;
        // the hits that started before the place keep the values they started with and are over long before the last bar: that bar is the take of the new text
        short[][] rest = Play(fresh, 5000, length);
        long last = 3L * P.Bar;
        short[][] tail = [[.. rest[0].Skip((int)(last - 5000))], [.. rest[1].Skip((int)(last - 5000))]];
        Assert.Equal(0, P.Differ(tail, loud.Take, last, length));
    }

    [Fact]
    public void A_section_that_takes_a_sound_from_another_block_or_cuts_a_group_plays_its_take()
    {
        BlockNode synth = Parse(Song("  voice kick { source synth:pad.kick }\n")).Blocks.Single(b => b.Name == "beat");
        Assert.Contains("synth:", StreamingInstruments.DrumsTakeReason(synth, null), StringComparison.Ordinal);
        BlockNode choke = Parse(Song("  voice hat { choke { group hats  self on } }\n")).Blocks.Single(b => b.Name == "beat");
        Assert.NotNull(StreamingInstruments.DrumsTakeReason(choke, null));
    }

    [Fact]
    public async Task The_twin_makes_no_garbage_once_it_plays()
    {
        Built built = await BuildAsync(Song("  voice kick { source 909.kick  gain -3 dB  pan -30 % }\n  voice hat { gain 5 dB }\n"));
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

    // rule 7 (twins): writing a value's default is the same sound as leaving it out
    [Fact]
    public async Task A_voice_section_that_writes_the_defaults_plays_as_no_section()
    {
        Built written = await BuildAsync(Song("  voice kick { gain 0 dB  pan 0 % }\n  voice hat { gain 0 dB }\n"));
        Built omitted = await BuildAsync(Song(string.Empty));
        long length = written.Take[0].LongLength;
        Assert.Contains(written.Take[0], v => v != 0);
        Assert.Equal(0, P.Differ(written.Take, omitted.Take, 0, length));
        short[][] a = PlayAll(TwinFor(written.Doc, written.Root, Bars)), b = PlayAll(TwinFor(omitted.Doc, omitted.Root, Bars));
        Assert.Equal(0, P.Differ(a, b, 0, length));
    }

    // rule 7: every value of a section changes the sound (the twin is not a copy of the take but of the values)
    [Theory]
    [InlineData("  voice kick { gain -9 dB }\n")]
    [InlineData("  voice kick { pan -80 % }\n")]
    [InlineData("  voice kick { source 909.kick }\n")]
    public async Task A_value_of_a_voice_section_changes_what_the_twin_plays(string section)
    {
        Built changed = await BuildAsync(Song(section));
        Built plain = await BuildAsync(Song(string.Empty));
        long length = changed.Take[0].LongLength;
        Assert.NotEqual(0, P.Differ(PlayAll(TwinFor(changed.Doc, changed.Root, Bars)), PlayAll(TwinFor(plain.Doc, plain.Root, Bars)), 0, length));
    }

    // rule 7: other meters and a block that does not start at bar 1 (the bar of the song is 66,150 samples in 3/4)
    [Theory]
    [InlineData("  meter 3/4", 1)]
    [InlineData("", 3)]
    [InlineData("  meter 3/4", 3)]
    [Trait("Speed", "Slow")]
    public async Task The_twin_plays_the_take_in_3_4_and_in_a_block_that_starts_after_bar_1(string meter, int at)
    {
        const string sections = "  voice kick { source 909.kick  gain -3 dB  pan -30 % }\n  voice hat { gain 5 dB }\n";
        Built built = await BuildAsync(Song(sections, "  kit 808\n", meter, at, 2));
        Assert.Equal(meter.Length == 0 ? P.Bar : 66150, BuildEngine.Clock(built.Doc).SamplesPerBar);
        long length = built.Take[0].LongLength;
        Assert.Contains(built.Take[0], v => v != 0);
        Assert.Equal(0, P.Differ(PlayAll(TwinFor(built.Doc, built.Root, 2, at)), built.Take, 0, length));
    }

    // rule 7: a device at 48 kHz plays a song built at 44.1 kHz; the section and its omitted default stay the same sound there too
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task At_a_device_rate_of_48_kHz_a_default_written_is_the_same_as_left_out_and_a_value_still_changes_the_sound()
    {
        Built written = await BuildAsync(Song("  voice kick { gain 0 dB  pan 0 % }\n"));
        Built omitted = await BuildAsync(Song(string.Empty));
        Built quieter = await BuildAsync(Song("  voice kick { gain -9 dB }\n"));
        short[][] a = PlayAll(TwinFor(written.Doc, written.Root, Bars, 1, 48000));
        short[][] b = PlayAll(TwinFor(omitted.Doc, omitted.Root, Bars, 1, 48000));
        short[][] c = PlayAll(TwinFor(quieter.Doc, quieter.Root, Bars, 1, 48000));
        long length = a[0].LongLength;
        Assert.Contains(a[0], v => v != 0);
        Assert.Equal(0, P.Differ(a, b, 0, length));
        Assert.NotEqual(0, P.Differ(c, b, 0, length));
        Assert.True(length > written.Take[0].LongLength, "at 48 kHz the same bars are more frames");
    }
}
