using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A tied note sustains over the bar line wherever its first piece starts (plan/findings.md 2026-12-07): a first piece that starts off the frame grid
/// (0.0133 beat late here) rounds its start and its length down apart, so it ends a frame before the next piece starts; the tie must still join.
/// </summary>
public sealed class TieOffGridTests
{
    // beat 0.0133 is 586.53 frames at 44100 frames a beat and 106.4 frames at 8000: both pieces lose a part of a frame, so the first ends one frame early
    private const double Late = 0.0133, FirstLength = 4 - Late, WholeLength = 8 - Late;

    private static object[] Whole(double beat, double beats) => [new { bar = 1, beat, beats, pitch = 48, velocity = 100 }];

    private static object[] Tied(double beat, double beats, bool tie = true) =>
        tie
            ? [new { bar = 1, beat, beats = 4 - beat, pitch = 48, velocity = 100 }, new { bar = 2, beat = 0.0, beats = beats - (4 - beat), pitch = 48, velocity = 100, tie = true }]
            : [new { bar = 1, beat, beats = 4 - beat, pitch = 48, velocity = 100 }, new { bar = 2, beat = 0.0, beats = beats - (4 - beat), pitch = 48, velocity = 100 }];

    private static async Task<byte[]> RenderSynthOne(object[] notes, int version = AmpleVersions.Current, string? ties = null, int? blockVersion = null)
    {
        const int rate = 44100;
        BlockNode block = new() { Type = "synth", Name = "voice", AmpleVersion = blockVersion };
        foreach ((string name, string value) in new[] { ("wave", "saw"), ("attack", "30"), ("decay", "200"), ("sustain", "40"), ("release", "50"), ("cutoff", "8000") })
        {
            block.Parameters.Add(new Parameter(name, value, 0));
        }

        if (ties is not null) block.Parameters.Add(new Parameter("ties", ties, 0));
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], rate, rate * 4, 1, 3, new HashSet<int> { 1, 2, 3 }, inputs, 0, "fixture")
        {
            AmpleVersion = version,
        };
        return (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
    }

    [Fact]
    public void The_first_piece_really_ends_a_frame_before_the_bar_line()
    {
        // the case the tests below are about: without the fix the voices are not joined because the two frame numbers differ
        Assert.Equal(586, (int)((decimal)Late * 44100));
        Assert.Equal(175813, (int)((decimal)FirstLength * 44100));
        Assert.Equal(176399, 586 + 175813);
    }

    [Fact]
    public async Task Synth_one_sustains_a_tie_whose_first_piece_starts_off_the_grid()
    {
        byte[] whole = await RenderSynthOne(Whole(Late, WholeLength));
        Assert.Equal(whole, await RenderSynthOne(Tied(Late, WholeLength)));
        Assert.NotEqual(whole, await RenderSynthOne(Tied(Late, WholeLength, tie: false)));   // a second strike is seen in the bytes
    }

    // review of #2026 (P1): 0.1.32 joined a synth piece only on the exact frame (Synth.cs of ample-v0.1.32, line 190), so an ample 1 song, and an ample 2 song
    // that says ties ample-legacy-v0.1.32 (its migration), strikes the off-grid piece again, as two notes do; on the grid all of them sustain
    [Fact]
    public async Task An_ample_1_synth_strikes_an_off_grid_tied_piece_again_as_0_1_32_and_its_migration_does_too()
    {
        byte[] struck = await RenderSynthOne(Tied(Late, WholeLength, tie: false), version: 1);
        Assert.Equal(struck, await RenderSynthOne(Tied(Late, WholeLength), version: 1));
        Assert.Equal(struck, await RenderSynthOne(Tied(Late, WholeLength), version: 2, ties: TieJoin.Legacy));
        Assert.Equal(await RenderSynthOne(Whole(Late, WholeLength)), await RenderSynthOne(Tied(Late, WholeLength), version: 2, ties: "join"));
        Assert.Equal(await RenderSynthOne(Whole(1, 6), version: 1), await RenderSynthOne(Tied(1, 6), version: 1));   // on the grid 0.1.32 joined too
        Assert.Equal(await RenderSynthOne(Whole(1, 6)), await RenderSynthOne(Tied(1, 6), version: 2, ties: TieJoin.Legacy));
    }

    [Fact]
    public void The_join_frames_follow_the_version_and_the_ties_word()
    {
        Assert.Equal(0, TieJoin.FramesOf(null, 1));
        Assert.Equal(TieJoin.Frames, TieJoin.FramesOf(null, 2));
        Assert.Equal(0, TieJoin.FramesOf(TieJoin.Legacy, 2));
        Assert.Equal(0, TieJoin.FramesOf("\"" + TieJoin.Legacy + "\"", 2));
        Assert.Equal(TieJoin.Frames, TieJoin.FramesOf("join", 1));
        Assert.Equal(0, TieJoin.FramesOf("restrike", 2));
    }

    [Fact]
    public void An_ample_1_synth_that_a_tie_can_reach_migrates_with_the_legacy_word_and_one_without_ties_without_a_word()
    {
        static string Song(int version, string notes, string extra = "") =>
            $"composition \"t\" {{ ample {version}  tempo 120  master-seed 1 }}\n\nmidi-clip c {{\n  notes {notes}\n}}\n\n"
            + $"synth lead {{\n{extra}  wave saw\n  from c.notes -> notes\n}}\n";
        Assert.Equal(Song(2, "1:2:4:60:100", "  ties " + TieJoin.Legacy + "\n"), AmpleMigration.Plan(Song(1, "1:2:4:60:100"), EngineRig.Spec, to: 2).Text);
        Assert.Equal(Song(2, "1:0:2:60:100"), AmpleMigration.Plan(Song(1, "1:0:2:60:100"), EngineRig.Spec, to: 2).Text);
        // pieces written with their tie id (how a cut note is saved) can tie too, although no note runs past a bar line
        const string marked = "\"1:0.01:3.99:48:100;tie=1 2:0:4:48:100;tie=1\"";
        Assert.Equal(Song(2, marked, "  ties " + TieJoin.Legacy + "\n"), AmpleMigration.Plan(Song(1, marked), EngineRig.Spec, to: 2).Text);
        BlockNode built = AmpleVersions.ForBuild(EngineRig.Parse(Song(1, "1:2:4:60:100"))).Blocks.Single(b => b.Name == "lead");
        Assert.Equal(TieJoin.Legacy, built.Parameters.Single(p => p.Name == "ties").Value);
    }

    [Fact]
    public async Task Synth_one_still_sustains_a_tie_on_the_grid()
    {
        Assert.Equal(await RenderSynthOne(Whole(1, 6)), await RenderSynthOne(Tied(1, 6)));
    }

    [Fact]
    public async Task Synth_two_sustains_a_tie_whose_first_piece_starts_off_the_grid()
    {
        // 8000 frames a beat: 0.0133 beat is 106.4 frames, 3.9867 beats 31893.6
        byte[] whole = await NoteExpressionPinTests.RenderSynth(NoteExpressionPinTests.Plain, Whole(Late, WholeLength));
        Assert.Equal(whole, await NoteExpressionPinTests.RenderSynth(NoteExpressionPinTests.Plain, Tied(Late, WholeLength)));
        Assert.NotEqual(whole, await NoteExpressionPinTests.RenderSynth(NoteExpressionPinTests.Plain, Tied(Late, WholeLength, tie: false)));
    }

    [Fact]
    public void Synth_voices_join_an_off_grid_tie_in_every_start_mode_only_in_ample_2()
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { notes = Tied(Late, WholeLength) });
        Assert.Single(SynthRenderer.VoicesOf(json, 1, 3, 176400, 4m, 44100, TieJoin.Frames).Voices);
        Assert.Single(SynthRenderer.VoicesOf(json, 1, 3, 176400, 4m, 44100, TieJoin.Frames, nearest: true).Voices);
        Assert.Single(SynthRenderer.VoicesOf(json, 1, 3, 176400, 4m, 44100, TieJoin.Frames, nearest: true, exactSamplesPerBar: 176400.4).Voices);
        Assert.Equal(2, SynthRenderer.VoicesOf(JsonSerializer.SerializeToUtf8Bytes(new { notes = Tied(Late, WholeLength, tie: false) }), 1, 3, 176400, 4m, 44100, TieJoin.Frames).Voices.Count);
        Assert.Equal(2, SynthRenderer.VoicesOf(json, 1, 3, 176400, 4m, 44100, TieJoin.FramesOf(null, 1)).Voices.Count);   // ample 1: the exact frame, as 0.1.32
    }

    [Fact]
    public void Synth_voices_join_a_tie_on_beat_four_when_the_bar_does_not_split_into_whole_beats()
    {
        // tempo 128 at 44.1 kHz: 82687 frames a bar; beat 3 is 62015.25 and one beat 20671.75 frames, so the piece ends a frame early on the grid too
        object[] notes = [new { bar = 1, beat = 3.0, beats = 1.0, pitch = 48, velocity = 100 }, new { bar = 2, beat = 0.0, beats = 2.0, pitch = 48, velocity = 100, tie = true }];
        Assert.Equal(82686, (int)(3m * 82687 / 4) + (int)(1m * 82687 / 4));
        Assert.Single(SynthRenderer.VoicesOf(JsonSerializer.SerializeToUtf8Bytes(new { notes }), 1, 3, 82687, 4m, 44100, TieJoin.Frames).Voices);
    }

    [Fact]
    public void A_tied_slide_piece_that_starts_a_frame_late_goes_on_with_its_path()
    {
        object[] notes =
        [
            new { bar = 1, beat = 0.0, beats = 4.0, pitch = 48, velocity = 100 },
            new { bar = 1, beat = Late, beats = 4 - Late, pitch = 55, velocity = 100, slide = true },
            new { bar = 2, beat = 0.0, beats = 1.0, pitch = 55, velocity = 100, slide = true, tie = true },
        ];
        var (_, paths) = SynthRenderer.VoicesOf(JsonSerializer.SerializeToUtf8Bytes(new { notes }), 1, 3, 176400, 4m, 44100, TieJoin.Frames);
        Assert.Single(Assert.Single(paths.Values));
        var (_, old) = SynthRenderer.VoicesOf(JsonSerializer.SerializeToUtf8Bytes(new { notes }), 1, 3, 176400, 4m, 44100, TieJoin.FramesOf(null, 1));
        Assert.Equal(2, Assert.Single(old.Values).Count);   // ample 1: a second path piece, as 0.1.32
    }

    // review of #2031: the streaming twin and the segment planner ask the same rule as the build (TieJoin.FramesOf of the block), so an ample 1 synth strikes an
    // off-grid tied piece again there too, and a module synth of ample 2 in an ample 1 song holds it; these fail with the gate taken out of either
    private static int[] Streamed(object[] notes, int songVersion, int? blockVersion = null)
    {
        BlockNode block = new() { Type = "synth", Name = "voice", AmpleVersion = blockVersion };
        foreach ((string name, string value) in new[] { ("wave", "saw"), ("attack", "30"), ("decay", "200"), ("sustain", "40"), ("release", "50"), ("cutoff", "8000") })
        {
            block.Parameters.Add(new Parameter(name, value, 0));
        }

        Ample.Audio.Streaming.IStreamingInstrument twin = Ample.Audio.Streaming.StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"],
            JsonSerializer.SerializeToUtf8Bytes(new { notes }), new Ample.Audio.Streaming.StreamTiming(1, 176400, 44100, 44100, 4, songVersion, false, false), 3, 1, "fixture")!;
        int[] buffer = new int[2 * 3 * 176400];
        twin.Render(buffer, 3 * 176400, 2);
        return buffer;
    }

    [Fact]
    public void The_streaming_synth_strikes_an_off_grid_tied_piece_again_in_ample_1_and_holds_it_in_ample_2()
    {
        Assert.Equal(Streamed(Tied(Late, WholeLength, tie: false), 1), Streamed(Tied(Late, WholeLength), 1));
        Assert.Equal(Streamed(Whole(Late, WholeLength), 2), Streamed(Tied(Late, WholeLength), 2));
        Assert.Equal(Streamed(Whole(Late, WholeLength), 2), Streamed(Tied(Late, WholeLength), 1, blockVersion: 2));   // a module synth of ample 2
    }

    // VM run of #2031, mutation 2: the build reads the tie frames by the block's own version (a module file keeps its version), not by the song's.
    // Hand-worked: the first piece starts at 0.0133 * 44100 = 586.53 -> 586 and lasts 3.9867 * 44100 = 175813.47 -> 175813 frames, so it ends at 176399,
    // a frame before bar 2 (176400). An ample 2 block allows 2 frames (one voice), an ample 1 block only the exact frame (two voices), whatever the song says.
    [Theory]
    [InlineData(1, 2, 1)]   // a module synth of ample 2 in an ample 1 song holds the note
    [InlineData(2, 1, 2)]   // a module synth of ample 1 in an ample 2 song strikes it again, as 0.1.32
    public async Task A_module_synth_joins_an_off_grid_tie_by_its_own_version_not_the_songs(int songVersion, int blockVersion, int voices)
    {
        Assert.Equal(176399, (int)(Late * 44100) + (int)(FirstLength * 44100));
        BlockNode block = new() { Type = "synth", Name = "voice", AmpleVersion = blockVersion };
        Assert.Equal(blockVersion >= 2 ? TieJoin.Frames : 0, TieJoin.BlockFrames(block, songVersion));
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { notes = Tied(Late, WholeLength) });
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], 44100, 176400, 1, 3, new HashSet<int> { 1, 2, 3 },
            new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["notes"] = json }, 0, "fixture")
        { AmpleVersion = songVersion };
        Assert.Equal(voices, SynthRenderer.VoicesOf(json, 1, 3, 176400, 4m, 44100, TieJoin.FramesOf(request)).Voices.Count);

        // the build itself (SynthRenderer asks TieJoin.FramesOf of the request): the same samples as the block that says the word of its version
        byte[] built = await RenderSynthOne(Tied(Late, WholeLength), songVersion, blockVersion: blockVersion);
        byte[] join = await RenderSynthOne(Tied(Late, WholeLength), songVersion, "join", blockVersion);
        byte[] restrike = await RenderSynthOne(Tied(Late, WholeLength), songVersion, "restrike", blockVersion);
        Assert.NotEqual(join, restrike);
        Assert.Equal(voices == 1 ? join : restrike, built);
    }

    [Fact]
    public void The_segment_planner_sees_the_voices_of_the_build_in_ample_1_and_ample_2()
    {
        static int Voices(int version)
        {
            string song = $"composition \"t\" {{ ample {version}  tempo 120  master-seed 1 }}\n\nmidi-clip c at 1 for 3 {{\n  notes \"1:0:1:48:100\"\n}}\n\n"
                + "synth s at 1 for 3 {\n  wave saw\n  from c.notes -> notes\n}\n";
            AmpleDocument doc = EngineRig.Parse(song);
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["c"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = Tied(Late, WholeLength) }) };
            return new Planner(EngineRig.Spec, doc, notes, 3, PulseSegmentPlannerTests.FromStart).SynthVoicesOf(doc.Blocks.Single(b => b.Name == "s")).Count;
        }

        Assert.Equal(2, Voices(1));
        Assert.Equal(1, Voices(2));
    }

    // the planner hands its streaming twins the song's stated version, as Build hands it to a renderer (before ample 3 they all read the current one,
    // so an ample 1 synth joined an off-grid tie in Pulse that Build struck again)
    [Theory]
    [InlineData("ample 1  ", 1)]
    [InlineData("ample 2  ", 2)]
    [InlineData("", 1)]
    public void The_segment_planner_gives_the_twins_the_songs_version(string stated, int expected)
    {
        string song = $"composition \"t\" {{ {stated}tempo 120  master-seed 1 }}\n\nmidi-clip c at 1 for 3 {{\n  notes \"1:0:1:48:100\"\n}}\n\n"
            + "synth s at 1 for 3 {\n  wave saw\n  from c.notes -> notes\n}\n";
        AmpleDocument doc = EngineRig.Parse(song);
        Planner planner = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), 3, PulseSegmentPlannerTests.FromStart);
        Assert.Equal(expected, planner.Timing(1, 3).AmpleVersion);
    }

    [Fact]
    public void Note_events_join_an_off_grid_tie()
    {
        BlockNode block = new() { Type = "synth", Name = "voice" };
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = Tied(Late, WholeLength) }) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], 44100, 176400, 1, 3, new HashSet<int> { 1, 2, 3 }, inputs, 0, "fixture");
        Assert.Single(NoteEvents.Of(request, 3 * 176400), e => e.On);
    }
}
