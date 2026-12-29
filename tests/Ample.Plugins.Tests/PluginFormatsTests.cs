using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>What each plugin format can do is one table: the docs are made from it and the refusals read it (PLA-3, PLA-11).</summary>
public sealed class PluginFormatsTests
{
    private static readonly string Page = Path.Combine(Ample.Testing.RepoRoot.Folder, "docs", "plugin-formats.md");

    private static InstalledPlugin Of(string format, bool old = false) =>
        new("x.y", "Y", "1.0", string.Empty, "folder", "glue", [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        {
            Kind = "effect",
            OldHost = old,
            Foreign = format.Length == 0 ? null : new ForeignPlugin(format, "file", "hash", 0, "uid", "1.0", "maker", 64, true, true, []),
        };

    [Fact]
    public void The_page_of_the_docs_has_the_table_of_the_code()
    {
        string text = File.ReadAllText(Page).ReplaceLineEndings("\n");
        int table = text.IndexOf("| |", StringComparison.Ordinal);
        string head = table < 0 ? text.TrimEnd() + "\n\n" : text[..table];
        if (Environment.GetEnvironmentVariable("AMPLE_UPDATE_PLUGIN_FORMATS") == "1") File.WriteAllText(Page, head + PluginFormats.Markdown());
        Assert.Equal(head + PluginFormats.Markdown(), File.ReadAllText(Page).ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("vst3", false, "key", false, true)]
    [InlineData("vst3", false, "key", true, false)]
    [InlineData("vst3", false, "in", false, false)]
    [InlineData("vst3", true, "key", false, false)]
    [InlineData("clap", false, "key", false, false)]
    [InlineData("legacy", false, "key", false, false)]
    [InlineData("", false, "key", false, false)]
    public void Only_a_VST3_plugin_with_a_connected_key_is_started_with_the_input_for_it(string format, bool old, string input, bool disabled, bool starts)
    {
        BlockNode block = new() { Type = "plugin-effect", Name = "duck" };
        block.Froms.Add(new FromLine("kick", "audio", input, 1, "kick", "audio", input) { Disabled = disabled });
        Assert.Equal(starts, PluginFormats.StartsWithKey(Of(format, old), block));
    }

    [Theory]
    [InlineData("clap", false, 2, false)]
    [InlineData("clap", false, 1, true)]
    [InlineData("vst3", false, 2, false)]
    [InlineData("vst3", false, 1, true)]
    [InlineData("vst3", true, 2, true)]
    [InlineData("legacy", false, 2, true)]
    [InlineData("", false, 1, false)]
    public void A_key_that_goes_nowhere_gives_a_warning(string format, bool old, int inputs, bool warns) =>
        Assert.Equal(warns, PluginFormats.KeyLeftOut(Of(format, old), inputs) is not null);
}
