namespace Ample.Language.Tests;

/// <summary>A block that is deleted leaves its group in the same edit, in both Studios (<see cref="Edits.RemoveBlock"/>); no other edit takes a block out of a group.</summary>
public sealed class RemoveBlockGroupTests
{
    private const string Head = "composition \"x\" { ample 3  tempo 120  master-seed 7 }\ndrums a at 1 for 2 {\n}\ndrums b at 1 for 2 {\n}\ndrums c at 1 for 2 {\n}\n";
    private const string WithoutC = "composition \"x\" { ample 3  tempo 120  master-seed 7 }\ndrums a at 1 for 2 {\n}\ndrums b at 1 for 2 {\n}\n";

    private static string Removed(string text, string block)
    {
        EditResult made = Edits.RemoveBlock(Parser.Parse(text, Corpus.Spec), block);
        Assert.Null(made.Error);
        return Edits.Apply(text, made.Edits);
    }

    [Theory]
    // the member goes, the comments and the other lines stay
    [InlineData(
        "\nview {\n  # mine\n  group g {\n    member a\n    # the hat\n    member c\n    member b\n    x 5\n  }\n  pin a\n}\n",
        "\nview {\n  # mine\n  group g {\n    member a\n    # the hat\n    member b\n    x 5\n  }\n  pin a\n}\n")]
    // a group that keeps one block goes; the rest of the view stays
    [InlineData("\nview {\n  # mine\n  group g {\n    member a\n    member c\n  }\n  pin a\n}\n", "\nview {\n  # mine\n  pin a\n}\n")]
    // nothing is left in the view: it goes
    [InlineData("\nview {\n  group g {\n    member a\n    member c\n  }\n}\n", "")]
    [InlineData("\nview {\n  group g {\n    member a\n    member c\n  }\n}\nlayout a 10 20\n", "layout a 10 20\n")]
    // a group in the older comment lines
    [InlineData("# view group {\"id\":\"g\",\"title\":\"G\",\"members\":[\"a\",\"b\",\"c\"]}\n", "# view group {\"id\":\"g\",\"members\":[\"a\",\"b\"],\"title\":\"G\"}\n")]
    [InlineData("# view group {\"id\":\"g\",\"title\":\"G\",\"members\":[\"a\",\"c\"]}\nlayout a 10 20\n", "layout a 10 20\n")]
    // a member that is not in the song (a name that is being typed) is not touched by the deletion of another block
    [InlineData("\nview {\n  group g {\n    member a\n    member bb\n    member c\n  }\n}\n", "\nview {\n  group g {\n    member a\n    member bb\n  }\n}\n")]
    // a block in no group
    [InlineData("\nview {\n  group g {\n    member a\n    member b\n  }\n}\n", "\nview {\n  group g {\n    member a\n    member b\n  }\n}\n")]
    public void A_deleted_block_leaves_its_group_in_the_same_edit(string view, string expected) => Assert.Equal(WithoutC + expected, Removed(Head + view, "c"));

    [Fact]
    public void One_of_two_blocks_with_a_name_goes_and_the_group_keeps_the_other()
    {
        const string View = "\nview {\n  group g {\n    member a\n    member c\n  }\n}\n";
        Assert.EndsWith(View, Removed(Head + "drums c at 5 for 2 {\n}\n" + View, "c"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_block_that_gets_another_name_stays_in_its_group()
    {
        const string Song = Head + "\nview {\n  group g {\n    member a\n    member c\n  }\n}\n";
        EditResult made = Edits.RenameBlock(Parser.Parse(Song, Corpus.Spec), "c", "hat", Corpus.Spec);
        Assert.Contains("  group g {\n    member a\n    member hat\n  }", Edits.Apply(Song, made.Edits), StringComparison.Ordinal);
    }

    [Fact]
    public void No_edit_of_the_view_takes_a_member_out_that_is_not_in_the_song()
    {
        const string Song = Head + "\nview {\n  group g {\n    title \"G\"\n    member a\n    member half-typ\n  }\n}\n";
        Assert.Contains("    member half-typ\n", ViewEdits.Pin(Song, ["a"], on: true).Text!, StringComparison.Ordinal);
        Assert.Contains("    member half-typ\n", ViewEdits.RenameGroup(Song, "g", "Beat").Text!, StringComparison.Ordinal);
        Assert.DoesNotContain("view.prune", SongEdits.Types);
    }
}
