using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What a block card shows, as the web card does: on or off, the version, the footer of a block that sounds, and where its ports are under the tool row.</summary>
public sealed class BlockCardTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static BlockGraph Graph(string blocks) =>
        BlockGraph.From(Parser.Parse("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false }), Spec);

    [Theory]
    [InlineData("reverb r {\n  mix 25\n}\n", true)]
    [InlineData("reverb r {\n  enabled off\n}\n", false)]
    [InlineData("reverb r {\n  enabled \"off\"\n}\n", false)]
    [InlineData("reverb r {\n  enabled on\n}\n", true)]
    public void The_power_ring_follows_enabled(string block, bool on) => Assert.Equal(on, Assert.Single(Graph(block).Nodes).Enabled);

    [Fact]
    public void A_block_that_sounds_has_a_footer_and_its_ports_start_under_the_tool_row()
    {
        GraphNode reverb = Assert.Single(Graph("reverb r {\n  mix 25\n}\n").Nodes);
        Assert.True(reverb.HasAudio);
        int rows = Math.Max(1, Math.Max(reverb.Inputs.Count, reverb.Outputs.Count));
        Assert.Equal(BlockGraph.PortsTop + (rows * BlockGraph.PortRow) + 8 + BlockGraph.FooterHeight, reverb.Height);
        (double _, double y) = reverb.InputAt(reverb.Inputs[0], 0, 0)!.Value;
        Assert.Equal(BlockGraph.HeadHeight + BlockGraph.ToolbarHeight + (BlockGraph.PortRow / 2), y);
        (double x, double _) = reverb.OutputAt(reverb.Outputs[0], 0, 0)!.Value;
        Assert.Equal(BlockGraph.NodeWidth, x);
    }

    [Fact]
    public void A_block_without_sound_has_no_footer()
    {
        GraphNode clip = Assert.Single(Graph("midi-clip c at 1 for 1 {\n  notes 1:0:1:60:96\n}\n").Nodes);
        Assert.False(clip.HasAudio);
        int rows = Math.Max(1, Math.Max(clip.Inputs.Count, clip.Outputs.Count));
        Assert.Equal(BlockGraph.PortsTop + (rows * BlockGraph.PortRow) + 8, clip.Height);
    }
}
