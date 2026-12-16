using Ample.Language;
using Ample.Server.Lite;

namespace Ample.Server.Tests;

/// <summary>Remix refuses instrument plugins (the Standard), also inside a component.</summary>
public sealed partial class LiteTests
{
    [Theory]
    [InlineData("plugin-instrument p {\n}\n")]
    [InlineData("component Cat {\n  plugin-instrument p {\n  }\n}\n")]
    public void A_song_with_an_instrument_plugin_is_refused(string blocks)
    {
        string text = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n" + blocks;
        AmpleDocument doc = Parser.Parse(text, spec);
        Assert.Equal("AMPL911", Assert.Throws<LiteRejectedException>(() => LitePolicy.CheckSong(new Dictionary<string, string> { ["a.amplet"] = text }, doc, spec, Limits)).Code);
    }

    // the plugin settings are free text: an ample 1 song keeps a ";" in them, as 0.1.32 read the rest of the line (the template marks it "prose")
    [Fact]
    public void The_settings_of_an_instrument_plugin_take_the_rest_of_the_line_in_ample_1()
    {
        const string text = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\nplugin-instrument p {\n  settings a=1; b=2\n}\n";
        AmpleDocument doc = Parser.Parse(text, spec);
        Assert.Equal("a=1; b=2", doc.Blocks.Single().Parameters.Single(x => x.Name == "settings").Value.Trim());
    }
}
