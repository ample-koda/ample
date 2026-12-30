using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>A value is live whatever unit it is written with: the chain reads it in the declared unit, as the build does before it renders.</summary>
public sealed class FuseUnitTests
{
    private const string Song = """
        composition "units" { ample 4  tempo 128  master-seed 46 }

        midi-clip line at 1 for 2 {
          notes 1:0:1:45:110 1:2:1:57:100 2:0:2:48:120
        }

        synth riff at 1 for 2 {
          osc 1 { wave saw }
          from line.notes -> notes
        }

        TYPE fx {
          VALUES
          from riff.audio -> audio
        }

        master out {
          from fx.audio -> audio
        }
        """;

    [Theory]
    [InlineData("filter", "cutoff auto(1:0.2 kHz, 2:4 kHz)")]
    [InlineData("delay", "time auto(1:20 ms, 2:0.08 s)\n  feedback auto(1:10 %, 2:70 %)")]
    [InlineData("reverb", "mix auto(1:10 %, 2:60 %)\n  room { type hall }")]
    [InlineData("chorus", "depth auto(1:2 ms, 2:9 ms)\n  voices { count 2 }")]
    [InlineData("width", "image { width auto(1:0, 2:300)  mono-below 0.2 kHz }")]
    [InlineData("deesser", "frequency auto(1:3 kHz, 2:9 kHz)")]
    [InlineData("ringmod", "frequency auto(1:40 Hz, 2:1.5 kHz)\n  mix auto(1:0 %, 2:100 %)")]
    public async Task A_curve_with_units_is_a_live_block_of_the_chain(string type, string values)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-units-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
            AmpleDocument doc = session.Parse(Song.Replace("TYPE", type, StringComparison.Ordinal).Replace("VALUES", values, StringComparison.Ordinal));
            Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
            FusePlan plan = FusePlan.For(doc, session.Spec, "fx")!;
            Assert.True(plan.Live.Contains("fx"), plan.Why);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task A_ring_mod_reads_what_its_preset_sets_also_while_the_preset_is_tried()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-units-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
            BlockNode block = session.Parse(Song.Replace("TYPE", "ringmod", StringComparison.Ordinal).Replace("VALUES", "preset radio\n  mix 45 %", StringComparison.Ordinal))
                .Blocks.Single(b => b.Name == "fx");
            Func<string, string> own = FuseParameters.Of(block, session.Spec, 4), tried = FuseParameters.Of(block, session.Spec, [("preset", "alien")], 4);
            Assert.Equal(("1500 Hz", "square", "45 %"), (own("frequency"), own("shape"), own("mix")));
            Assert.Equal(("180 Hz", "sine", "45 %", "3 Hz"), (tried("frequency"), tried("shape"), tried("mix"), tried("wobble_rate")));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task A_value_that_is_dragged_is_read_in_the_declared_unit()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-units-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
            BlockNode block = session.Parse(Song.Replace("TYPE", "filter", StringComparison.Ordinal).Replace("VALUES", "cutoff 1.2 kHz", StringComparison.Ordinal))
                .Blocks.Single(b => b.Name == "fx");
            Assert.Equal("1200 Hz", FuseParameters.Of(block, session.Spec, 4)("cutoff"));
            Assert.Equal("1:2500", FuseParameters.Of(block, session.Spec, [("cutoff", "auto(1:2.5 kHz, 2:300 Hz)")], 4)("cutoff")[5..11]);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
