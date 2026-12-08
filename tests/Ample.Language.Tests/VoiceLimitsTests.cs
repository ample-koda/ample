namespace Ample.Language.Tests;

/// <summary>The maximums of the voice engine (plan instrument-depth D3): defaults, the project's own values, the ceiling, and a song over the limit.</summary>
public sealed class VoiceLimitsTests
{
    [Fact]
    public void A_project_raises_or_lowers_a_limit_but_never_above_the_ceiling()
    {
        Assert.Equal(8, VoiceLimits.Max("oscillators", null));
        Assert.Equal(12, VoiceLimits.Max("oscillators", new Dictionary<string, string> { ["oscillators"] = "12" }));
        Assert.Equal(2, VoiceLimits.Max("oscillators", new Dictionary<string, string> { ["oscillators"] = "2" }));
        Assert.Equal(64, VoiceLimits.Max("oscillators", new Dictionary<string, string> { ["oscillators"] = "1000" }));
        Assert.Equal(8, VoiceLimits.Max("oscillators", new Dictionary<string, string> { ["oscillators"] = "0" }));
        Assert.Equal(8, VoiceLimits.Max("oscillators", new Dictionary<string, string> { ["oscillators"] = "99999999999999999999" }));
        Assert.Throws<ArgumentException>(() => VoiceLimits.Max("bogus", null));
        Assert.Equal(3, VoiceLimits.Problems(new Dictionary<string, string> { ["oscillators"] = "1000", ["bogus"] = "1", ["unison"] = "-1", ["filters"] = "2" }).Count);
    }

    [Fact]
    public void Over_a_limit_says_the_option_the_value_the_maximum_and_the_setting()
    {
        Assert.Null(VoiceLimits.Over("unison", 16, null, "lead"));
        string message = VoiceLimits.Over("unison", 17, null, "lead")!;
        Assert.Contains("17 unison", message, StringComparison.Ordinal);
        Assert.Contains("allows 16", message, StringComparison.Ordinal);
        Assert.Contains("raise limits.unison in the project settings (at most 64)", message, StringComparison.Ordinal);
        Assert.Contains("64 is the most this machine allows", VoiceLimits.Over("unison", 65, new Dictionary<string, string> { ["unison"] = "64" }, "lead")!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_product_of_counts_is_counted_as_a_long()
    {
        Assert.Equal(8 * 16 * 64, VoiceLimits.Product(8, 16, 64));
        Assert.Equal(-1, VoiceLimits.Product(64, 64, 512));
        Assert.Equal(-1, VoiceLimits.Product(int.MaxValue, int.MaxValue, 2));
    }

    private static readonly SpecData Spec = Corpus.Spec.WithTemplates([new TemplateSpec(
        "osctest", "Osc test", "stable", "2.0", false, null, [], [new PortSpec("audio", "audio", false)],
        new Dictionary<string, string>(), new Dictionary<string, TemplateParameterSpec>(), "test")
    {
        Sections = [new SectionSpec("osc", "number", [new SectionSpec("filter", "number", [], "filters")], "oscillators")],
    }]);

    private static IReadOnlyList<Diagnostic> Check(int oscillators, int filters, IReadOnlyDictionary<string, string>? limits)
    {
        string inner = string.Concat(Enumerable.Range(1, filters).Select(f => $"  filter {f} {{ cutoff 1 }}"));
        string body = string.Concat(Enumerable.Range(1, oscillators).Select(i => $"  osc {i} {{ wave saw{(i == 1 ? inner : string.Empty)} }}\n"));
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        return Parser.Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nosctest lead {\n" + body + "}\n", Spec, new ParseOptions { ProjectLimits = limits }).Diagnostics;
    }

    [Fact]
    public void A_song_over_the_projects_limit_fails_with_the_setting_to_raise()
    {
        Assert.DoesNotContain(Check(8, 3, null), d => d.Code == "AMP1126");
        Diagnostic d = Assert.Single(Check(9, 3, null), d => d.Code == "AMP1126");
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("limits.oscillators", d.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Check(9, 3, new Dictionary<string, string> { ["oscillators"] = "9" }), d => d.Code == "AMP1126");
        Assert.Single(Check(3, 3, new Dictionary<string, string> { ["oscillators"] = "2" }), d => d.Code == "AMP1126");
        Assert.Single(Check(1, 4, null), d => d.Code == "AMP1126" && d.Message.Contains("limits.filters", StringComparison.Ordinal));
    }
}
