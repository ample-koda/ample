namespace Ample.Language.Tests;

/// <summary>
/// A block pasted out of the text of a module file is pasted as it is written. When that module has another version than the song, the block can sound different there, and the paste says so.
/// </summary>
public sealed class ModulePasteTests
{
    private const string Block = "synth lead at 1 for 2 {\n  wave saw\n  gain -6 dB\n}";

    private static readonly SongEditContext Context = new(Corpus.Spec, text => Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false }), () => new ParseOptions());

    private static BlockPastePlan Paste(string copied, int song, string end, bool outside)
    {
        string target = $"composition \"x\" {{ ample {song}  tempo 120  master-seed 1 }}\n";
        string text = copied.Replace("\n", end, StringComparison.Ordinal);
        BlockPasteSource source = outside
            ? BlockPasteOutside.Read(text, Corpus.Spec, Context.Parse(target), (_, _) => BlockFileState.There).Source!
            : new(Context.Parse(text), ["lead"]);
        BlockPastePlan plan = BlockPaste.Plan(target, Context, source, BlockPasteChoices.OtherSong);
        Assert.Null(plan.Error);
        Assert.Contains("\n" + Block + "\n", plan.Text + "\n", StringComparison.Ordinal);
        return plan;
    }

    [Theory]
    [InlineData("ample 1\n", 4, 1)]
    [InlineData("ample 3\n", 4, 3)]
    [InlineData("ample 1\n", 3, 1)]
    [InlineData("", 4, 1)]   // a module without the line is ample 1
    [InlineData("ample 4\n", 3, 4)]   // a newer one
    [InlineData("ample 3\n", 1, 3)]
    public void A_paste_from_a_module_of_another_version_says_that_it_may_sound_different(string line, int song, int was)
    {
        foreach (string end in new[] { "\n", "\r\n" })
        {
            foreach (bool outside in new[] { false, true })
            {
                BlockPastePlan plan = Paste($"module kit/part version 1.0\n{line}output audio lead.audio\n\n{Block}\n", song, end, outside);
                BlockPasteNote note = Assert.Single(plan.Notes, n => n.Kind == "version");
                Assert.Equal(
                    $"The blocks come from the module kit/part of ample {was} and may sound different in ample {song}. To keep the sound, add the module itself with a use line.", note.Text);
            }
        }
    }

    // a version that this AMPLE does not know cannot be used either
    [Fact]
    public void A_paste_from_a_module_of_a_later_AMPLE_gives_no_advice_that_does_not_work()
    {
        string note = Paste($"module part version 1.0\nample 99\noutput audio lead.audio\n\n{Block}\n", 4, "\n", true).Notes.Single(n => n.Kind == "version").Text;
        Assert.Equal("The blocks come from the module part of ample 99 and may sound different in ample 4.", note);
    }

    [Theory]
    [InlineData("module part version 1.0\nample 4\noutput audio lead.audio\n\n")]
    [InlineData("")]                      // a block alone: nobody knows its version
    [InlineData("ample 3\n\n")]           // no module line
    [InlineData("# module part version 1.0\nample 3\n\n")]
    public void A_paste_from_a_module_of_the_same_version_or_of_a_block_alone_says_nothing(string head)
    {
        foreach (bool outside in new[] { false, true }) Assert.DoesNotContain(Paste(head + Block + "\n", 4, "\n", outside).Notes, n => n.Kind == "version");
    }
}
