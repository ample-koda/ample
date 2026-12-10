using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The converter from the 1.x synth to the 2.0 synth (plan instrument-depth ID06).</summary>
public sealed class SynthUpgradeTests
{
    private const string Old = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am F\n}\n\n"
        + "synth lead {\n  wave noise\n  attack 5 ms\n  decay 300\n  sustain 40\n  release 400 ms\n  detune 8\n  cutoff 1.5 kHz\n  gain -9 dB\n  from m.notes -> notes\n}\n\n"
        + "master out {\n  from lead.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    [Fact]
    public void A_1x_synth_becomes_a_2_0_synth_that_parses_without_error_and_says_what_changed()
    {
        BlockNode block = Parse(Old).Blocks.Single(b => b.Name == "lead");
        SynthUpgrade.Result r = SynthUpgrade.Upgrade(Old, block);
        Assert.NotNull(r.Text);
        Assert.Contains("osc 1 { wave white  unison { voices 2  detune 16 cents } }", r.Text, StringComparison.Ordinal);
        Assert.Contains("amp { attack 5 ms  decay 300 ms  sustain 40 %  release 400 ms }", r.Text, StringComparison.Ordinal);
        Assert.Contains("filter 1 { type lowpass  model clean  slope 6  cutoff 1.5 kHz }", r.Text, StringComparison.Ordinal);
        Assert.Contains("gain -9 dB", r.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("wave noise", r.Text, StringComparison.Ordinal);
        AmpleDocument after = Parse(r.Text!);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Single(after.Blocks.Single(b => b.Name == "lead").Sections, s => s.Kind == "osc");
        Assert.Contains(r.Notes, n => n.Contains("not the same", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_a_1x_synth_is_upgraded()
    {
        string two = Old.Replace("  wave noise\n  attack 5 ms\n  decay 300\n  sustain 40\n  release 400 ms\n  detune 8\n  cutoff 1.5 kHz\n", "  osc 1 { wave saw }\n", StringComparison.Ordinal);
        BlockNode block = Parse(two).Blocks.Single(b => b.Name == "lead");
        Assert.NotNull(SynthUpgrade.Upgrade(two, block).Problem);
        Assert.NotNull(SynthUpgrade.Upgrade(Old, Parse(Old).Blocks.Single(b => b.Name == "out")).Problem);
    }
}
