namespace Ample.Language.Tests;

/// <summary>A block type may have other names (aliases in its template): the parser reads them as the type, so meow is the same block as miauw.</summary>
public sealed class BlockTypeAliasTests
{
    private static SpecData Spec => Corpus.Spec;

    private static AmpleDocument Song(string type) => Parser.Parse(
        "composition \"t\" { ample 1  tempo 120  master-seed 1 }\nmidi-clip line at 1 for 1 {\n  notes 1:0:1:72:100\n}\n" + type
        + " cat {\n  voice Milo\n  meow 0.8\n  from line.notes -> notes\n}\nmaster out {\n  from cat.audio -> audio\n}\n", Spec);

    [Fact]
    public void Meow_is_read_as_the_miauw_block()
    {
        AmpleDocument meow = Song("meow"), miauw = Song("miauw");
        BlockNode cat = meow.Blocks.Single(b => b.Name == "cat"), same = miauw.Blocks.Single(b => b.Name == "cat");
        Assert.Equal("miauw", cat.Type);
        Assert.DoesNotContain(meow.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(miauw.Diagnostics.Select(d => d.Code), meow.Diagnostics.Select(d => d.Code));
        Assert.Equal(same.Parameters.Select(p => (p.Name, p.Value)), cat.Parameters.Select(p => (p.Name, p.Value)));
    }

    [Fact]
    public void An_alias_is_never_the_id_of_a_template_nor_the_alias_of_two()
    {
        string[] aliases = [.. Spec.Templates.Values.SelectMany(t => t.Aliases)];
        Assert.Contains("meow", aliases);
        Assert.All(aliases, a => Assert.False(Spec.Templates.ContainsKey(a), $"{a} is also a template"));
        Assert.Equal(aliases.Length, aliases.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("miauw", Spec.TypeOf("meow"));
        Assert.Equal("synth", Spec.TypeOf("synth"));
        Assert.Equal("nonsense", Spec.TypeOf("nonsense"));
    }

    [Fact]
    public void An_unknown_type_is_still_an_error() => Assert.Contains(Song("miaauw").Diagnostics, d => d.Code == "AMP2001");
}
