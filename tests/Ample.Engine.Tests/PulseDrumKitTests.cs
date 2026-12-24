using System.Diagnostics;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The built-in drum kits in Pulse (finding 1 of the Pulse review, 2026-12-06): a drums block without a kit line plays ample-circuit, which has a live twin
/// that is Build's take; a drums block with no live twin (voices of another block) plays its take; a song with either is never silent in exact mode.
/// </summary>
public sealed class PulseDrumKitTests(ITestOutputHelper output)
{
    private const int Bars = 8;

    private const string Pattern = "pattern \"kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x. open:......x.......x.\"\n  choke open:hat\n";

    // an ample 2 song: a drums block without a kit plays ample-circuit there (in an ample 1 song it plays ample-legacy-v0.1.32, issue 1837)
    private static string Drums(string kit, int ample = 2) =>
        P.Header().Replace("ample 1", $"ample {ample}", StringComparison.Ordinal) + $"drums beat at 1 for {Bars} {{\n{kit}  {Pattern}  humanize 30 %\n}}\n";

    // the voice sections of drum-voice are behind the syntax gate, as in DrumKitSourcesTests
    private static AmpleDocument Parse(string song)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return EngineRig.Parse(song);
    }

    private static async Task<(AmpleDocument Doc, short[][] Take)> Build(EngineRig rig, string song, string block)
    {
        AmpleDocument doc = Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.True(report.Blocks.All(b => b.Status != "failed"), string.Join("; ", report.Blocks.Where(b => b.Status == "failed").Select(b => b.Block + ": " + b.Message)));
        return (doc, P.Take(rig, report, block));
    }

    [Theory]
    [InlineData("")]   // no kit line: ample-circuit
    [InlineData("  kit 808\n")]
    [InlineData("  kit chip\n")]
    [InlineData("  kit ample-legacy-v0.1.32\n")]
    [Trait("Speed", "Slow")]
    public async Task A_built_in_kit_through_the_planner_is_Builds_take(string kit)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, short[][] take) = await Build(rig, Drums(kit), "beat");
        Assert.Contains(take[0], s => s != 0);
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
        long length = (long)Bars * P.Bar;
        Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, doc, none, Bars, P.FromStart) { ProjectRoot = rig.ProjectRoot }.Range("beat", 0, length), take, 0, length));
        foreach (long a in new[] { (3L * P.Bar) + 4097, (6L * P.Bar) + 11 })
        {
            Planner jump = new(EngineRig.Spec, doc, none, Bars, P.FromStart, Start.Reconstruct) { ProjectRoot = rig.ProjectRoot };
            Assert.Equal(0, P.Differ(jump.Range("beat", a, a + P.Bar), take, a, a + P.Bar));
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Another_kit_is_another_segment_key()
    {
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
        string Key(string kit, int ample = 2) => new Planner(EngineRig.Spec, Parse(Drums(kit, ample)), none, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger())
            .SegKey("beat", P.Bar, 2 * P.Bar);
        string[] keys = [Key(string.Empty), Key("  kit 808\n"), Key("  kit 909\n"), Key("  kit chip\n"), Key("  kit ample-legacy-v0.1.32\n")];
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());   // no stale audio after a kit change
        Assert.Equal(keys[1], Key("  kit 808\n"));   // the control: the same kit, the same key
        Assert.Equal(keys[0], Key("  kit ample-circuit\n"));   // the default written out is the same sound
        // an ample 1 song without a kit plays the sound of 0.1.32 (its default kit/tape, the built-in kit); a kit it names is still another sound
        string[] old = [Key(string.Empty, 1), Key("  kit 808\n", 1), Key("  kit 909\n", 1), Key("  kit chip\n", 1)];
        Assert.Equal(old.Length, old.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(keys[4], old[0]);
        Assert.Equal(keys[4], Key("  kit ample-legacy-v0.1.32\n", 1));
    }

    // a lane that takes its sound from a synth block (played at a note) has no live twin: the twin cannot see the other block
    private static readonly string VoiceSong = P.Header2()
        + "synth bell at 1 for 1 {\n  wave sine\n}\n"
        + $"drums beat at 1 for {Bars} {{\n  voice cowbell {{ source synth:bell  note C5  length 200 ms }}\n  pattern \"cowbell:x...x...x...x...\"\n}}\n";

    [Fact]
    public async Task A_drums_block_with_no_live_twin_plays_its_take_and_says_why()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument doc, short[][] take) = await Build(rig, VoiceSong, "beat");
        BlockNode beat = doc.Blocks.Single(b => b.Name == "beat");
        Assert.Contains("synth:", Ample.Audio.Streaming.StreamingInstruments.DrumsTakeReason(beat, rig.ProjectRoot), StringComparison.Ordinal);
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
        long length = (long)Bars * P.Bar;
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(
            () => new Planner(EngineRig.Spec, doc, none, Bars, P.FromStart) { ProjectRoot = rig.ProjectRoot }.Range("beat", 0, length));
        Assert.Contains("no live twin for drums and no take", e.Message, StringComparison.Ordinal);
        Dictionary<string, short[][]> takes = new(StringComparer.Ordinal) { ["beat"] = take };
        Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, doc, none, Bars, P.FromStart) { ProjectRoot = rig.ProjectRoot, Takes = takes }.Range("beat", 0, length), take, 0, length));
        long a = (5L * P.Bar) + 333;
        Planner jump = new(EngineRig.Spec, doc, none, Bars, P.FromStart, Start.Reconstruct) { ProjectRoot = rig.ProjectRoot, Takes = takes };
        Assert.Equal(0, P.Differ(jump.Range("beat", a, a + P.Bar), take, a, a + P.Bar));
    }

    private static string SectionSong(string preset) => P.Header2()
        + $"drums beat at 1 for {Bars} {{\n  voice kick {{ preset 808-kick  {preset} }}\n  pattern \"kick:x...x...x...x... hat:x.x.x.x.x.x.x.x.\"\n}}\n";

    private static string KeyOf(AmpleDocument doc, Dictionary<string, short[][]>? takes)
    {
        Dictionary<string, byte[]> none = new(StringComparer.Ordinal);
        return new Planner(EngineRig.Spec, doc, none, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { Takes = takes }
            .SegKey("beat", P.Bar, 2 * P.Bar);
    }

    // finding 1 of review 5: what a take is made from (a voice section, a synth block it reads) is part of its identity, across sessions
    [Fact]
    public async Task A_voice_section_of_a_drums_block_is_part_of_its_segment_key()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (AmpleDocument one, short[][] takeOne) = await Build(rig, SectionSong("decay 300ms"), "beat");
        (AmpleDocument two, short[][] takeTwo) = await Build(rig, SectionSong("decay 60ms"), "beat");
        Dictionary<string, short[][]> same = new(StringComparer.Ordinal) { ["beat"] = takeOne };
        Assert.NotEqual(KeyOf(one, same), KeyOf(two, same));   // the text of the section, whatever take it is given
        Assert.Equal(KeyOf(one, same), KeyOf(one, new Dictionary<string, short[][]>(StringComparer.Ordinal) { ["beat"] = [.. takeOne.Select(c => (short[])c.Clone())] }));
    }

    [Fact]
    public async Task A_synth_block_a_drums_block_reads_is_part_of_its_segment_key_through_its_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string Song(string preset) => P.Header() + $"drum-voice pad {{\n  voice kick {{ preset 808-kick  {preset} }}\n  voice snare {{ preset 909-snare }}\n  voice hat {{ preset 808-hat }}\n}}\n"
            + $"drums beat at 1 for {Bars} {{\n  kit synth:pad\n  pattern \"kick:x...x...x...x...\"\n}}\n";
        (AmpleDocument one, short[][] takeOne) = await Build(rig, Song("decay 300ms"), "beat");
        (AmpleDocument two, short[][] takeTwo) = await Build(rig, Song("decay 60ms"), "beat");
        Assert.NotEqual(takeOne[0], takeTwo[0]);
        Assert.NotEqual(
            KeyOf(one, new Dictionary<string, short[][]>(StringComparer.Ordinal) { ["beat"] = takeOne }),
            KeyOf(two, new Dictionary<string, short[][]>(StringComparer.Ordinal) { ["beat"] = takeTwo }));
    }

    // the default kit, a kit with no live twin and a piano, summed: exact mode plays Build's master from a place, adaptive and quick are not silent
    private static readonly string Song = P.Header()
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n"
        + "piano lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "drum-voice pad {\n  voice kick {\n    preset 808-kick\n  }\n  voice hat {\n    preset 808-hat\n  }\n}\n"
        + "drums beat at 1 for 8 {\n  pattern \"kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.\"\n}\n"
        + "drums other at 1 for 8 {\n  kit synth:pad\n  pattern \"kick:..x...x...x...x. hat:.x.x.x.x.x.x.x.x\"\n}\n"
        + "mixer mix {\n  from lead.audio -> audio1\n  from beat.audio -> audio2\n  from other.audio -> audio3\n}\n"
        + "master master {\n  from mix.audio -> audio\n}\n";

    [Theory]
    [InlineData(PulseMode.Exact)]
    [InlineData(PulseMode.Dynamic)]
    [InlineData(PulseMode.Quick)]
    [Trait("Speed", "Slow")]
    public async Task A_song_with_the_default_kit_and_a_kit_with_no_twin_plays_in_every_mode(PulseMode mode)
    {
        using EngineRig built = await EngineRig.CreateAsync();
        BuildReport report = await built.Engine.BuildAsync(Parse(Song));
        short[][] want = P.Take(built, report, "master");

        using EngineRig fresh = await EngineRig.CreateAsync();   // a project that never built the song
        List<string> told = [];
        Stopwatch watch = Stopwatch.StartNew();
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, Parse(Song), fresh.ProjectRoot, PulseOptions.Default with { Mode = mode }, line =>
            {
                lock (told) told.Add(line);
                output.WriteLine(line);
            });
        lock (told) Assert.DoesNotContain(told, l => l.Contains("other plays from its take", StringComparison.Ordinal));   // kit synth:pad has a twin now
        long place = 3L * P.Bar, got = 0;
        session.Input.Seek(place);
        short[] left = new short[512], right = new short[512];
        int differ = 0, loud = 0;
        while (got < P.Bar && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) Thread.Sleep(2);
            for (int i = 0; i < n; i++)
            {
                if (left[i] != want[0][place + got + i] || right[i] != want[1][place + got + i]) differ++;
                if (Math.Abs((int)left[i]) > 1000) loud++;
            }

            got += n;
        }

        output.WriteLine($"{mode}: {got} frames after {watch.Elapsed.TotalSeconds:0.00} s, {differ} differ from Build, {loud} above 1000");
        Assert.True(got >= P.Bar, "no sound");
        Assert.Null(session.Failure);
        Assert.True(loud > 0, "silent");
        if (mode == PulseMode.Exact) Assert.Equal(0, differ);
    }

    // finding 3 of review 5: a block the master cannot hear gets no take (time and memory at the start)
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_block_that_is_not_heard_from_the_master_gets_no_take()
    {
        string song = P.Header()
            + "synth bell at 1 for 1 {\n  wave sine\n}\n"
            + "drums heard at 1 for 4 {\n  voice kick { source synth:bell }\n  pattern \"kick:x...x...\"\n}\n"
            + "drums lost at 1 for 4 {\n  voice kick { source synth:bell }\n  pattern \"kick:..x...x.\"\n}\n"
            + "master master {\n  from heard.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        List<string> told = [];
        using PulseSession session = await PulseSession.OpenAsync(
            rig.Engine, rig.Bank, EngineRig.Spec, Parse(song), rig.ProjectRoot, PulseOptions.Default, line =>
            {
                lock (told) told.Add(line);
            });
        lock (told)
        {
            Assert.Contains(told, l => l.Contains("heard plays from its take", StringComparison.Ordinal));
            Assert.DoesNotContain(told, l => l.Contains("lost plays from its take", StringComparison.Ordinal));
        }
    }
}
