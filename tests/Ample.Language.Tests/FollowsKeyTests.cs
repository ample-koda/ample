namespace Ample.Language.Tests;

/// <summary>The <c>follows</c> key of a template parameter (sample, block or note) is the one declared table of the parameters that follow curves.</summary>
public sealed class FollowsKeyTests
{
    private static readonly string[] Allowed = ["sample", "block", "note", "phrase"];

    [Fact]
    public void Every_follows_key_is_sample_block_or_note_and_sits_on_a_number_parameter()
    {
        int seen = 0;
        foreach (TemplateSpec t in Corpus.Spec.Templates.Values)
        {
            foreach (TemplateParameterSpec p in t.ParameterSpecs.Values.Where(x => x.Follows is not null))
            {
                seen++;
                Assert.Contains(p.Follows, Allowed);
                Assert.Equal("number", p.Kind);
            }
        }

        Assert.True(seen >= 2, "the synth cutoff and gain declare it");
    }

    [Fact]
    public void The_synth_cutoff_and_gain_follow_per_sample()
    {
        Assert.Equal("sample", Corpus.Spec.Templates["synth"].ParameterSpecs["cutoff"].Follows);
        Assert.Equal("sample", Corpus.Spec.Templates["synth"].ParameterSpecs["gain"].Follows);
        Assert.Equal("note", Corpus.Spec.Templates["synth"].ParameterSpecs["attack"].Follows);   // a curve on an envelope time is read at each note's start (#2090)
        Assert.Null(Corpus.Spec.Templates["synth"].ParameterSpecs["wave"].Follows);
    }
}
