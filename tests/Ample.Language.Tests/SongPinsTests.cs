namespace Ample.Language.Tests;

/// <summary>Pinned blocks in the view block of a song: the lines the web canvas writes, changed without touching the rest of the view.</summary>
public sealed class SongPinsTests
{
    private const string Song = "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\nreverb space {\n  mix 25\n}\n";

    [Fact]
    public void A_pin_makes_a_view_block_and_an_unpin_takes_it_away_again()
    {
        string pinned = ViewEdits.Pin(Song, ["space"], on: true).Text!;
        Assert.Contains("view {\n  pin space\n}", pinned, StringComparison.Ordinal);
        Assert.Equal(["space"], SongPins.Read(pinned));
        string back = ViewEdits.Pin(pinned, ["space"], on: false).Text!;
        Assert.DoesNotContain("view", back, StringComparison.Ordinal);
        Assert.Empty(SongPins.Read(back));
        Assert.Equal(Song.TrimEnd(), back.TrimEnd());
    }

    [Fact]
    public void Other_lines_of_the_view_block_stay_as_they_are()
    {
        string text = Song + "\nview {\n  section \"Drop\" at 33 for 32\n  group g1 {\n    member space\n  }\n  size space 1.5\n}\n";
        string pinned = ViewEdits.Pin(text, ["space", "mix"], on: true).Text!;
        Assert.Contains("  section \"Drop\" at 33 for 32", pinned, StringComparison.Ordinal);
        Assert.Contains("    member space", pinned, StringComparison.Ordinal);
        Assert.Contains("  size space 1.5", pinned, StringComparison.Ordinal);
        Assert.Equal(["mix", "space"], SongPins.Read(pinned).Order());
        string unpinned = ViewEdits.Pin(pinned, ["mix"], on: false).Text!;
        Assert.Equal(["space"], SongPins.Read(unpinned));
        Assert.Contains("view {", unpinned, StringComparison.Ordinal);   // the block still holds the other lines
    }

    [Fact]
    public void A_member_line_of_a_group_is_no_pin_and_an_older_comment_line_stays_until_its_block_is_unpinned()
    {
        string text = Song + "# view pin space\n\nview {\n  group g {\n    pin inner\n  }\n}\n";
        Assert.Equal(["space"], SongPins.Read(text));
        Assert.Same(text, ViewEdits.Pin(text, ["space"], on: true).Text);
        string gone = ViewEdits.Pin(text, ["space"], on: false).Text!;
        Assert.DoesNotContain("# view pin", gone, StringComparison.Ordinal);
        Assert.Empty(SongPins.Read(gone));
    }

    [Fact]
    public void A_name_with_a_space_is_quoted_and_pinning_twice_changes_nothing()
    {
        string once = ViewEdits.Pin(Song, ["two words"], on: true).Text!;
        Assert.Contains("  pin \"two words\"", once, StringComparison.Ordinal);
        Assert.Equal(["two words"], SongPins.Read(once));
        Assert.Equal(once, ViewEdits.Pin(once, ["two words"], on: true).Text!);
    }
}
