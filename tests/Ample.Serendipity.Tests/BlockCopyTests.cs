using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Delete-and-disconnect of blocks, on the sequencer demo and the real spec.</summary>
public sealed class BlockCopyTests
{
    private static readonly string Root = FindRoot();
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();
    private static readonly string Song = File.ReadAllText(Path.Combine(Root, "docs", "clientside-preview", "demo", "advanced", "sequencer.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal)
        + "\nlayout sq 40 40\nlayout space 300 40\nlayout mix 560 40\nlayout master 820 40\n";

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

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
}
