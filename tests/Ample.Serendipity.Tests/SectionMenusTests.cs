using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The menu of the sections of the song, the same in the lines and the tracks of the Playlist.</summary>
public sealed class SectionMenusTests
{
    private const string Song = "ample 4\ncomposition \"t\" tempo 120\n\nview {\n  section \"One\" at 1 for 8\n  section \"Two\" at 13 for 4\n}\n";
    private string text = Song;
    private LoopRange? loop;
    private string? answer;
    private double played;

    [Fact]
    public void A_section_gets_another_name_and_an_empty_answer_changes_nothing()
    {
        answer = string.Empty;
        Run(3, "Rename section...");
        Assert.Equal(Song, text);
        answer = "Verse";
        Run(3, "Rename section...");
        Assert.Equal([("Verse", 1, 8), ("Two", 13, 4)], Sections());
    }

    [Fact]
    public void A_split_leaves_no_bar_out_and_none_twice()
    {
        answer = "Rest";
        Run(5, "Split at bar 5...");
        Assert.Equal([("One", 1, 4), ("Rest", 5, 4), ("Two", 13, 4)], Sections().OrderBy(s => s.At));
        Assert.False(Items(13).First(i => i?.Header == "Split at bar 13...")!.Value.Enabled);   // before the first bar there is nothing
    }

    [Fact]
    public void A_new_section_ends_before_the_next_one_or_has_the_bars_of_the_loop()
    {
        answer = "New";
        Run(10, "New section at bars 10 to 12...");
        Assert.Contains(("New", 10, 3), Sections());
        text = Song;
        loop = new LoopRange(9, 10);
        Run(20, "New section at bars 9 to 10...");
        Assert.Contains(("New", 9, 2), Sections());
        Assert.Contains(Items(20), i => i?.Header == "New section at bars 20 to 27...");
    }

    [Fact]
    public void A_section_is_played_looped_and_removed()
    {
        Run(14, "Play this section");
        Assert.Equal(13, played);
        Run(14, "Loop this section");
        Assert.Equal(new LoopRange(13, 16), loop);
        Run(14, "Loop off");
        Assert.Null(loop);
        Run(14, "Remove section");
        Assert.Equal([("One", 1, 8)], Sections());
    }

    [Fact]
    public void A_song_that_is_only_looked_at_can_be_played_and_not_changed()
    {
        SectionPlace locked = Place() with { Locked = true };
        Assert.Equal(["Play this section", "Loop this section"], SectionMenus.Items(locked, 3).Where(i => i is { Enabled: true }).Select(i => i!.Value.Header));
    }

    private void Run(int bar, string header) => Items(bar).First(i => i?.Header == header)!.Value.Run();

    private IReadOnlyList<(string Header, string Keys, bool Enabled, Action Run)?> Items(int bar) => SectionMenus.Items(Place(), bar);

    private List<(string Name, int At, int Length)> Sections() => [.. SongSections.Read(text.Split('\n')).Select(s => (s.Name, s.At, s.Length))];

    private SectionPlace Place() => new(SongSections.Read(text.Split('\n')), loop, false, Edit, range => loop = range, bar => played = bar, (_, _) => answer);

    private void Edit(Func<string, SongEditResult> edit)
    {
        SongEditResult made = edit(text);
        Assert.True(made.Ok, made.Error);
        text = made.Text!;
    }
}
