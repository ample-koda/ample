using System.IO;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The plan of a chain that reads an extra output (out2 to out5) of a plugin instrument: the instrument is live and the output is kept in the plan, so the chain asks for
/// a reader twin; without the hook installed the take plays. The bus rule of a plugin that has run is tested with the hub in Ample.Plugins.Tests.
/// </summary>
[Collection("Plugin instrument hooks (process-wide)")]
public sealed class PluginInstrumentAuxPlanTests
{
    private const int Rate = 48000;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private const string Song = """
        composition "aux" { ample 3  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:100 2:0:1:64:100
        }

        plugin-instrument lead {
          plugin "vendor.synth"
          from melody.notes -> notes
        }

        volume after {
          from lead.OUTPUT -> audio
        }
        """;

    private static FusePlan PlanOf(string output)
    {
        AmpleDocument doc = Parser.Parse(Song.Replace("OUTPUT", output, StringComparison.Ordinal), Spec, new ParseOptions { RequireProjectLine = false });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        string root = Path.Combine(Path.GetTempPath(), "aux-plan-" + Guid.NewGuid().ToString("N"));
        return FuseChainHost.PlayedPlan(
            doc, Spec, "after", new FuseChainHost.Played(Rate, 0) { ProjectRoot = root }, new FuseSettings { MaxLatencyMs = 1000 })!.Plan;
    }

    private static void Installed(Action body)
    {
        var twin = StreamingInstruments.ExtendedTwin;
        var aux = StreamingInstruments.ExtendedAuxTwin;
        IReadOnlyDictionary<string, string> labels = StreamingInstruments.ExtendedLabels;
        try
        {
            PluginLiveInstrument.Install();
            body();
        }
        finally
        {
            StreamingInstruments.Extend(labels);
            StreamingInstruments.ExtendedTwin = twin;
            StreamingInstruments.ExtendedAuxTwin = aux;
        }
    }

    // Fails without the FuseChain branch: PlaysOutput is false for out2, so the chain stopped at the instrument and its take played.
    [Fact]
    public void A_link_from_an_extra_output_of_a_plugin_instrument_is_live_when_nothing_says_the_plugin_lacks_it()
    {
        Installed(() =>
        {
            FusePlan plan = PlanOf("out2");

            Assert.Contains("lead", plan.Source, StringComparison.Ordinal);
            Assert.Equal("out2", plan.SourceOutput);
            Assert.True(string.IsNullOrEmpty(plan.Why), plan.Why);
        });
    }

    // Control: the main output of the instrument keeps its own path.
    [Fact]
    public void The_main_output_of_a_plugin_instrument_is_read_as_before()
    {
        Installed(() =>
        {
            FusePlan plan = PlanOf("audio");

            Assert.True(string.IsNullOrEmpty(plan.Why), plan.Why);
        });
    }

    // Fails without the FuseChainHost change: a link to out3 that gets no live twin gave the general "has no live twin here" text.
    [Fact]
    public void A_link_to_an_extra_output_without_a_live_twin_names_that_output_in_its_reason()
    {
        Assert.Equal("lead reads out3, which its plugin does not give live here: it plays from its take.", FuseChainHost.NoTwinReason("lead", "out3"));
        Assert.Equal("lead has no live twin here: it plays from its take.", FuseChainHost.NoTwinReason("lead", "audio"));
        Assert.Equal("lead has no live twin here: it plays from its take.", FuseChainHost.NoTwinReason("lead", null));
    }

    // Fails when an output that is not one of the plugin's (out6) is let through: it plays the take and says so.
    [Fact]
    public void An_output_a_plugin_never_has_plays_the_take_and_says_why()
    {
        Installed(() =>
        {
            Assert.False(StreamingInstruments.IsAuxOutput("out6"));
            Assert.False(StreamingInstruments.PlaysOutput("plugin-instrument", "out6"));
        });
    }
}
