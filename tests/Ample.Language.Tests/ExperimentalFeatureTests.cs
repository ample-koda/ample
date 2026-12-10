namespace Ample.Language.Tests;

/// <summary>
/// The experimental gate after the owner's decision of 2026-12-10 (every implemented feature ships until further notice): sections inside a block parse
/// without a switch and without a note, the names in AMPLE_EXPERIMENTAL or the project setting experimental are still read (a shipped name is accepted
/// and switches nothing, an unknown one is a warning), and a build whose gate leaves a feature off still refuses it with AMP6020.
/// </summary>
public sealed class ExperimentalFeatureTests
{
    private static readonly SpecData Spec = Corpus.Spec.WithTemplates([new TemplateSpec(
        "voicebox", "Voice box", "stable", "2.0", false, null, [], [new PortSpec("audio", "audio", false)],
        new Dictionary<string, string> { ["level"] = "0" },
        new Dictionary<string, TemplateParameterSpec> { ["level"] = new("level", "Level", "text", "0", null, false, false) },
        "test")
    {
        Sections = [new SectionSpec("voice", "name", []), new SectionSpec("amp", "none", [])],
        SectionsSince = "2.0",
    }]);

    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nvoicebox box {\n  voice kick { }\n  level 3\n}\n";

    private static IReadOnlyList<Diagnostic> Check(params string[]? project) => Parser.Parse(Song, Spec, new ParseOptions { Experimental = project }).Diagnostics;

    [Fact]
    public void Sections_are_shipped_and_parse_without_a_switch_or_a_note()
    {
        Assert.Equal(SyntaxFeatures.None, SyntaxGate.Experimental);
        IReadOnlyList<Diagnostic> found = Check();
        Assert.DoesNotContain(found, d => d.Code is "AMP6020" or "AMP6021" or "AMP6022");
    }

    [Theory]
    [InlineData("sections")]
    [InlineData("all")]
    [InlineData("Sections")]
    [InlineData("observe")]
    public void A_shipped_name_in_the_project_setting_is_accepted_and_changes_nothing(string name)
    {
        Assert.DoesNotContain(Check(name), d => d.Code is "AMP6020" or "AMP6021" or "AMP6022");
    }

    [Theory]
    [InlineData("sections")]
    [InlineData("all")]
    [InlineData("assert,sections")]
    public void A_shipped_name_in_the_environment_variable_is_accepted_too(string value)
    {
        using IDisposable variable = SyntaxGate.UseVariable(value);
        Assert.DoesNotContain(Check(), d => d.Code is "AMP6020" or "AMP6021" or "AMP6022");
        Assert.Equal(SyntaxFeatures.None, SyntaxGate.EnvironmentFeatures);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("sectons")]
    public void An_unknown_name_gives_a_warning_that_says_nothing_is_experimental(string name)
    {
        IReadOnlyList<Diagnostic> found = Check(name);
        Diagnostic warning = Assert.Single(found, d => d.Code == "AMP6022");
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Contains("every feature is on", warning.Hint, StringComparison.Ordinal);
        Assert.DoesNotContain(found, d => d.Code == "AMP6020");

        using IDisposable variable = SyntaxGate.UseVariable(name);
        Assert.Single(Check(), d => d.Code == "AMP6022");
    }

    [Fact]
    public void A_build_whose_gate_leaves_sections_off_still_refuses_them_and_the_filter_model()
    {
        // the mechanism stays for a later feature: a gate without the feature gives AMP6020, never a block that parses and is ignored
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped & ~SyntaxFeatures.Sections);
        Assert.Contains(Check(), d => d.Code == "AMP6020");
        const string filter = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nfilter f {\n  model ladder\n  cutoff 800 Hz\n}\n";
        Assert.Contains(Parser.Parse(filter, Corpus.Spec).Diagnostics, d => d.Code == "AMP6020");
    }

    [Fact]
    public void The_filter_model_is_shipped_with_the_sections()
    {
        const string filter = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nfilter f {\n  model ladder\n  cutoff 800 Hz\n}\n";
        Assert.DoesNotContain(Parser.Parse(filter, Corpus.Spec).Diagnostics, d => d.Code is "AMP6020" or "AMP6021");
    }
}
