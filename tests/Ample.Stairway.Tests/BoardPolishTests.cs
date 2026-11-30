using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>
/// The board (owner, 2026-11-29): the cards show the port names a song writes (audio, render, region), not the internal ones (in, render_in, region_in);
/// the llama and the cat have an avatar button; the minimap and its Map button are one switch for every board.
/// </summary>
public sealed class BoardPolishTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private const string Song = """
        composition "board" { ample 1  tempo 120  master-seed 1 }
        midi-clip line at 1 for 1 {
          notes 1:0:1:60:100
        }
        synth s at 1 for 1 {
          from line.notes -> notes
        }
        eq tone {
          from s.audio -> audio
        }
        duck ducked {
          from tone.audio -> audio
        }
        master out {
          from ducked.audio -> audio
        }
        """;

    [Fact]
    public void A_card_shows_the_port_names_a_song_writes()
    {
        BlockGraph graph = BlockGraph.From(Parser.Parse(Song, Spec), Spec);
        foreach (string block in new[] { "tone", "ducked" })
        {
            GraphNode node = graph.Nodes.Single(n => n.Name == block);
            Assert.Contains("render_in", node.Inputs);   // the model keeps the internal names for the links
            Assert.Equal(["audio", "render", "region"], node.Inputs.Select(node.InputLabel));
            Assert.Equal("audio", node.OutputLabel(node.Outputs[0]));
            Assert.All(node.Outputs.Concat(node.Inputs), p => Assert.DoesNotContain("_", node.Outputs.Contains(p) ? node.OutputLabel(p) : node.InputLabel(p)));
        }

        GraphNode line = graph.Nodes.Single(n => n.Name == "line");
        Assert.Equal("notes", line.OutputLabel(line.Outputs.Single()));
    }

    [Fact]
    public void Only_the_llama_and_the_cat_have_an_avatar_button()
    {
        Assert.True(BlockGraphView.HasAvatar("delay-llama"));
        Assert.True(BlockGraphView.HasAvatar("miauw"));
        Assert.False(BlockGraphView.HasAvatar("synth"));
        Assert.False(BlockGraphView.HasAvatar("plugin-instrument"));
    }

    [Fact]
    public void The_minimap_is_on_by_default_and_in_the_settings()
    {
        Assert.True(new AppearanceSettings().BoardMiniMap);
        SettingItem row = Assert.Single(SettingsCatalog.Items, s => s.Title == "Minimap on the board");
        Assert.Equal(SettingKind.Toggle, row.Kind);
    }
}
