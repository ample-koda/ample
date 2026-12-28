using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>A filter with a model plays live in the chain of the Studio: its knobs are heard while they turn, not after the next build.</summary>
public sealed class FuseFilterModelTests
{
    private const string Song = """
        composition "ladder" { ample 4  tempo 128  master-seed 46 }

        midi-clip line at 1 for 2 {
          notes 1:0:1:45:110 1:2:1:57:100 2:0:2:48:120
        }

        synth riff at 1 for 2 {
          osc 1 { wave saw }
          from line.notes -> notes
        }

        filter tweak {
          MODEL
          cutoff 700 Hz
          resonance 45 %
          drive 20 %
          from riff.audio -> audio
        }

        master out {
          from tweak.audio -> audio
        }
        """;

    [Theory]
    [InlineData("model ladder")]
    [InlineData("model diode")]
    [InlineData("model clean\n  type peak\n  gain 6 dB")]
    [InlineData("type lowpass")]
    public async Task The_filter_is_a_live_block_of_the_chain(string model)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-ladder-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
            AmpleDocument doc = session.Parse(Song.Replace("MODEL", model, StringComparison.Ordinal));
            Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
            FusePlan plan = FusePlan.For(doc, session.Spec, "tweak")!;
            Assert.Contains("tweak", plan.Live);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
