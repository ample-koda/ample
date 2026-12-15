namespace Ample.Language.Tests;

/// <summary>
/// Seal hash format 2: the ample line of a component file is part of the semantic hash, a seal of format 1 is still checked by its own rules,
/// and the hash of a diamond does not depend on the order of the calls.
/// </summary>
public sealed class ComponentSealFormatTests
{
    private const string Body = "component koda.notes.up version 1.0.0 {\n  id \"demo.koda.notes.up\"\n  input source: Notes\n  output notes: Notes\n\n"
        + "  process {\n    emit source |> shift(1)\n  }\n}\n";

    private static string File(int ample) => $"ample {ample}\n\n{Body}";

    private static ComponentDefinition Only(string text) => Assert.Single(Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false }).Components);

    private static string Sealed(string text)
    {
        ComponentEditResult result = ComponentEdits.Seal(text, "koda.notes.up", null, Corpus.Spec);
        Assert.True(result.Ok, result.Message);
        return result.Text;
    }

    [Fact]
    public void Changing_only_the_ample_line_of_a_sealed_file_makes_the_seal_invalid()
    {
        string sealedText = Sealed(File(1));
        Assert.Contains("format 2", sealedText, StringComparison.Ordinal);
        Assert.Equal(SealState.Valid, ComponentHashing.Check(Only(sealedText), []).State);
        SealCheck changed = ComponentHashing.Check(Only(sealedText.Replace("ample 1", "ample 3", StringComparison.Ordinal)), []);
        Assert.Equal(SealState.Invalid, changed.State);
        Assert.Contains("sealed version is immutable", changed.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void The_ample_line_is_in_the_semantic_hash()
    {
        Assert.Equal(1, Only(File(1)).AmpleVersion);
        Assert.Equal(3, Only(File(3)).AmpleVersion);
        Assert.NotEqual(ComponentHashing.Semantic(Only(File(1)), []), ComponentHashing.Semantic(Only(File(3)), []));
        Assert.Equal(ComponentHashing.Semantic(Only(File(1)), []), ComponentHashing.Semantic(Only(Body), []));   // a file without the line is ample 1
    }

    /// <summary>A seal as AMPLE wrote it before hash format 2: made with the rules of format 1 and without a format line.</summary>
    private static string LegacySealed(string text)
    {
        ComponentDefinition d = Only(text);
        using IDisposable scope = ComponentHashing.UseFormat(1);
        string payload = ComponentHashing.Payload(d, []), semantic = ComponentHashing.Semantic(d, []);
        string[] seal = [.. ComponentHashing.SealLines(payload, semantic).Where(l => !l.Contains("format ", StringComparison.Ordinal))];
        int close = text.LastIndexOf('}');
        return text[..close] + string.Join('\n', seal) + "\n}\n";
    }

    [Fact]
    public void A_seal_of_format_1_still_verifies_by_the_old_rule_and_says_that_it_does_not_cover_the_ample_line()
    {
        string legacy = LegacySealed(File(1));
        Assert.DoesNotContain("format ", legacy, StringComparison.Ordinal);
        ComponentDefinition d = Only(legacy);
        Assert.Equal(1, d.Seal!.Format);
        SealCheck check = ComponentHashing.Check(d, []);
        Assert.Equal(SealState.Valid, check.State);
        Assert.Equal(ComponentHashing.LegacyNote, check.Reason);
        Assert.Equal(d.Seal.Semantic, check.Semantic);   // a pin in ample.lock that was made from the old hash still matches
        SealCheck edited = ComponentHashing.Check(Only(legacy.Replace("shift(1)", "shift(2)", StringComparison.Ordinal)), []);
        Assert.Equal(SealState.Invalid, edited.State);   // the old seal still catches a change of the process
        Assert.Contains("old hash format 1", edited.Reason, StringComparison.Ordinal);
        string resealed = Sealed(legacy);   // sealing again moves it to format 2
        Assert.Contains("format 2", resealed, StringComparison.Ordinal);
        Assert.Equal(SealState.Invalid, ComponentHashing.Check(Only(resealed.Replace("ample 1", "ample 3", StringComparison.Ordinal)), []).State);
    }

    [Fact]
    public void A_seal_of_a_newer_format_than_this_AMPLE_knows_is_refused_with_a_message()
    {
        SealCheck check = ComponentHashing.Check(Only(Sealed(File(1)).Replace("format 2", "format 9", StringComparison.Ordinal)), []);
        Assert.Equal(SealState.Invalid, check.State);
        Assert.Contains("format 9", check.Reason, StringComparison.Ordinal);
    }

    private static string Notes(string name, string process, int ample = 1) =>
        $"component {name} version 1.0.0 {{\n  input source: Notes\n  output notes: Notes\n  process {{\n    {process}\n  }}\n}}\n\n";

    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n";

    private static IReadOnlyList<ComponentUsage> Used(string root, string definitions)
    {
        string instances = string.Concat(new[] { root, "koda.notes.p", "koda.notes.q" }.Select(n => $"{n} use{n[(n.LastIndexOf('.') + 1)..]} at 2 for 3 {{\n  from intro.notes -> source\n}}\n"));
        ComponentExpansion expansion = ComponentExpander.Expand(Song + definitions + "midi-clip intro at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n" + instances, Corpus.Spec);
        Assert.DoesNotContain(expansion.Diagnostics, d => d.Code.StartsWith("AMP22", StringComparison.Ordinal) && d.Code is not ("AMP2211"));
        return expansion.Used;
    }

    [Theory]
    [InlineData("pq")]
    [InlineData("qp")]
    public void The_hash_of_a_diamond_does_not_depend_on_the_order_of_the_calls(string order)
    {
        string d = Notes("koda.notes.d", "emit source |> shift(7)");
        string p = Notes("koda.notes.p", "emit koda.notes.d(source) |> shift(1)");
        string q = Notes("koda.notes.q", "emit koda.notes.d(source) |> shift(2)");
        string calls = order == "pq" ? "emit koda.notes.p(source)\n    emit koda.notes.q(source)" : "emit koda.notes.q(source)\n    emit koda.notes.p(source)";
        string definitions = d + p + q + Notes("koda.notes.root", calls);
        IReadOnlyList<ComponentUsage> used = Used("koda.notes.root", definitions);
        ComponentUsage Of(string name) => used.Single(u => u.Name == name);
        // the hash of the root is the hash of its text with the hash of each callee, and a callee counts with everything it calls whatever stands beside it
        ComponentDefinition root = Assert.Single(Parser.Parse(Song + definitions, Corpus.Spec).Components, c => c.Name == "koda.notes.root");
        string expected = ComponentHashing.Semantic(root, [$"component=koda.notes.p@1.0.0:{Of("koda.notes.p").Semantic}", $"component=koda.notes.q@1.0.0:{Of("koda.notes.q").Semantic}"]);
        Assert.Equal(expected, Of("koda.notes.root").Semantic);
    }
}
