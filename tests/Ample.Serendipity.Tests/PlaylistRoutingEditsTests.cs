using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The routing of the Playlist (L1, PV06): the buses a line can play into, and moving it into another one as one change.</summary>
public sealed class PlaylistRoutingEditsTests
{
    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private const string Song = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        midi-clip kickNotes at 1 for 4 {
          notes 1:0:1:36:110
        }

        bass kick {
          from kickNotes.notes -> notes
        }

        midi-clip leadNotes at 1 for 4 {
          notes 1:0:1:72:90
        }

        synth lead {
          from leadNotes.notes -> notes
        }

        bus drums {
          from kick.audio -> audio1
        }

        bus mix {
          from drums.audio -> audio1
          from lead.audio -> audio2
        }
        """;

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static PlaylistLine Lead(string text) => PlaylistModel.Derive(Parse(text), Spec).Lines.Single(l => l.Sources.Any(s => s.Block == "lead"));

    [Fact]
    public void A_line_is_routed_into_another_bus_as_one_change()
    {
        PlaylistLine lead = Lead(Song);
        Assert.Equal("mix", lead.Terminal);
        Assert.Equal(["drums", "mix"], PlaylistRoutingEdits.Targets(Parse(Song), lead));
        (string? routed, string? error) = PlaylistRoutingEdits.Reroute(Song, Spec, Parse, lead, "drums");
        Assert.Null(error);
        AmpleDocument doc = Parse(routed!);
        Assert.DoesNotContain(doc.Blocks.Single(b => b.Name == "mix").Froms, f => f.Block == "lead");
        Assert.Contains(doc.Blocks.Single(b => b.Name == "drums").Froms, f => f.Block == "lead" && f.Input is "audio2" or "in2");
        Assert.NotNull(PlaylistRoutingEdits.Reroute(Song, Spec, Parse, lead, "mix").Error);   // it plays there already
        Assert.NotNull(PlaylistRoutingEdits.Reroute(Song, Spec, Parse, lead, "lead").Error);   // not a bus
    }

    [Fact]
    public void A_send_keeps_the_route_and_adds_a_link()
    {
        PlaylistLine lead = Lead(Song);
        Assert.Equal(["drums"], PlaylistRoutingEdits.SendTargets(Parse(Song), lead));   // it feeds mix already
        (string? sent, string? error) = PlaylistRoutingEdits.AddSend(Song, Spec, Parse, lead, "drums");
        Assert.Null(error);
        AmpleDocument doc = Parse(sent!);
        Assert.Contains(doc.Blocks.Single(b => b.Name == "mix").Froms, f => f.Block == "lead");
        Assert.Contains(doc.Blocks.Single(b => b.Name == "drums").Froms, f => f.Block == "lead" && f.Input is "audio2" or "in2");
        Assert.NotNull(PlaylistRoutingEdits.AddSend(Song, Spec, Parse, lead, "mix").Error);   // the route itself
        Assert.NotNull(PlaylistRoutingEdits.AddSend(Song, Spec, Parse, lead, "lead").Error);   // its own block
        Assert.NotNull(PlaylistRoutingEdits.AddSend(sent!, Spec, Parse, Lead(sent!), "drums").Error);   // sent there already
    }
}
