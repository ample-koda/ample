namespace Ample.Language.Tests;

/// <summary><see cref="Layers"/>: a second instrument on the same notes.</summary>
public sealed class LayersTests
{
    private const string Song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip n at 1 for 8 {\n  notes 1:0:1:60:90\n}\n\nsynth lead at 3 for 2, 7 for 2 {\n  from n.notes -> notes\n}\n\nsynth alone {\n}\n\n"
        + "mixer mix {\n  inputs 6\n  from lead.audio -> audio1\n  from alone.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static SongEditContext Context => new(Corpus.Spec, t => Parser.Parse(t, Corpus.Spec), () => new ParseOptions());

    [Theory]
    [InlineData("synth")]
    [InlineData("bass")]
    [InlineData("gm")]
    [InlineData("opl")]
    public void A_layer_reads_the_notes_in_the_same_bars_and_goes_to_the_mixer(string type)
    {
        SongEditResult made = Layers.Add(Song, Context, "lead", type);
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parser.Parse(made.Text!, Corpus.Spec);
        BlockNode layer = doc.Blocks.Single(b => b.Name == "lead-" + type);
        Assert.Equal(type, layer.Type);
        Assert.Equal([(3, 2), (7, 2)], layer.Parts.Select(p => (p.At, p.Length)));
        Assert.Equal(("n", "notes"), layer.Froms.Select(f => (f.Block, f.RawInput)).Single());
        Assert.Contains(doc.Blocks.Single(b => b.Name == "mix").Froms, f => f.Block == layer.Name);
        Assert.Contains(doc.Blocks.Single(b => b.Name == "mix").Froms, f => f.Block == "lead");   // the first one plays on
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Only_notes_can_be_layered_and_only_by_what_plays_notes()
    {
        Assert.False(Layers.Add(Song, Context, "alone", "synth").Ok);
        Assert.False(Layers.Add(Song, Context, "gone", "synth").Ok);
        Assert.False(Layers.Add(Song, Context, "lead", "reverb").Ok);
        Assert.False(Layers.Add(Song, Context, "lead", "import-audio").Ok);
    }
}
