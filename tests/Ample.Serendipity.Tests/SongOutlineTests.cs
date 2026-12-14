using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The outline under a song file in the Solution Explorer: the blocks read from the text and grouped by type.</summary>
public sealed class SongOutlineTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    [Fact]
    public void Read_lists_nothing_for_an_empty_text()
    {
        Assert.Empty(SongOutline.Read(string.Empty, Spec));
    }

    [Fact]
    public void Group_orders_the_groups_by_type_and_keeps_the_source_order_inside()
    {
        SongOutlineItem[] items = [new("b", "synth", 5), new("a", "drums", 2), new("c", "synth", 9), new("d", string.Empty, 12)];
        var groups = SongOutline.Group(items);
        Assert.Equal(["block", "drums", "synth"], groups.Select(g => g.Type));
        Assert.Equal(["b", "c"], groups[2].Blocks.Select(b => b.Name));
    }
}
