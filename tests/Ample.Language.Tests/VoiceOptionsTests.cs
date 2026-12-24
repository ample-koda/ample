namespace Ample.Language.Tests;

/// <summary>The options of synth and sampler that came with ample 4: which version a block with them is read as, and the one mistake the parser names (AMP7135).</summary>
public sealed class VoiceOptionsTests
{
    private static AmpleDocument Song(string type, string body, int version = 4) => Parser.Parse(
        $"composition \"t\" {{ ample {version}  tempo 125  master-seed 7 }}\n\n{type} s {{\n{(type == "sampler" ? "  file hit.wav\n" : string.Empty)}{body}}}\n", Corpus.Spec);

    [Theory, Trait("Tracker", "FN-10")]
    [InlineData("synth", "  osc 1 { wave saw }\n", 2)]
    [InlineData("synth", "  voice { mode mono }\n", 2)]
    [InlineData("synth", "  voice { new-note cut }\n", 4)]
    [InlineData("synth", "  voice { duplicate note  duplicate-action off }\n", 4)]
    [InlineData("synth", "  voice { tuning a.scl }\n", 4)]
    [InlineData("sampler", "  loop { mode forward }\n", 2)]
    [InlineData("sampler", "  sustain-loop { mode forward }\n", 4)]
    [InlineData("sampler", "  voice { fade-out 20 ms }\n", 4)]
    [InlineData("sampler", "  root 60\n", 1)]
    public void A_block_with_a_new_option_is_read_as_ample_4_and_any_other_as_before(string type, string body, int version)
    {
        AmpleDocument doc = Song(type, body, 1);
        BlockNode block = doc.Blocks.Single();
        Assert.Equal(version, AmpleVersions.OfBlock(block, AmpleVersions.Of(doc)));
        Assert.Equal(version == 4, VoiceOptions.Has(block));
    }

    [Theory, Trait("Tracker", "FN-07")]
    [InlineData("synth", "  voice { mode mono  new-note cut }\n", "new-note")]
    [InlineData("synth", "  voice { mode legato  duplicate note }\n", "duplicate")]
    [InlineData("synth", "  voice {\n    mode mono   # one voice\n    new-note continue\n  }\n", "new-note")]
    public void One_note_at_a_time_has_its_own_rule(string type, string body, string named)
    {
        Diagnostic found = Assert.Single(Song(type, body).Diagnostics, d => d.Code == "AMP7135");
        Assert.Equal(Severity.Error, found.Severity);
        Assert.Contains(named, found.Message, StringComparison.Ordinal);
    }

    [Theory, Trait("Tracker", "FN-07")]
    [InlineData("synth", "  voice { mode mono }\n")]
    [InlineData("synth", "  voice { mode mono  duplicate off }\n")]
    [InlineData("synth", "  voice { mode poly  new-note cut }\n")]
    [InlineData("sampler", "  voice { new-note off  duplicate all }\n")]
    public void What_has_something_to_say_is_accepted(string type, string body) =>
        Assert.DoesNotContain(Song(type, body).Diagnostics, d => d.Code == "AMP7135");
}
