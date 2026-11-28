namespace Ample.Language.Tests;

/// <summary>Values that are written into a song or choose a mode are checked: an envelope that is not precise or legacy, a version that is not a version.</summary>
public sealed class SmallGuardTests
{
    [Fact]
    public void An_envelope_that_is_neither_precise_nor_legacy_is_refused()
    {
        BlockNode block = new() { Type = "compressor", Name = "c", Class = "stable", Version = "1.1" };
        block.Parameters.Add(new Parameter("envelope", "bogus", 1));
        Assert.Equal("AMP5351", Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => Envelopes.Of(block)).DiagnosticCode);
        block.Parameters[0] = new Parameter("envelope", "legacy", 1);
        Assert.Equal("legacy", Envelopes.Of(block));
    }

    [Fact]
    public void A_component_version_that_could_end_the_line_is_refused()
    {
        const string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n";
        Assert.Throws<ArgumentException>(() => ComponentEmbedding.AddImport(song, "lib/pad.amplec", "pad", true, Corpus.Spec, version: "1.0 {\n}\nmaster m"));
    }
}
