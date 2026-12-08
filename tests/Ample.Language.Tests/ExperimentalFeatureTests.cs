namespace Ample.Language.Tests;

/// <summary>A feature that is implemented but not shipped (sections inside a block) is switched on by the environment variable AMPLE_EXPERIMENTAL
/// or the project setting experimental, and says so.</summary>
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

    private static IReadOnlyList<Diagnostic> Check(params string[]? project) => Parser.Parse(
        "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nvoicebox box {\n  voice kick { }\n  level 3\n}\n",
        Spec, new ParseOptions { Experimental = project }).Diagnostics;

    [Fact]
    public void Both_off_the_feature_is_refused_as_before()
    {
        IReadOnlyList<Diagnostic> found = Check();
        Assert.Contains(found, d => d.Code == "AMP6020");
        Assert.DoesNotContain(found, d => d.Code is "AMP6021" or "AMP6022");
    }

    [Theory]
    [InlineData("sections")]
    [InlineData("all")]
    [InlineData("Sections")]
    public void The_project_setting_switches_it_on_and_an_info_says_it_is_experimental(string name)
    {
        IReadOnlyList<Diagnostic> found = Check(name);
        Assert.DoesNotContain(found, d => d.Code == "AMP6020");
        Diagnostic info = Assert.Single(found, d => d.Code == "AMP6021");
        Assert.Equal(Severity.Info, info.Severity);
    }

    [Theory]
    [InlineData("sections")]
    [InlineData("all")]
    [InlineData("assert,sections")]
    public void The_environment_variable_switches_it_on_too(string value)
    {
        using IDisposable variable = SyntaxGate.UseVariable(value);
        IReadOnlyList<Diagnostic> found = Check();
        Assert.DoesNotContain(found, d => d.Code == "AMP6020");
        Assert.Single(found, d => d.Code == "AMP6021");
    }

    [Fact]
    public void The_switch_of_one_parse_does_not_leak_into_the_next()
    {
        _ = Check("sections");
        Assert.Contains(Check(), d => d.Code == "AMP6020");
        using IDisposable none = SyntaxGate.UseVariable(string.Empty);
        Assert.Equal(SyntaxFeatures.None, SyntaxGate.EnvironmentFeatures);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("sectons")]
    public void An_unknown_name_gives_a_warning_that_lists_the_known_ones_and_switches_nothing_on(string name)
    {
        IReadOnlyList<Diagnostic> found = Check(name);
        Diagnostic warning = Assert.Single(found, d => d.Code == "AMP6022");
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Contains("sections", warning.Hint, StringComparison.Ordinal);
        Assert.Contains(found, d => d.Code == "AMP6020");

        using IDisposable variable = SyntaxGate.UseVariable(name);
        Assert.Single(Check(), d => d.Code == "AMP6022");
    }

    [Fact]
    public void The_filter_model_is_gated_by_the_same_switch_and_says_so()
    {
        const string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nfilter f {\n  model ladder\n  cutoff 800 Hz\n}\n";
        Assert.Contains(Parser.Parse(song, Corpus.Spec).Diagnostics, d => d.Code == "AMP6020");
        IReadOnlyList<Diagnostic> on = Parser.Parse(song, Corpus.Spec, new ParseOptions { Experimental = ["sections"] }).Diagnostics;
        Assert.DoesNotContain(on, d => d.Code == "AMP6020");
        Assert.Single(on, d => d.Code == "AMP6021");
    }

    [Fact]
    public void A_feature_that_is_shipped_is_not_an_unknown_name()
    {
        Assert.DoesNotContain(Check("observe"), d => d.Code == "AMP6022");
    }
}
