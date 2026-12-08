using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

public sealed class SynthEditingFmTests
{
    private const string Song = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nsynth fm {\n  op 1 { wave sine  output 100 % }\n  op 2 { wave sine }\n"
        + "  link 1 { from 2  to 1 }\n  lfo 1 { rate 2 Hz }\n  filter 1 { cutoff 800 Hz }\n  mod 1 { from lfo1  to op1.level  amount 20 % }\n}\n";

    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
    }

    [Theory]
    [InlineData("op", "  op 3 { wave sine  ratio 1  level 100 %  output 0 % }\n")]
    [InlineData("link", "  link 2 { from 2  to 1  type phase  index 1 }\n")]
    [InlineData("algorithm", "  algorithm { number 1  index 1 }\n")]
    public void Op_link_and_algorithm_are_added(string kind, string line)
    {
        (string? added, string? error) = SynthEditing.Add(Parse(Song), Song, "fm", kind);
        Assert.Null(error);
        Assert.Contains(line, added, StringComparison.Ordinal);
    }

    [Fact]
    public void A_second_algorithm_is_refused()
    {
        (string? added, _) = SynthEditing.Add(Parse(Song), Song, "fm", "algorithm");
        (string? again, string? error) = SynthEditing.Add(Parse(added!), added!, "fm", "algorithm");
        Assert.Null(again);
        Assert.Contains("already", error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_destinations_are_the_engine_list_with_the_written_numbers()
    {
        BlockNode block = Parse(Song).Blocks.Single(b => b.Name == "fm");
        IReadOnlyList<string> list = SynthEditing.ModDestinationList(block, "synth");
        string[] expected = ["op1.level", "op2.level", "op1.feedback", "op2.detune", "link1.index", "link1.depth", "filter1.cutoff", "lfo1.rate", "amp.level", "filters.mix"];
        foreach (string path in expected) Assert.Contains(path, list);
        Assert.DoesNotContain("op3.level", list);
        Assert.DoesNotContain("osc1.pitch", list);
        Assert.Equal(list.Count, list.Distinct().Count());
    }

    [Fact]
    public void A_sampler_gets_only_the_destinations_of_its_template()
    {
        const string sampler = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nsampler p {\n  filter 1 { cutoff 800 Hz }\n  lfo 1 { rate 2 Hz }\n  mod 1 { from lfo1  to amp.level }\n}\n";
        BlockNode block = Parse(sampler).Blocks.Single(b => b.Name == "p");
        IReadOnlyList<string> list = SynthEditing.ModDestinationList(block, "sampler");
        Assert.Equal(["amp.level", "amp.pan", "amp.pitch", "filter1.cutoff", "filter1.resonance", "lfo1.depth"], list.Order(StringComparer.Ordinal));
        BlockNode shaped = Parse(sampler.Replace("  mod 1", "  shaper { type soft }\n  mod 1", StringComparison.Ordinal)).Blocks.Single(b => b.Name == "p");
        IEnumerable<string> shaper = SynthEditing.ModDestinationList(shaped, "sampler").Where(d => d.StartsWith("shaper.", StringComparison.Ordinal));
        Assert.Equal(["shaper.bias", "shaper.drive", "shaper.mix"], shaper.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_mod_destination_row_and_the_choice_rows_carry_their_choices()
    {
        TemplateSpec synth = Spec.Templates["synth"];
        BlockNode block = Parse(Song).Blocks.Single(b => b.Name == "fm");
        IReadOnlyList<SectionRow> rows = SectionRows.Of(block, synth).SelectMany(g => g.Rows).ToList();
        SectionRow to = rows.First(r => r.Path == "mod1.to");
        Assert.Contains("op2.level", to.Choices!);
        SectionRow wave = rows.First(r => r.Path == "op1.wave");
        Assert.Contains("drawn", wave.Choices!);
        Assert.Null(rows.First(r => r.Path == "op1.ratio").Choices);
    }
}
