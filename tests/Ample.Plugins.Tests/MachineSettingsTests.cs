namespace Ample.Plugins.Tests;

/// <summary>What reaches out of a project counts only after an approval on this machine, for exactly those values and program files (finding 81).</summary>
public sealed class MachineSettingsTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-machine-").FullName;

    private static readonly PluginManifest Ace = new(
        "acestep", "1.0", "ACE", "voice", 1, false, "node", [], [], [], "unverified", [], new PluginNeeds(false, false, 0, []),
        "{\"type\":\"object\",\"properties\":{\"endpoint\":{\"type\":\"string\",\"default\":\"http://127.0.0.1:8085\"},"
            + "\"aceBinFolder\":{\"type\":\"string\",\"default\":\"\"},\"style\":{\"type\":\"string\"}}}");

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void Defaults_and_ordinary_settings_ask_nothing()
    {
        Assert.Null(MachineSettings.Request(Ace, "{}"));
        Assert.Null(MachineSettings.Request(Ace, "{\"endpoint\":\"http://127.0.0.1:8085\",\"aceBinFolder\":\"\",\"style\":\"x\",\"allowRemote\":false}"));
    }

    [Fact]
    public void An_approval_holds_until_a_value_or_a_program_file_changes()
    {
        string bin = Path.Combine(folder, "bin"), store = Path.Combine(folder, "approved.json"), project = Path.Combine(folder, "song");
        Directory.CreateDirectory(bin);
        string tool = Path.Combine(bin, OperatingSystem.IsWindows() ? "ace-synth.exe" : "ace-synth");
        File.WriteAllText(tool, "one");
        string settings = System.Text.Json.JsonSerializer.Serialize(new { aceBinFolder = bin, style = "a" });

        MachineRequest asked = MachineSettings.Request(Ace, settings)!;
        Assert.Single(asked.Files);
        Assert.False(MachineSettings.IsApproved(project, asked, store));
        MachineSettings.Approve(project, asked, store);
        Assert.True(MachineSettings.IsApproved(project, MachineSettings.Request(Ace, settings)!, store));
        Assert.False(MachineSettings.IsApproved(Path.Combine(folder, "other"), asked, store));

        File.WriteAllText(tool, "two");
        Assert.False(MachineSettings.IsApproved(project, MachineSettings.Request(Ace, settings)!, store));
        Assert.False(MachineSettings.IsApproved(project, MachineSettings.Request(Ace, "{\"endpoint\":\"http://example.org\"}")!, store));
    }
}
