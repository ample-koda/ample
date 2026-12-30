namespace Ample.Language.Tests;

/// <summary>An effect put into and taken out of a chain whose blocks stand on one line, with two cables on the line of the bus (one name is the start of the other).</summary>
public sealed class OneLineEffectTests
{
    private const string Song = "composition \"demo\" { ample 4  tempo 92  master-seed 1 }\nsynth pad at 1 for 4 { gain -3 dB }\nsynth pad2 at 1 for 4 { gain -6 dB }\n"
        + "bus mix { gains \"0 -3\"; from pad2.audio -> audio2; from pad.audio -> audio1 }\nmaster out { from mix.audio -> audio }\n";

    private static string[] Reads(string text, string block)
    {
        AmpleDocument doc = Parser.Parse(text, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode node = doc.Blocks.Single(b => b.Name == block);
        return [.. node.Froms.Select(f => $"{f.Block}.{f.Output}->{f.Input}").Order(StringComparer.Ordinal), .. node.Parameters.Select(p => p.Name + "=" + p.Value)];
    }

    [Fact]
    public void An_effect_goes_in_and_out_of_a_chain_on_one_line()
    {
        string? inserted = Edits.InsertEffectAfter(Song, Corpus.Spec, "pad", "reverb", "room", [], out string? error);
        Assert.Null(error);
        Assert.Equal(["pad.audio->in"], Reads(inserted!, "room").Where(r => r.Contains("->", StringComparison.Ordinal)));
        Assert.Equal(["pad2.audio->in2", "room.out->in1", "gains=0 -3"], Reads(inserted!, "mix"));
        Assert.Equal(["gain=-3 dB"], Reads(inserted!, "pad"));
        string? back = Edits.BypassEffect(inserted!, Corpus.Spec, "room", out error);
        Assert.Null(error);
        Assert.Equal(["pad.audio->in1", "pad2.audio->in2", "gains=0 -3"], Reads(back!, "mix"));
        Assert.DoesNotContain("room", back!, StringComparison.Ordinal);
        Assert.Equal(["gain=-6 dB"], Reads(back!, "pad2"));
    }

    [Fact]
    public void An_effect_behind_the_block_whose_name_starts_the_other_name_leaves_the_other_cable()
    {
        string? inserted = Edits.InsertEffectAfter(Song, Corpus.Spec, "pad2", "delay", "echo", [], out string? error);
        Assert.Null(error);
        Assert.Equal(["echo.out->in2", "pad.audio->in1", "gains=0 -3"], Reads(inserted!, "mix"));
    }
}
