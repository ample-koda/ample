using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Tests.Instruments;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A tied slide over a bar line whose first piece starts off the frame grid (it ends a frame before the bar line) goes on with its path in ample 2, in the
/// synth, the sample sets and the SoundFont players (gm, midi-render); ample 1 and the legacy word keep the exact frame of 0.1.32. A sample-set bass with
/// slides holds a tied note in ample 2 and strikes it again in ample 1 (follow-ups of #2031).
/// </summary>
public sealed class TieSlideTests : IDisposable
{
    private const double Late = 0.0133;

    private readonly string folder = Directory.CreateTempSubdirectory("ample-tie-slide-").FullName;

    public TieSlideTests()
    {
        File.WriteAllBytes(Path.Combine(folder, "rich.sf2"), Sf2Songs.Rich());
    }

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // a short note, a slide from 0.0133 beat to the bar line (it ends a frame early) and its tied piece after the bar line
    private static object[] SlideNotes() =>
    [
        new { bar = 1, beat = 0.0, beats = 1.0, pitch = 48, velocity = 100 },
        new { bar = 1, beat = Late, beats = 4 - Late, pitch = 55, velocity = 100, slide = true },
        new { bar = 2, beat = 0.0, beats = 1.0, pitch = 55, velocity = 100, slide = true, tie = true },
    ];

    [Fact]
    public void The_synth_takes_an_off_grid_tied_slide_piece_in_ample_2_and_drops_it_in_ample_1_as_0_1_32()
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { notes = SlideNotes() });
        var (_, two) = SynthRenderer.VoicesOf(json, 1, 3, 176400, 4m, 44100, TieJoin.Frames);
        Assert.Equal((586, 176400 + 44100), (Assert.Single(Assert.Single(two.Values)).Start, Assert.Single(two.Values)[0].End));
        var (_, one) = SynthRenderer.VoicesOf(json, 1, 3, 176400, 4m, 44100, TieJoin.FramesOf(null, 1));
        Assert.Equal(176399, Assert.Single(Assert.Single(one.Values)).End);   // the voice ended a frame before the piece: 0.1.32 found no voice for it
    }

    [Fact]
    public void A_sample_set_plan_joins_an_off_grid_tied_slide_piece_only_when_it_joins_ties()
    {
        SampleNoteExpression Note(int start, int held, int pitch, bool slide = false, bool tied = false) => new(start, held, pitch, 100, 0, 0, 0, -1, 100, slide, tied, 0);
        SampleNoteExpression[] notes = [Note(0, 1000, 48), Note(5, 9994, 55, slide: true), Note(10000, 3000, 55, slide: true, tied: true)];
        var two = SampleNoteExpression.Plan(notes, 8000, joinTies: true);
        Assert.Equal((5, 13000), (Assert.Single(Assert.Single(two.Paths.Values)).Start, Assert.Single(two.Paths.Values)[0].End));
        Assert.Equal(13000, Assert.Single(two.Voices).Held);
        var one = SampleNoteExpression.Plan(notes, 8000);
        Assert.Equal(9999, Assert.Single(Assert.Single(one.Paths.Values)).End);
    }

    private RenderRequest Gm(int version, string? ties = null)
    {
        BlockNode block = Sf2VoiceTests.Block("gm", "file rich.sf2|program 5" + (ties is null ? string.Empty : "|ties " + ties));
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = SlideNotes() }) };
        return new RenderRequest(block, EngineRig.Spec.Templates["gm"], 44100, 88200, 1, 3, new HashSet<int> { 1, 2, 3 }, inputs, 7, folder) { AmpleVersion = version };
    }

    [Fact]
    public void A_gm_block_of_ample_2_takes_an_off_grid_tied_slide_piece_and_ample_1_or_the_legacy_word_keeps_0_1_32()
    {
        IReadOnlyList<(int Start, int End, int Pitch)> PathOf(RenderRequest r) =>
            Assert.Single(SampledInstruments.Gm.PlanOf(r, CancellationToken.None).Notes.Where(n => n.Pitch == 48).Select(n => n.SlidePath).Distinct())!;
        Assert.Equal((293, 88200 + 22050), (Assert.Single(PathOf(Gm(2))).Start, PathOf(Gm(2))[0].End));
        Assert.Equal(88199, Assert.Single(PathOf(Gm(1))).End);
        Assert.Equal(88199, Assert.Single(PathOf(Gm(2, TieJoin.Legacy))).End);
        Assert.Contains("A slide note has no active voice and is silent.", SampledInstruments.Gm.PlanOf(Gm(1), CancellationToken.None).Warnings);
    }

    private static RenderRequest Bass(BlockNode block, object[] notes, int version, string root) =>
        new(block, EngineRig.Spec.Templates["bass"], 8000, 16000, 1, 3, new HashSet<int> { 1, 2, 3 },
            new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) }, 5, root)
        { AmpleVersion = version };

    [Theory]
    [InlineData(2.0)]
    [InlineData(Late)]
    public void A_sample_set_bass_with_slides_holds_a_tied_note_in_ample_2_and_strikes_it_again_in_ample_1(double beat)
    {
        string set = Path.Combine(folder, "samples", "bass");
        Directory.CreateDirectory(set);
        short[] tone = [.. Enumerable.Range(0, 32000).Select(i => (short)(8000 * Math.Sin(i / 9.0)))];
        File.WriteAllBytes(Path.Combine(set, "c2.wav"), Wav.Encode(tone, 8000));
        object[] notes =
        [
            new { bar = 1, beat, beats = 4 - beat, pitch = 48, velocity = 100 },
            new { bar = 2, beat = 0.0, beats = 2.0, pitch = 48, velocity = 100, tie = true },
            new { bar = 2, beat = 1.0, beats = 1.0, pitch = 50, velocity = 100, slide = true },
        ];
        int Hits(string? ties, int version)
        {
            BlockNode block = new() { Type = "bass", Name = "low" };
            block.Parameters.Add(new Parameter("set", "samples/bass", 0));
            if (ties is not null) block.Parameters.Add(new Parameter("ties", ties, 0));
            SampledInstruments.HitSink sink = new(null);
            SampledInstruments.BassInto(Bass(block, notes, version, folder), "samples/bass", sink);
            return sink.Hits.Count;
        }

        Assert.Equal(1, Hits(null, 2));
        Assert.Equal(2, Hits(null, 1));
        Assert.Equal(2, Hits("restrike", 2));
    }

    // the step to ample 3 writes math ample-legacy-v0.2.2 into the block (the old song keeps the platform maths, #2515); an added line goes right after the header,
    // so the line of the later step comes first
    private static readonly string LegacyMath = "  math " + MathReading.Legacy + "\n";

    private static string Song(int version, string type, string notes, string extra = "") =>
        $"composition \"t\" {{ ample {version}{(version >= 3 ? "  takes 16" : "")}  tempo 120  master-seed 1 }}\n\nmidi-clip c {{\n  notes {notes}\n}}\n\n"
        + $"{type} x {{\n{extra}  from c.notes -> notes\n}}\n";

    [Theory]
    [InlineData("synth", "ample-legacy-v0.1.32")]
    [InlineData("gm", "ample-legacy-v0.1.32")]
    [InlineData("midi-render", "ample-legacy-v0.1.32")]
    public void The_exact_frame_word_is_written_only_where_a_tie_from_after_beat_1_can_reach(string type, string word)
    {
        const string fromBeatOne = "\"1:0:6:60:100\"", fromBeatThree = "\"1:2:4:60:100\"", saved = "\"1:0:4:60:100;tie=1 2:0:2:60:100;tie=1\"";
        Assert.Equal(Song(2, type, fromBeatOne), AmpleMigration.Plan(Song(1, type, fromBeatOne), EngineRig.Spec, to: 2).Text);   // ends on the bar line at any rate
        Assert.Equal(Song(2, type, saved), AmpleMigration.Plan(Song(1, type, saved), EngineRig.Spec, to: 2).Text);
        Assert.Equal(Song(2, type, fromBeatThree, $"  ties {word}\n"), AmpleMigration.Plan(Song(1, type, fromBeatThree), EngineRig.Spec, to: 2).Text);
    }

    [Theory]
    [InlineData("piano")]
    [InlineData("bass")]
    public void A_block_that_struck_every_tied_piece_gets_ties_restrike_also_for_a_tie_from_beat_1(string type)
    {
        const string fromBeatOne = "\"1:0:6:60:100\"";
        Assert.Equal(Song(2, type, fromBeatOne, "  ties restrike\n"), AmpleMigration.Plan(Song(1, type, fromBeatOne), EngineRig.Spec, to: 2).Text);
        // straight to ample 3: the ties step still runs on the way, and the math step of ample 3 writes its line above it
        Assert.Equal(Song(3, type, fromBeatOne, LegacyMath + "  ties restrike\n"), AmpleMigration.Plan(Song(1, type, fromBeatOne), EngineRig.Spec, to: 3).Text);
    }

    [Fact]
    public void A_tie_from_beat_1_ends_exactly_on_the_bar_line_and_one_from_beat_3_does_not_at_128_bpm()
    {
        // 82687 frames a bar at 128 bpm: a whole bar from beat 1 is the bar; beat 3 rounds its start and its length down apart
        Assert.Equal(82687, (int)(0m * 82687 / 4) + (int)(4m * 82687 / 4));
        Assert.Equal(82686, (int)(3m * 82687 / 4) + (int)(1m * 82687 / 4));
    }
}
