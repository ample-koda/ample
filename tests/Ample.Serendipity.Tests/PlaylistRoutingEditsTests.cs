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
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static readonly SongEditContext Context = new(Spec, Parse, () => new ParseOptions());

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static PlaylistLine Lead(string text) => PlaylistModel.Derive(Parse(text), Spec).Lines.Single(l => l.Sources.Any(s => s.Block == "lead"));

    private static SongEditResult Route(PlaylistLine line, string bus) => LineEdits.Route(Song, Context, line.TakeBlock!, PlaylistChoices.Cable(line), bus);

    [Fact]
    public void A_line_is_routed_into_another_bus_as_one_change()
    {
        PlaylistLine lead = Lead(Song);
        Assert.Equal("mix", lead.Terminal);
        Assert.Equal(["drums", "mix"], PlaylistChoices.Targets(Parse(Song), lead));
        (string? routed, _, string? error) = Route(lead, "drums");
        Assert.Null(error);
        AmpleDocument doc = Parse(routed!);
        Assert.DoesNotContain(doc.Blocks.Single(b => b.Name == "mix").Froms, f => f.Block == "lead");
        Assert.Contains(doc.Blocks.Single(b => b.Name == "drums").Froms, f => f.Block == "lead" && f.Input is "audio2" or "in2");
        Assert.NotNull(Route(lead, "mix").Error);   // it plays there already
        Assert.NotNull(Route(lead, "lead").Error);   // not a bus
    }

    [Fact]
    public void A_send_keeps_the_route_and_adds_a_link()
    {
        PlaylistLine lead = Lead(Song);
        Assert.Equal(["drums"], PlaylistChoices.SendTargets(Parse(Song), lead));   // it feeds mix already
        (string? sent, _, string? error) = LineEdits.Send(Song, Context, "lead", null, "drums");
        Assert.Null(error);
        AmpleDocument doc = Parse(sent!);
        Assert.Contains(doc.Blocks.Single(b => b.Name == "mix").Froms, f => f.Block == "lead");
        Assert.Contains(doc.Blocks.Single(b => b.Name == "drums").Froms, f => f.Block == "lead" && f.Input is "audio2" or "in2");
        Assert.NotNull(LineEdits.Send(Song, Context, "lead", null, "mix").Error);   // the route itself
        Assert.NotNull(LineEdits.Send(Song, Context, "lead", null, "lead").Error);   // its own block
        Assert.NotNull(LineEdits.Send(sent!, Context, Lead(sent!).TakeBlock!, null, "drums").Error);   // sent there already
    }
}
