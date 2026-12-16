using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

public sealed class PluginControlSuggestionTests
{
    private static InstalledPlugin Read(string paramsJson)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-ctl-" + Guid.NewGuid().ToString("N"));
        try
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "a.b", "1.0.0")).FullName;
            File.WriteAllText(Path.Combine(folder, "p.exe"), "x");
            File.WriteAllText(Path.Combine(folder, "plugin.json"),
                "{\"standard\":\"0.1\",\"id\":\"a.b\",\"version\":\"1.0.0\",\"kind\":\"instrument\","
                + "\"entry\":{\"windows\":\"p.exe\",\"linux\":\"p.exe\",\"macos\":\"p.exe\"}," + $"\"params\":[{paramsJson}]}}");
            return StandardPlugins.Read(folder);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_valid_suggestion_is_kept_without_a_warning()
    {
        InstalledPlugin p = Read("{\"id\":\"x\",\"min\":0,\"max\":1,\"default\":0,\"control\":\"fader\",\"style\":\"alt\"}");
        Assert.Empty(p.Warnings);
        ResolvedControl c = PluginControlHints.Resolve(p.Params[0]);
        Assert.Equal(("fader", true), (c.Kind, c.Alt));
    }

    [Fact]
    public void An_unknown_control_gives_a_warning_and_the_host_chooses()
    {
        InstalledPlugin p = Read("{\"id\":\"x\",\"min\":0,\"max\":1,\"default\":0,\"control\":\"dial\"}");
        Assert.Contains("'dial' is not known", Assert.Single(p.Warnings), StringComparison.Ordinal);
        Assert.Equal("knob", PluginControlHints.Resolve(p.Params[0]).Kind);
    }

    [Fact]
    public void A_control_that_does_not_fit_gives_a_warning_and_the_host_chooses()
    {
        InstalledPlugin p = Read("{\"id\":\"x\",\"min\":0,\"max\":1,\"default\":0,\"control\":\"wave\"}");
        Assert.Contains("does not fit", Assert.Single(p.Warnings), StringComparison.Ordinal);
        Assert.Equal("knob", PluginControlHints.Resolve(p.Params[0]).Kind);
    }

    [Fact]
    public void An_unknown_style_gives_a_warning_and_the_standard_look_is_used()
    {
        InstalledPlugin p = Read("{\"id\":\"x\",\"min\":0,\"max\":1,\"default\":0,\"style\":\"neon\"}");
        Assert.Contains("'neon' is not known", Assert.Single(p.Warnings), StringComparison.Ordinal);
        Assert.False(PluginControlHints.Resolve(p.Params[0]).Alt);
    }
}
