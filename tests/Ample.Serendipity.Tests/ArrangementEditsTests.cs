using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Splitting and copying a clip of the arrangement, and the sections of the view block (plan/native-studio-gaps.md C4, C5).</summary>
public sealed class ArrangementEditsTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static string Song(string header) => "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + header + " {\n  notes 1:0:1:60:96\n}\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    // the header line of the block without its opening brace
    private static string HeaderAfter((string? Text, string? Error) result) => result.Text is { } t ? t.Split('\n')[2].TrimEnd('{').TrimEnd() : "ERROR: " + result.Error;

    [Theory]
    [InlineData("midi-clip c at 1 for 8", 0, 4, "midi-clip c at 1 for 3, 4 for 5")]
    [InlineData("midi-clip c at 1 for 8 as verse", 0, 2, "midi-clip c at 1 for 1 as verse, 2 for 7")]
    [InlineData("midi-clip c at 1 for 4, 9 for 4", 1, 11, "midi-clip c at 1 for 4, 9 for 2, 11 for 2")]
    [InlineData("midi-clip c at 1 for 4 bake", 0, 3, "midi-clip c at 1 for 2, 3 for 2 bake")]
    public void A_split_shortens_the_part_and_writes_the_rest_right_after_it(string header, int part, int bar, string expected)
    {
        string text = Song(header);
        Assert.Equal(expected, HeaderAfter(TimelineClipEdits.Split(Parse(text), text, "c", part, bar)));
    }

    [Theory]
    [InlineData(1)]   // the first bar: nothing before it
    [InlineData(9)]   // the bar after the clip
    [InlineData(20)]
    public void A_split_outside_the_inside_bars_of_the_clip_is_refused(int bar)
    {
        string text = Song("midi-clip c at 1 for 8");
        (string? next, string? error) = TimelineClipEdits.Split(Parse(text), text, "c", 0, bar);
        Assert.Null(next);
        Assert.Contains("inside the clip", error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_split_text_parses_to_the_two_pieces()
    {
        string text = Song("midi-clip c at 5 for 8 as verse");
        string next = TimelineClipEdits.Split(Parse(text), text, "c", 0, 9).Text!;
        BlockNode clip = Parse(next).Blocks.Single(b => b.Name == "c");
        Assert.Equal([(5, 4, "verse"), (9, 4, "")], clip.Parts.Select(p => (p.At, p.Length, p.Name)));
    }

    [Theory]
    [InlineData("midi-clip c at 1 for 4", 0, "midi-clip c at 1 for 4, 5 for 4")]
    [InlineData("midi-clip c at 1 for 4 as verse, 17 for 2", 0, "midi-clip c at 1 for 4 as verse, 5 for 4, 17 for 2")]
    [InlineData("midi-clip c at 1 for 4, 17 for 2", 1, "midi-clip c at 1 for 4, 17 for 2, 19 for 2")]
    public void A_copy_goes_right_after_the_clip(string header, int part, string expected)
    {
        string text = Song(header);
        Assert.Equal(expected, HeaderAfter(TimelineClipEdits.CopyAfter(Parse(text), text, "c", part)));
    }

    [Theory]
    [InlineData("midi-clip c at 1 for 4, 6 for 2", "lie over the clip at bar 6")]
    [InlineData("midi-clip c at 250 for 4", "end after bar 256")]
    public void A_copy_that_would_lie_over_another_clip_or_past_the_end_is_refused(string header, string why)
    {
        string text = Song(header);
        (string? next, string? error) = TimelineClipEdits.CopyAfter(Parse(text), text, "c", 0);
        Assert.Null(next);
        Assert.Contains(why, error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_split_or_copy_of_a_part_that_is_not_there_says_so()
    {
        string text = Song("midi-clip c at 1 for 4");
        Assert.Contains("no part 3", TimelineClipEdits.Split(Parse(text), text, "c", 2, 2).Error, StringComparison.Ordinal);
        Assert.Contains("no block named", TimelineClipEdits.CopyAfter(Parse(text), text, "x", 0).Error, StringComparison.Ordinal);
    }

    private const string ViewSong = "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\nmidi-clip c at 1 for 4 {\n  notes 1:0:1:60:96\n}\n\nview {\n"
        + "  section \"Intro\" at 1 for 8\n  pin c\n  group g {\n    title Beats\n    member c\n  }\n  section Drop at 33 for 32\n}\n";

    [Fact]
    public void Sections_are_read_from_the_view_block_and_not_from_inside_a_group()
    {
        Assert.Equal([new SongSection("Intro", 1, 8), new SongSection("Drop", 33, 32)], SongSections.Read(ViewSong.Split('\n')));
        Assert.Empty(SongSections.Read(Song("midi-clip c at 1 for 4").Split('\n')));
    }

    [Fact]
    public void Writing_sections_replaces_only_the_section_lines_and_keeps_the_rest_of_the_block()
    {
        (string? next, string? error) = SongSections.With(ViewSong, [new SongSection("Drop", 33, 16), new SongSection("Say \"hi\"", 9, 8)]);
        Assert.Null(error);
        Assert.Contains("view {\n  section \"Say \\\"hi\\\"\" at 9 for 8\n  section \"Drop\" at 33 for 16\n  pin c\n  group g {", next, StringComparison.Ordinal);
        Assert.DoesNotContain("Intro", next, StringComparison.Ordinal);
        Assert.Contains("  group g {\n    title Beats\n    member c\n  }", next, StringComparison.Ordinal);   // the group stays as it was
        Assert.Equal([new SongSection("Say \"hi\"", 9, 8), new SongSection("Drop", 33, 16)], SongSections.Read(next!.Split('\n')));
        Assert.DoesNotContain(Parse(next).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_song_without_a_view_block_gets_one_and_a_block_of_only_sections_goes_when_they_go()
    {
        string plain = Song("midi-clip c at 1 for 4");
        string with = SongSections.With(plain, [new SongSection("Verse", 1, 4)]).Text!;
        Assert.EndsWith("}\n\nview {\n  section \"Verse\" at 1 for 4\n}\n", with, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(with).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(plain, SongSections.With(with, []).Text);
        Assert.Equal(plain, SongSections.With(plain, []).Text);
    }

    [Fact]
    public void Crlf_songs_keep_their_line_ends()
    {
        string crlf = Song("midi-clip c at 1 for 4").Replace("\n", "\r\n", StringComparison.Ordinal);
        string with = SongSections.With(crlf, [new SongSection("A", 1, 2)]).Text!;
        Assert.DoesNotContain("\n", with.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", 1, 4, "needs a name")]
    [InlineData("A", 0, 4, "inside the bars 1 to 256")]
    [InlineData("A", 250, 8, "inside the bars 1 to 256")]
    [InlineData("A", 1, 0, "inside the bars 1 to 256")]
    public void A_wrong_section_is_refused_with_the_rule(string name, int at, int length, string why)
    {
        (string? next, string? error) = SongSections.With(Song("midi-clip c at 1 for 4"), [new SongSection(name, at, length)]);
        Assert.Null(next);
        Assert.Contains(why, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Overlapping_sections_are_refused_and_the_helpers_find_names_and_bars()
    {
        List<SongSection> list = [new("A", 1, 8), new("B", 8, 4)];
        Assert.Contains("overlap", SongSections.Problem(list), StringComparison.Ordinal);
        Assert.Null(SongSections.Problem([new("A", 1, 8), new("B", 9, 4)]));
        Assert.Equal("Section 3", SongSections.FreshName(list));
        Assert.Equal("Section 2", SongSections.FreshName([new("Section 1", 1, 1)]));
        Assert.Equal(1, SongSections.At(list, 10));
        Assert.Equal(-1, SongSections.At([new("A", 1, 8)], 9));
    }
}

/// <summary>The arithmetic of the keys of the arrangement: a clip by one bar, where a split goes, the chosen bars on the ruler.</summary>
public sealed class ArrangementKeysTests
{
    [Theory]
    [InlineData(5, 4, 1, 6)]
    [InlineData(1, 4, -1, 1)]       // not before bar 1
    [InlineData(253, 4, 1, 253)]    // not past bar 256
    public void A_clip_moves_by_one_bar_and_keeps_its_length(int at, int length, int delta, int expected) =>
        Assert.Equal((expected, length), ArrangementKeys.Moved(at, length, delta));

    [Theory]
    [InlineData(5, 4, 1, 5)]
    [InlineData(5, 1, -1, 1)]       // at least one bar
    [InlineData(250, 7, 1, 7)]      // ends by bar 256
    public void A_clip_gets_longer_or_shorter_and_keeps_its_start(int at, int length, int delta, int expected) =>
        Assert.Equal((at, expected), ArrangementKeys.Resized(at, length, delta));

    [Theory]
    [InlineData(1, 8, null, 5)]     // the middle
    [InlineData(1, 8, 3.5, 3)]      // the bar that plays, inside the clip
    [InlineData(1, 8, 1.2, 5)]      // the first bar of the clip: the middle
    [InlineData(1, 8, 12.0, 5)]     // outside the clip: the middle
    [InlineData(1, 1, null, null)]  // one bar: no split
    public void A_split_from_the_keyboard_goes_at_the_bar_that_plays_or_the_middle(int at, int length, double? play, int? expected) =>
        Assert.Equal(expected, ArrangementKeys.SplitBar(at, length, play));

    [Fact]
    public void The_ruler_keys_move_and_resize_the_chosen_bars_inside_the_song()
    {
        LoopRange first = ArrangementKeys.RulerStep(null, 1, false, 16);
        Assert.Equal(LoopRange.Of(1, 1), first);
        LoopRange moved = ArrangementKeys.RulerStep(first, 1, false, 16);
        Assert.Equal(LoopRange.Of(2, 2), moved);
        LoopRange longer = ArrangementKeys.RulerStep(moved, 1, true, 16);
        Assert.Equal(LoopRange.Of(2, 3), longer);
        Assert.Equal(LoopRange.Of(1, 2), ArrangementKeys.RulerStep(LoopRange.Of(1, 2), -1, false, 16));      // not before bar 1
        Assert.Equal(LoopRange.Of(15, 16), ArrangementKeys.RulerStep(LoopRange.Of(15, 16), 1, false, 16));  // not past the song
        Assert.Equal(LoopRange.Of(3, 3), ArrangementKeys.RulerStep(LoopRange.Of(3, 3), -1, true, 16));      // at least one bar
    }
}
