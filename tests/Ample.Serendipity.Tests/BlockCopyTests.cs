using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Copy, paste, duplicate and delete-and-disconnect of blocks, on the sequencer demo and the real spec.</summary>
public sealed class BlockCopyTests
{
    private static readonly string Root = FindRoot();
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();
    private static readonly string Song = File.ReadAllText(Path.Combine(Root, "docs", "clientside-preview", "demo", "advanced", "sequencer.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal)
        + "\nlayout sq 40 40\nlayout space 300 40\nlayout mix 560 40\nlayout master 820 40\n";

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static (double X, double Y)? Place(AmpleDocument doc, string block) => doc.Layout.TryGetValue(block, out (int X, int Y) at) ? (at.X, at.Y) : null;

    [Fact]
    public void A_duplicated_block_gets_a_free_name_its_place_moves_and_a_link_from_outside_stays_behind()
    {
        AmpleDocument doc = Parse(Song);
        string copied = BlockCopy.Copy(doc, ["space"], b => Place(doc, b));
        Assert.Contains("reverb space {", copied, StringComparison.Ordinal);
        (string? text, IReadOnlyList<string> names, string? error) = BlockCopy.Paste(doc, Song, copied, Parse);
        Assert.Null(error);
        Assert.Equal(["space-copy"], names);
        AmpleDocument after = Parse(text!);
        BlockNode copy = Assert.Single(after.Blocks, b => b.Name == "space-copy");
        Assert.Empty(copy.Froms);   // sq is not copied: its link stays with the original
        Assert.Contains(copy.Parameters, p => p.Name == "mix" && p.Value == "25");
        Assert.Equal((330, 70), after.Layout["space-copy"]);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Single(after.Blocks, b => b.Name == "space");   // the original is untouched
    }

    [Fact]
    public void A_link_between_two_copied_blocks_follows_the_new_names()
    {
        AmpleDocument doc = Parse(Song);
        string copied = BlockCopy.Copy(doc, ["space", "mix"], b => Place(doc, b));
        (string? text, IReadOnlyList<string> names, _) = BlockCopy.Paste(doc, Song, copied, Parse);
        Assert.Equal(["space-copy", "mix-copy"], names);
        BlockNode mix = Parse(text!).Blocks.Single(b => b.Name == "mix-copy");
        FromLine link = Assert.Single(mix.Froms);   // from sq.lane1 is left out, from space.audio follows
        FromLine original = doc.Blocks.Single(b => b.Name == "mix").Froms.Single(f => f.Block == "space");
        Assert.Equal(("space-copy", original.Output, original.Input), (link.Block, link.Output, link.Input));
    }

    [Fact]
    public void Pasting_twice_makes_a_second_free_name()
    {
        AmpleDocument doc = Parse(Song);
        string copied = BlockCopy.Copy(doc, ["space"], b => Place(doc, b));
        string once = BlockCopy.Paste(doc, Song, copied, Parse).Text!;
        (string? twice, IReadOnlyList<string> names, _) = BlockCopy.Paste(Parse(once), once, copied, Parse);
        Assert.Equal(["space-copy2"], names);
        Assert.Contains("reverb space-copy2 {", twice, StringComparison.Ordinal);
    }

    [Fact]
    public void Song_text_from_elsewhere_pastes_too_and_a_name_that_is_free_is_kept()
    {
        AmpleDocument doc = Parse(Song);
        (string? text, IReadOnlyList<string> names, string? error) = BlockCopy.Paste(doc, Song, "delay echo {\n  from space.audio -> audio\n}\n", Parse);
        Assert.Null(error);
        Assert.Equal(["echo"], names);
        Assert.Empty(Parse(text!).Blocks.Single(b => b.Name == "echo").Froms);   // space was not in the copy
        Assert.Equal("There are no blocks to paste.", BlockCopy.Paste(doc, Song, "just words", Parse).Error);
    }

    [Fact]
    public void Delete_and_disconnect_takes_the_links_away_first_and_the_rest_reads_well()
    {
        AmpleDocument doc = Parse(Song);
        Assert.False(Edits.RemoveBlock(doc, "space").Ok);   // a plain delete is refused: mix reads space
        (string? text, string? error) = BlockCopy.DeleteAndDisconnect(doc, Song, ["space"], Parse);
        Assert.Null(error);
        AmpleDocument after = Parse(text!);
        Assert.DoesNotContain(after.Blocks, b => b.Name == "space");
        Assert.DoesNotContain(after.Blocks.Single(b => b.Name == "mix").Froms, f => f.Block == "space");
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Delete_and_disconnect_of_a_chain_goes_in_an_order_that_works()
    {
        AmpleDocument doc = Parse(Song);
        (string? text, string? error) = BlockCopy.DeleteAndDisconnect(doc, Song, ["sq", "space", "mix"], Parse);
        Assert.Null(error);
        Assert.Equal(["master"], Parse(text!).Blocks.Select(b => b.Name));
    }

    [Theory]
    [InlineData("riff", "riff")]
    [InlineData("space", "space-copy")]
    [InlineData("mix", "mix-copy2")]
    public void Free_names_follow_the_web_rule(string name, string expected) =>
        Assert.Equal(expected, BlockCopy.FreeName(name, new HashSet<string>(["space", "mix", "mix-copy"], StringComparer.Ordinal)));
}
