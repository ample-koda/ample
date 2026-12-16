namespace Ample.Language.Tests;

/// <summary>The plugin switch of a song: features { plugins on } in the composition line, and unknown feature switches from ample 3.</summary>
public sealed class PluginSwitchTests
{
    private const string Block = "\nplugin-instrument p at 1 for 1 {\n  plugin \"clap.example.synth\"\n}\n";

    private static string Song(string ample, string features) =>
        $"composition \"x\" {{ ample {ample}  tempo 100  master-seed 1{features} }}\n" + Block;

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    [Fact]
    public void The_features_in_the_composition_line_switch_plugins_on()
    {
        AmpleDocument doc = Parse(Song("3", "  features { plugins on }"));
        Assert.True(doc.Features["plugins"]);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP1152");
    }

    [Fact]
    public void A_plugin_block_without_the_switch_warns_once_in_ample_2_and_the_fix_adds_it()
    {
        string text = Song("2", string.Empty) + Block.Replace(" p ", " q ", StringComparison.Ordinal);
        Diagnostic warning = Assert.Single(Parse(text).Diagnostics, d => d.Code == "AMP1152");
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.NotNull(warning.Fix);
        Assert.Contains("features { plugins on }", warning.Fix!.Text);
    }

    [Fact]
    public void Plugins_are_on_by_default_in_ample_3_and_off_in_ample_2()
    {
        // owner 2026-12-16: the float takes and the plugins default moved from ample 4 into ample 3
        Assert.DoesNotContain(Parse(Song("3", string.Empty)).Diagnostics, d => d.Code == "AMP1152");
        Assert.True(AmpleVersions.PluginsOn(Parse(Song("3", string.Empty))));
        Assert.False(AmpleVersions.PluginsOn(Parse(Song("2", string.Empty))));
        Assert.True(AmpleVersions.PluginsOn(Parse(Song("2", "  features { plugins on }"))));
        Assert.Equal(3, AmpleVersions.PluginsOnByDefaultFrom);
    }

    [Fact]
    public void Plugins_switched_off_in_the_song_warn_like_no_switch()
    {
        Assert.Contains(Parse(Song("3", "  features { plugins off }")).Diagnostics, d => d.Code == "AMP1152");
    }

    [Fact]
    public void An_unknown_feature_switch_is_a_warning_from_ample_3_and_an_error_before()
    {
        Assert.Equal(Severity.Warning, Assert.Single(Parse(Song("3", "  features { nope on }")).Diagnostics, d => d.Code == "AMP1004").Severity);
        Assert.Equal(Severity.Error, Assert.Single(Parse(Song("2", "  features { nope on }")).Diagnostics, d => d.Code == "AMP1004").Severity);
    }

    [Fact]
    public void The_composition_line_with_features_is_written_back_as_read()
    {
        const string Line = "composition \"x\" { ample 3  tempo 100  master-seed 1  features { plugins on } }";
        CompositionLine.Parts parts = CompositionLine.Read(Line)!;
        Assert.Equal("plugins on", parts.Features!.Trim());
        Assert.Equal(Line, CompositionLine.Format(parts));
    }
}
