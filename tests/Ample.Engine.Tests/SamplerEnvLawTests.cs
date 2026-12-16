using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The filter of a sampler 2.0 reads env-law as the synth does: nectar moves the knob of the nectar filter instead of octaves.</summary>
public sealed class SamplerEnvLawTests
{
    private static SamplerPatch Patch(string text)
    {
        List<SectionProblem> problems = [];
        List<SectionNode> sections = [];
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (Sections.StartOf(trimmed) is null) continue;
            (SectionNode node, int end) = Sections.Read(lines, i, lines[i].Length - trimmed.Length, problems);
            sections.Add(node);
            i = end;
        }

        Assert.Empty(problems);
        return SynthPatchReader.ReadSampler("sampler", sections, EngineRig.Spec.Templates["sampler"].Sections, SampleMath.Legacy);
    }

    [Fact]
    public void A_sampler_filter_reads_env_law()
    {
        SamplerPatch nectar = Patch("filter 1 { type lowpass  model nectar-svf  cutoff 400 Hz  env-amount 30 %  env-law nectar }");
        Assert.Equal("nectar", nectar.Voice!.Filters[0].Spec.EnvelopeLaw);
        SamplerPatch plain = Patch("filter 1 { type lowpass  model nectar-svf  cutoff 400 Hz  env-amount 30 % }");
        Assert.Equal("octaves", plain.Voice!.Filters[0].Spec.EnvelopeLaw);
    }
}
