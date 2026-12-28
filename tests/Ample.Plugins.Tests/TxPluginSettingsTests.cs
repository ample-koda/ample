using System.Text.Json.Nodes;
using Ample.Plugins.Package;

namespace Ample.Plugins.Tests;

/// <summary>Security finding 174: a shared package held all plugin settings of the project, with program folders (a user name) and a server address.</summary>
[Trait("Category", "Plugins")]
public sealed class TxPluginSettingsTests
{
    private const string Settings = """
        {
          "voice-clone": { "python": "D:/work/someone/py/python.exe", "modelRoot": "", "xttsLicenceAccepted": true, "speed": 1.1 },
          "acestep": { "endpoint": "http://studio-pc:8001", "allowRemote": true, "steps": 60 },
          "not-installed": { "folder": "D:/work/someone/x" },
          "echo": {}
        }
        """;

    private static IReadOnlyList<PluginManifest> Installed() => [.. PluginHost.Discover([Paths.PluginFolder]).Plugins.Select(p => p.Manifest)];

    private static (string? Text, List<string> Left) Share(string json, params string[] used)
    {
        List<string> left = [];
        return (TxPluginSettings.Shareable(json, used.ToHashSet(StringComparer.Ordinal), Installed(), left), left);
    }

    [Fact]
    public void Only_the_used_plugins_go_along_and_nothing_of_this_machine()
    {
        (string? text, List<string> left) = Share(Settings, "voice-clone", "not-installed");
        JsonObject shared = JsonNode.Parse(text!)!.AsObject();
        Assert.Equal(["voice-clone"], shared.Select(p => p.Key));
        Assert.Equal(["speed"], shared["voice-clone"]!.AsObject().Select(p => p.Key));
        Assert.DoesNotContain("someone", text, StringComparison.Ordinal);
        Assert.DoesNotContain("studio-pc", text, StringComparison.Ordinal);
        // the person hears what stayed behind by name, never by value; an empty setting is not worth a word
        Assert.Equal(["acestep", "not-installed", "voice-clone.python", "voice-clone.xttsLicenceAccepted"], left.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(Settings)]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("not json")]
    public void A_song_without_plugins_shares_no_settings_file(string json) => Assert.Null(Share(json).Text);

    [Fact]
    public void Every_setting_of_the_machine_table_is_left_out()
    {
        foreach (PluginManifest plugin in Installed())
        {
            JsonObject own = [];
            foreach (string name in MachineSettings.Names(plugin)) own[name] = "D:/work/someone";
            if (own.Count == 0) continue;
            JsonObject all = new() { [plugin.Id] = own };
            Assert.Null(Share(all.ToJsonString(), plugin.Id).Text);
        }
    }

    // finding 215: a doubled key threw an ArgumentException at the first read of the object, which no reader caught
    [Theory]
    [InlineData("""{"voice-clone":{"speed":1},"voice-clone":{"speed":2}}""")]
    [InlineData("""{"voice-clone":{"speed":1,"speed":2}}""")]
    [InlineData("""{"voice-clone":{"speed":1},"other":[{"a":{"b":1,"b":2}}]}""")]
    public void A_doubled_key_is_a_file_that_cannot_be_read(string json)
    {
        (string? text, List<string> left) = Share(json, "voice-clone");
        Assert.Null(text);
        Assert.Equal(["plugin-settings.json (it cannot be read)"], left);

        // the approval of a program and the render read the same: nothing, never one the first value and the other the last
        string root = Directory.CreateTempSubdirectory("ample-doubled-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".ample"));
            File.WriteAllText(Path.Combine(root, ".ample", "plugin-settings.json"), json);
            Assert.Equal("{}", MachineSettings.ProjectSettings(root, "voice-clone"));
            File.WriteAllText(Path.Combine(root, ".ample", "plugin-settings.json"), """{"voice-clone":{"speed":2},"other":{"speed":2}}""");
            Assert.Equal("""{"speed":2}""", MachineSettings.ProjectSettings(root, "voice-clone"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
