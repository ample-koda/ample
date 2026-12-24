using Ample.Audio.Engine;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

public sealed class MigrationSoundInfoTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static readonly SoundChange Rule = SoundChanges.All.Single(c => c.Key == "AmpleVersions.FloatByTypeFrom");

    [Fact]
    public void The_heading_says_plainly_when_nothing_changes_and_counts_the_blocks_otherwise()
    {
        Assert.Equal("No sound changes: the song sounds the same in ample 4.", MigrationSoundInfo.Heading([], 4));
        SoundChangeHit eq = new("fx", 9, true, "Its input duo is 16 bit.");
        Assert.Equal("1 block will sound different in ample 4.", MigrationSoundInfo.Heading([(Rule, eq)], 4));
        SoundChangeHit loose = new("loose", 14, false, "Its input ? could not be followed.");
        Assert.Equal("2 blocks will or may sound different in ample 4.", MigrationSoundInfo.Heading([(Rule, eq), (Rule, loose)], 4));
    }

    [Fact]
    public void Migrate_asks_first_only_when_a_ticked_block_was_not_in_the_full_analysis()
    {
        HashSet<string> none = [], fx = ["fx"], both = ["fx", "pad"];
        Assert.False(MigrationSoundInfo.Warns(none, null));   // keeping every old sound needs no analysis
        Assert.True(MigrationSoundInfo.Warns(fx, null));
        Assert.False(MigrationSoundInfo.Warns(fx, both));   // the analysis with every listed block covers it
        Assert.True(MigrationSoundInfo.Warns(both, fx));
    }

    [Theory]
    [InlineData(5, 9, 100, 5, 9)]
    [InlineData(9, 5, 100, 5, 9)]   // dragged to the left
    [InlineData(10, 80, 100, 10, 41)]   // at most 32 bars
    [InlineData(50, 1, 100, 19, 50)]
    [InlineData(3, 200, 20, 3, 20)]   // not past the song
    [InlineData(0, 4, 20, 1, 4)]
    public void A_drag_on_the_strip_gives_at_most_32_bars_inside_the_song(int anchor, int bar, int bars, int from, int to)
    {
        Assert.Equal((from, to), MigrationSoundInfo.Drag(anchor, bar, bars));
    }

    [Fact]
    public void Where_names_the_runs_of_bars_that_differ()
    {
        double inf = double.NegativeInfinity;
        Assert.Equal("Different in bars 9-10, 12.", MigrationSoundInfo.Where([-40, -30, inf, -60], 9));
        Assert.Equal("Different in bar 3.", MigrationSoundInfo.Where([inf, inf, -50], 1));
        Assert.Equal("No difference in bars 1-3.", MigrationSoundInfo.Where([inf, -130, inf], 1));   // below the floor is rounding
    }

    [Fact]
    public void The_whole_song_row_names_the_bars_of_the_song_not_the_measured_bars()
    {
        Assert.Equal("Whole song (bars 1-32 and its tail)", MigrationSoundInfo.WholeSong(32, 46));   // the renders ran 14 bars past the song
        Assert.Equal("Whole song (bars 1-32)", MigrationSoundInfo.WholeSong(32, 32));
        Assert.Equal("Whole song (bars 1-32)", MigrationSoundInfo.WholeSong(32, 30));
        Assert.Equal("Whole song (bars 1-1)", MigrationSoundInfo.WholeSong(0, 0));
    }

    [Fact]
    public void A_block_of_a_choice_rule_keeps_its_old_sound_unless_it_is_ticked()
    {
        Assert.Equal(SoundChangeKind.Choice, Rule.Kind);
        SoundChange plain = Rule with { Kind = SoundChangeKind.Changes };
        (SoundChange, SoundChangeHit)[] rows = [(Rule, new("fx", 9, true, "x")), (plain, new("other", 12, true, "y")), (Rule, new("fx", 9, true, "z"))];
        Assert.Equal(["fx"], MigrationSoundInfo.Choosable(rows));
        Assert.Equal("Each block keeps its old sound unless New sound is chosen for it.", MigrationSoundInfo.ChoiceLine(rows, choose: true));
        Assert.Equal("Every block keeps the old sound.", MigrationSoundInfo.ChoiceLine(rows, choose: false));
        Assert.Null(MigrationSoundInfo.ChoiceLine([(plain, new("other", 12, true, "y"))], choose: true));
    }

    [Fact]
    public void A_row_names_the_block_its_line_the_verdict_and_why()
    {
        (string block, string verdict, string text) = MigrationSoundInfo.Cells((Rule, new SoundChangeHit("fx", 9, true, "Its input duo is 16 bit.")));
        Assert.Equal("fx (line 9)", block);
        Assert.Equal("will change", verdict);
        Assert.Contains("Its input duo is 16 bit.", text, StringComparison.Ordinal);
        Assert.Contains("Why: " + Rule.Why, text, StringComparison.Ordinal);
        Assert.Equal("may change", MigrationSoundInfo.Cells((Rule, new SoundChangeHit("x", 1, false, "?"))).Verdict);
    }

    [Theory]
    [InlineData("1", "8", 1, 8, null)]
    [InlineData("5", "36", 5, 36, null)]   // 32 bars
    [InlineData("5", "37", 0, 0, "At most 32 bars.")]
    [InlineData("0", "8", 0, 0, "The first bar is a whole number from 1.")]
    [InlineData("x", "8", 0, 0, "The first bar is a whole number from 1.")]
    [InlineData("9", "8", 0, 0, "The last bar is a whole number, not before the first.")]
    [InlineData("1", "99999999999999999999", 0, 0, "The last bar is a whole number, not before the first.")]
    public void The_bars_are_one_to_eight_by_default_and_at_most_32(string from, string to, int first, int last, string? error)
    {
        Assert.Equal((first, last, error), MigrationSoundInfo.Bars(from, to));
    }

    [Fact]
    public void The_master_gets_the_bars_as_slice_lines_and_old_slice_lines_are_replaced()
    {
        string text = "composition \"x\" { ample 3 }\r\nsynth s {\r\n  wave saw\r\n}\r\nmaster final {\r\n  slice_from 3\r\n  from s.audio -> audio\r\n}\r\n";
        BlockNode master = Parse(text).Blocks.Single(b => b.Type == "master");
        string? sliced = MigrationSoundInfo.Sliced(text, master, 2, 9);
        Assert.Equal("composition \"x\" { ample 3 }\r\nsynth s {\r\n  wave saw\r\n}\r\nmaster final {\r\n  slice_from 2\r\n  slice_to 9\r\n  from s.audio -> audio\r\n}\r\n", sliced);
    }

    [Fact]
    public void A_song_that_no_longer_matches_its_parse_is_not_cut()
    {
        string text = "synth s {\n  wave saw\n}\nmaster final {\n  from s.audio -> audio\n}\n";
        BlockNode master = Parse(text).Blocks.Single(b => b.Type == "master");
        Assert.Null(MigrationSoundInfo.Sliced("synth s {\n  wave saw\n}\n", master, 1, 8));   // the master's line is gone
        Assert.Null(MigrationSoundInfo.Sliced(text.Replace("master final {", "master final", StringComparison.Ordinal), master, 1, 8));
    }

    [Fact]
    public void The_difference_line_gives_peak_and_rms_or_says_there_is_none()
    {
        Assert.Equal("No comparison", MigrationSoundInfo.DifferenceText(null));
        Assert.Equal("Difference: peak -60.0 dBFS, RMS -inf dBFS",
            MigrationSoundInfo.DifferenceText(new FloatMigrationReport.Difference(-60, double.NegativeInfinity, 10)));
    }

    [Theory]
    [InlineData(double.NegativeInfinity, DifferenceLevel.None)]
    [InlineData(-120.0, DifferenceLevel.None)]
    [InlineData(-119.9, DifferenceLevel.Rounding)]
    [InlineData(-84.0, DifferenceLevel.Rounding)]   // two 16-bit steps
    [InlineData(-83.9, DifferenceLevel.Quiet)]
    [InlineData(-60.0, DifferenceLevel.Quiet)]
    [InlineData(-59.9, DifferenceLevel.Audible)]
    public void A_difference_is_rounding_quiet_or_may_be_audible_by_its_peak(double peakDb, DifferenceLevel level)
    {
        Assert.Equal(level, MigrationSoundInfo.Level(peakDb));
    }

    [Fact]
    public void A_click_on_a_lit_bar_picks_its_run_of_at_most_32_bars()
    {
        double? inf = double.NegativeInfinity;
        double?[] bars = [inf, -40, -50, inf, null, -30];
        Assert.Equal((2, 3), MigrationSoundInfo.RunAt(bars, 3));
        Assert.Equal((6, 6), MigrationSoundInfo.RunAt(bars, 6));
        Assert.Null(MigrationSoundInfo.RunAt(bars, 1));   // the same there
        Assert.Null(MigrationSoundInfo.RunAt(bars, 5));   // not compared
        double?[] long100 = [.. Enumerable.Repeat<double?>(-40, 100)];
        Assert.Equal((1, 32), MigrationSoundInfo.RunAt(long100, 3));
        Assert.Equal((34, 65), MigrationSoundInfo.RunAt(long100, 50));   // around the bar clicked
        Assert.Equal((69, 100), MigrationSoundInfo.RunAt(long100, 99));
    }

    [Fact]
    public void A_row_shows_its_short_line_first_and_the_analysis_says_what_it_compares()
    {
        Assert.Equal("Float take instead of a 16-bit take", MigrationSoundInfo.Summary((Rule, new("fx", 9, true, "x"))));
        Assert.Contains("x", MigrationSoundInfo.Details((Rule, new("fx", 9, true, "x"))), StringComparison.Ordinal);
        Assert.Equal("Compared: every listed block with the new sound (no block is set to New sound).", MigrationSoundInfo.Comparison(new HashSet<string>()));
        Assert.Equal("Compared: your choices, new sound for a, b; the others keep the old sound.", MigrationSoundInfo.Comparison(new HashSet<string> { "b", "a" }));
    }

    [Fact]
    public void A_sound_choice_shows_the_text_it_writes_for_both_choices()
    {
        const string Song = "composition \"s\" { ample 3  tempo 120  master-seed 7 }\nvolume v {\n  gain auto (1:-3, 5:-6)\n}\n";
        SoundChange rule = SoundChanges.All.Single(c => c.Key == "AmpleVersions.CurveCallSpaceFrom");
        (SoundChange, SoundChangeHit) row = SoundChanges.Rows(Parse(Song), 4).Single(r => r.Change == rule);
        IReadOnlyList<string> lines = MigrationSoundInfo.EditLines(AmpleMigration.ChoiceDiffs(Song, Spec), row);
        Assert.Equal(
            ["Keep old sound:", "     3 +   curve-calls ample-legacy-v0.3.0", "New sound:", "     3 -   gain auto (1:-3, 5:-6)", "     3 +   gain auto(1:-3, 5:-6)"],
            lines);
        Assert.Empty(MigrationSoundInfo.EditLines(null, row));   // no text change known: nothing is shown
    }

    [Fact]
    public void A_clip_level_with_decimals_asks_with_both_levels_and_is_compared_at_the_block_that_skipped_it()
    {
        const string Song = "composition \"s\" { ample 3  tempo 120  master-seed 7 }\nmidi-clip tune {\n  notes \"1:0:4:60:100\"\n  volume -3.5\n}\n"
            + "piano p {\n  from tune.notes -> notes\n}\ngm keys {\n  from tune.notes -> notes\n}\n";
        AmpleDocument doc = Parse(Song);
        (SoundChange, SoundChangeHit Hit) row = SoundChanges.Rows(doc, 4).Single(r => r.Change.Key == "ClipLevels.ExactFrom");
        Assert.Contains("0 dB in ample 3, -3.5 dB as written, so 3.5 dB softer", MigrationSoundInfo.Details(row), StringComparison.Ordinal);
        Assert.Equal(
            ["Keep old sound:", "     3 +   level-decimals ample-legacy-v0.3.1", "New sound:", "  the text stays as it is"],
            MigrationSoundInfo.EditLines(AmpleMigration.ChoiceDiffs(Song, Spec), row));
        Assert.Equal("keys", MigrationSoundInfo.HeardAt(doc, "tune"));   // the take of a clip is notes, no sound
        Assert.Equal("p", MigrationSoundInfo.HeardAt(doc, "p"));
    }

    [Fact]
    public void The_detail_rows_of_an_ample_4_song_show_a_spaced_curve_as_a_curve()
    {
        string song = "composition \"s\" { ample 4  tempo 120  master-seed 7 }\nfilter f {\n  cutoff auto (1:200, 2:900)\n}\n";
        Assert.Contains(PlaylistDetailRows.For(Parse(song), "f", null), r => r.Kind == PlaylistDetailKind.Curve && r.Parameter == "cutoff");
        Assert.DoesNotContain(PlaylistDetailRows.For(Parse(song.Replace("ample 4", "ample 3", StringComparison.Ordinal)), "f", null), r => r.Kind == PlaylistDetailKind.Curve);
    }
}
