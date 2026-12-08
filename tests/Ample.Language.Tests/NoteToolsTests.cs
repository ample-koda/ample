namespace Ample.Language.Tests;

/// <summary>The shared functions of the note tools (plan/note-tools/PLAN.md): the drums grid calls them too, so their edges are pinned here and in web/lib/test/note-tools.test.mjs.</summary>
public sealed class NoteToolsTests
{
    private static readonly int[] LandedPitches = [60, 60, 62];

    private static PipeNote Note(long at, long len, int vel = 100, string ext = "") => new(at, len, 60, vel, string.Empty, ext);

    [Fact]
    public void Unique_keeps_the_loudest_first_of_equals_with_its_marks_and_the_order()
    {
        PipeNote quiet = Note(0, 10, 50, ";pan=1"), loud = Note(0, 10, 90, ";pan=2"), alsoLoud = Note(0, 10, 90, ";pan=3"), other = Note(5, 10);
        List<PipeNote> result = NotePipeline.Unique([quiet, other, loud, alsoLoud]);
        Assert.Equal([other, loud], result);
        Assert.Empty(NotePipeline.Unique([]));
    }

    [Theory]
    [InlineData("keep", "60:100 60:80 62:100")]
    [InlineData("drop", "60:100 62:100")]
    [InlineData("next", "60:100 62:80 64:100")]
    public void ResolveCollisions_decides_per_chord_by_the_original_pitch_order(string mode, string expected)
    {
        PipeNote[] before = [Note(0, 10, 100) with { Pitch = 60 }, Note(0, 10, 80) with { Pitch = 61 }, Note(0, 10, 100) with { Pitch = 62 }];
        PipeNote[] after = [.. before.Select((n, i) => n with { Pitch = LandedPitches[i] })];
        List<PipeNote> result = NotePipeline.ResolveCollisions(before, after, 0, NoteTheory.Scales["major"], mode);
        Assert.Equal(expected, string.Join(' ', result.Select(n => $"{n.Pitch}:{n.Vel}")));
    }

    [Fact]
    public void ResolveCollisions_next_drops_a_note_that_would_pass_127()
    {
        PipeNote[] before = [Note(0, 10) with { Pitch = 126 }, Note(0, 10) with { Pitch = 127 }];
        PipeNote[] after = [.. before.Select(n => n with { Pitch = 127 })];
        Assert.Single(NotePipeline.ResolveCollisions(before, after, 0, NoteTheory.Scales["major"], "next"));
    }

    [Theory]
    [InlineData(60, 0, 1, 62)]
    [InlineData(60, 0, -1, 59)]
    [InlineData(60, 0, 7, 72)]
    [InlineData(60, 0, -7, 48)]
    [InlineData(61, 0, 1, 62)]
    [InlineData(61, 0, 0, 60)]
    [InlineData(64, 0, 3, 69)]
    public void StepPitch_moves_by_tones_of_the_scale_from_the_nearest_tone(int pitch, int root, int steps, int expected) =>
        Assert.Equal(expected, NoteTheory.StepPitch(pitch, root, NoteTheory.Scales["major"], steps));

    [Fact]
    public void Echo_in_scale_steps_moves_the_repeats_along_the_scale()
    {
        IReadOnlyList<PipeNote> repeats = NotePipeline.Echo(Note(0, 100), 100, 3, 1, 1, 2, (0, NoteTheory.Scales["major"]));
        Assert.Equal([64, 67, 71], repeats.Select(r => r.Pitch));
    }

    [Fact]
    public void Marks_are_written_in_the_order_of_the_table_and_an_unknown_mark_stays_where_it_stood()
    {
        Assert.Equal(";pan=5;chord=2;tie=7;foo=3", NoteMarks.With(";pan=5;tie=7;foo=3", "chord", "2"));
        Assert.Equal(";pan=5;tie=7;foo=3", NoteMarks.With(";pan=5;chord=2;tie=7;foo=3", "chord", null));
        Assert.Equal(";pan=5;foo=3", NoteMarks.ForCopy(";pan=5;tie=7;foo=3"));
        Assert.Equal(";pan=5;chord=2;foo=3", NoteMarks.ForCopy(";pan=5;chord=2;tie=7;foo=3"));
        Assert.Equal(["pan", "fine", "rel", "cut", "slide", "port", "bend", "x", "y", "pressure", "timbre", "gain", "pitchcurve", "xcurve", "ycurve", "pressurecurve", "timbrecurve", "chord", "tie"], NoteMarks.Known.Select(k => k.Key));
        Assert.True(NoteMarks.Order("tie") < NoteMarks.Order("foo"));
    }

    [Fact]
    public void Entry_rule_numbers_chords_by_start_after_the_highest_mark_and_leaves_lone_notes_alone()
    {
        PipeNote[] notes = [Note(0, 10) with { Ext = ";chord=7" }, Note(0, 10), Note(10, 10), Note(10, 10), Note(20, 10), Note(30, 10), Note(30, 10), Note(30, 10)];
        List<PipeNote> marked = NoteMarks.Assign(notes);
        Assert.Equal([7, 0, 8, 8, 0, 9, 9, 9], marked.Select(NoteMarks.ChordOf));
    }

    [Fact]
    public void Copies_of_a_chord_get_numbers_after_the_highest_one_copy_by_copy_in_the_order_of_the_chords()
    {
        Assert.Equal([3, 4, 5, 6], [NoteMarks.CopyId([1, 2], 1, 1), NoteMarks.CopyId([1, 2], 2, 1), NoteMarks.CopyId([1, 2], 1, 2), NoteMarks.CopyId([1, 2], 2, 2)]);
        Assert.Equal(8, NoteMarks.CopyId([7], 7, 1));
        Assert.Equal("c3", NoteMarks.GroupKey(Note(5, 10) with { Ext = ";chord=3" }));
        Assert.Equal("t5", NoteMarks.GroupKey(Note(5, 10)));
    }

    [Fact]
    public void Ratchet_splits_a_note_into_even_pieces_that_add_up_to_the_note()
    {
        IReadOnlyList<PipeNote> pieces = NotePipeline.Ratchet(Note(1_000_000, 10), 3, 0);
        Assert.Equal([1_000_000L, 1_000_003L, 1_000_006L], pieces.Select(p => p.At));
        Assert.Equal([3L, 3L, 4L], pieces.Select(p => p.Len));
    }

    [Fact]
    public void Ratchet_velocity_is_clamped_and_a_tie_is_dropped()
    {
        IReadOnlyList<PipeNote> pieces = NotePipeline.Ratchet(Note(0, 1000, 100, ";pan=5;tie=1000001"), 3, -60);
        Assert.Equal([100, 40, 1], pieces.Select(p => p.Vel));
        Assert.All(pieces, p => Assert.Equal(";pan=5", p.Ext));
    }

    [Fact]
    public void Ratchet_leaves_a_note_that_is_too_short_and_a_count_of_one_alone()
    {
        PipeNote tiny = Note(0, 2);
        Assert.Same(tiny, Assert.Single(NotePipeline.Ratchet(tiny, 4, 0)));
        Assert.Same(tiny, Assert.Single(NotePipeline.Ratchet(tiny, 1, 0)));
    }

    [Fact]
    public void Echo_makes_softer_later_repeats_that_never_overlap_and_stay_in_range()
    {
        PipeNote note = new(0, 5_000_000, 120, 100, string.Empty, ";tie=1000001");
        IReadOnlyList<PipeNote> repeats = NotePipeline.Echo(note, 1_000_000, 3, 3, 5, 5);
        Assert.Equal([1_000_000L, 2_000_000L, 3_000_000L], repeats.Select(r => r.At));
        Assert.All(repeats, r => Assert.Equal(1_000_000L, r.Len));
        Assert.Equal([60, 36, 22], repeats.Select(r => r.Vel));
        Assert.Equal([125, 127, 127], repeats.Select(r => r.Pitch));
        Assert.All(repeats, r => Assert.Equal(string.Empty, r.Ext));
    }

    [Fact]
    public void Echo_velocity_never_goes_below_one()
    {
        IReadOnlyList<PipeNote> repeats = NotePipeline.Echo(new PipeNote(0, 10, 60, 100, string.Empty, string.Empty), 10, 5, 0, 1, 0);
        Assert.All(repeats, r => Assert.Equal(1, r.Vel));
    }

    [Fact]
    public void StrumDelays_spreads_a_chord_evenly_from_the_first_note_to_the_last()
    {
        Assert.Equal([0L, 100L, 200L, 300L], NotePipeline.StrumDelays(4, 300, true, null, "x"));
        Assert.Equal([300L, 200L, 100L, 0L], NotePipeline.StrumDelays(4, 300, false, null, "x"));
        Assert.Equal([0L, 333L, 666L, 1000L], NotePipeline.StrumDelays(4, 1000, true, null, "x"));
        Assert.Equal([0L], NotePipeline.StrumDelays(1, 1000, true, null, "x"));
        Assert.Equal([0L, 0L], NotePipeline.StrumDelays(2, 0, true, null, "x"));
    }

    [Fact]
    public void StrumDelays_with_a_key_is_repeatable_stays_near_the_even_spread_and_never_before_the_first_note()
    {
        ulong key = NoteRandom.Explicit(5);
        long[] first = NotePipeline.StrumDelays(5, 4000, true, key, "c:0");
        Assert.Equal(first, NotePipeline.StrumDelays(5, 4000, true, key, "c:0"));
        Assert.NotEqual(first, NotePipeline.StrumDelays(5, 4000, true, NoteRandom.Explicit(6), "c:0"));
        Assert.Equal(0, first[0]);
        for (int p = 1; p < 5; p++) Assert.InRange(first[p], (1000 * p) - 250, (1000 * p) + 250);
    }

    [Theory]
    [InlineData("nearest", 61, -1)]
    [InlineData("nearest", 63, -1)]
    [InlineData("up", 61, 1)]
    [InlineData("down", 61, -1)]
    [InlineData("up", 62, 0)]
    [InlineData("down", 71, 0)]
    [InlineData("up", 58, 1)]
    public void SnapDelta_moves_a_pitch_to_the_tone_chosen_by_the_direction(string direction, int pitch, int expected) =>
        Assert.Equal(expected, NoteTheory.SnapDelta(pitch, 0, NoteTheory.Scales["major"], direction));

    [Theory]
    [InlineData(null, 5, true)]
    [InlineData("x.", 0, true)]
    [InlineData("x.", 1, false)]
    [InlineData("x.", 2, true)]
    [InlineData("..x", 5, true)]
    [InlineData("..x", 4, false)]
    public void RatchetPicks_cycles_over_the_pattern(string? pattern, int rank, bool expected) => Assert.Equal(expected, NotePipeline.RatchetPicks(pattern, rank));
    [Theory]
    [InlineData("x=100", true)]
    [InlineData("x=101", false)]
    [InlineData("y=-1", false)]
    [InlineData("pressure=100", true)]
    [InlineData("timbre=101", false)]
    [InlineData("gain=120", true)]
    [InlineData("gain=121", false)]
    [InlineData("gain=-240", true)]
    [InlineData("gain=-241", false)]
    public void The_expression_marks_have_their_ranges_in_a_compact_note(string mark, bool valid) =>
        Assert.Equal(valid, StructuredMidiNotes.TryParse("1:0:1:60:96;" + mark, 1_000_000, out _));

    [Fact]
    public void Unwritten_expression_marks_are_the_defaults_and_written_ones_are_read()
    {
        Assert.True(StructuredMidiNotes.TryParse("1:0:1:60:96 1:1:1:62:96;x=10;y=20;pressure=30;timbre=80;gain=-35", 1_000_000, out IReadOnlyList<StructuredMidiNote> notes));
        Assert.Equal((0, 0, 0, 50, 0), (notes[0].X, notes[0].Y, notes[0].Pressure, notes[0].Timbre, notes[0].Gain));
        Assert.Equal((10, 20, 30, 80, -35), (notes[1].X, notes[1].Y, notes[1].Pressure, notes[1].Timbre, notes[1].Gain));
    }
}
