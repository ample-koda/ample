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

    [Theory]
    [InlineData("pinned", "1", "legacy")]
    [InlineData("pinned", "1.0", "legacy")]
    [InlineData("pinned", "1.0.0", "legacy")]   // the parser takes three parts for a block pin too
    [InlineData("pinned", "1.00", "legacy")]
    [InlineData("pinned", "1.1", "precise")]
    [InlineData("pinned", "1.10", "precise")]
    [InlineData("pinned", "10.0", "precise")]
    [InlineData("pinned", "2.0", "precise")]
    [InlineData("stable", "1.0", "precise")]
    public void A_block_pinned_at_version_one_has_the_old_envelope_however_the_version_is_written(string cls, string version, string expected)
    {
        BlockNode block = new() { Type = "compressor", Name = "c", Class = cls, Version = version };
        Assert.Equal(expected, Envelopes.Of(block));
    }

    [Fact]
    public void A_rounding_that_is_neither_precise_nor_legacy_is_refused()
    {
        BlockNode block = new() { Type = "reverb", Name = "r", Class = "stable", Version = "1.1" };
        block.Parameters.Add(new Parameter("rounding", "exact", 1));
        Assert.Equal("AMP5351", Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => Rounding.Of(block)).DiagnosticCode);
        block.Parameters[0] = new Parameter("rounding", "legacy", 1);
        Assert.Equal(0, Rounding.Bits(block));
    }

    [Theory]
    [InlineData("1.0.0", "legacy")]
    [InlineData("1.00", "legacy")]
    [InlineData("1.1", "precise")]
    public void Rounding_reads_a_pin_at_version_one_as_the_envelope_does(string version, string expected)
    {
        BlockNode block = new() { Type = "eq", Name = "e", Class = "pinned", Version = version };
        Assert.Equal(expected, Rounding.Of(block));
        Assert.Equal(Envelopes.Of(block), Rounding.Of(block));
    }
}
