using System.Security.Cryptography;
using System.Text.Json;

namespace Ample.Plugins.Tests;

/// <summary>
/// A setting marked <c>"x-toolprint": false</c> (a permission, never a part of the sound) is not in the toolprint: the voice-clone plugin gained
/// <c>allowDownloads</c> (security finding 177) and every voice take made before is still found.
/// </summary>
[Trait("Category", "Plugins")]
public sealed class ToolprintSchemaTests
{
    // the sha256 of the settings schema in the toolprint of voice-clone 0.1.6 before allowDownloads was added
    private const string Before = "4fc749134358a1a1bf626dd919bf67fa240e95247175c895c9fc8cc1b71e1c90";

    [Fact]
    public void The_voice_clone_toolprint_is_the_one_from_before_the_permission()
    {
        PluginManifest voice = Paths.Find("voice-clone").Manifest;
        Assert.Contains("allowDownloads", voice.SettingsSchemaJson, StringComparison.Ordinal);
        byte[] schema = JsonSerializer.SerializeToUtf8Bytes(PluginRenderer.ToolprintSchema(voice.SettingsSchemaJson));
        Assert.Equal(Before, Convert.ToHexStringLower(SHA256.HashData(schema)));
        Assert.Equal("0.1.6", voice.Version);
    }

    [Fact]
    public void Only_a_marked_setting_is_left_out()
    {
        const string Schema = """{"type":"object","properties":{"a":{"type":"string","x-toolprint":true},"b":{"x-toolprint":false},"c":{"default":1.50}},"additionalProperties":false}""";
        Assert.Equal(
            """{"type":"object","properties":{"a":{"type":"string","x-toolprint":true},"c":{"default":1.50}},"additionalProperties":false}""",
            JsonSerializer.Serialize(PluginRenderer.ToolprintSchema(Schema)));
        Assert.Equal("{}", JsonSerializer.Serialize(PluginRenderer.ToolprintSchema("{}")));
    }

    [Fact]
    public void The_permission_is_asked_for_as_a_setting_of_the_machine()
    {
        PluginManifest voice = Paths.Find("voice-clone").Manifest;
        Assert.Contains("allowDownloads", MachineSettings.Names(voice));   // so a song cannot set it and a project needs an approval
        Assert.Null(MachineSettings.Request(voice, """{"allowDownloads":false}"""));
        Assert.Equal("true", MachineSettings.Request(voice, """{"allowDownloads":true}""")!.Values["allowDownloads"]);
    }
}
