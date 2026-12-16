using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Plugins.Tests;

/// <summary>Plugin blocks run only when the machine and the song switch plugins on.</summary>
[Collection("ProcessWide")]
public sealed class PluginPolicyTests
{
    private static AmpleDocument Parse(string head) =>
        Parser.Parse($"composition \"x\" {{ {head} }}\n\nplugin-instrument p at 1 for 1 {{\n  plugin \"clap.example.synth\"\n}}\n", Paths.Spec);

    [Fact]
    public void A_song_in_ample_2_has_plugins_off_unless_it_says_on_and_ample_3_has_them_on()
    {
        Assert.Equal("AMP5004", PluginPolicy.Off("plugin-instrument", Parse("ample 2  tempo 100  master-seed 1"))![..7]);
        Assert.Null(PluginPolicy.Off("plugin-instrument", Parse("ample 2  tempo 100  master-seed 1  features { plugins on }")));
        Assert.Equal("AMP5004", PluginPolicy.Off("plugin-effect", Parse("ample 2  tempo 100  master-seed 1  features { plugins off }"))![..7]);
        Assert.Null(PluginPolicy.Off("plugin-instrument", Parse("ample 3  tempo 100  master-seed 1")));
    }

    [Fact]
    public void Other_blocks_are_not_held_back()
    {
        Assert.Null(PluginPolicy.Off("reverb", Parse("ample 3  tempo 100  master-seed 1")));
    }

    [Fact]
    public void The_machine_switch_comes_first()
    {
        try
        {
            PluginPolicy.MachineSwitchedOff = true;
            Assert.StartsWith("AMP5003", PluginPolicy.Off("plugin-instrument", Parse("ample 3  tempo 100  master-seed 1  features { plugins on }")));
        }
        finally
        {
            PluginPolicy.MachineSwitchedOff = false;
        }
    }
}
