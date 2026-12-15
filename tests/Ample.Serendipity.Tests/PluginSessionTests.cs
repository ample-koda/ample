using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A plugin installed on this computer is known to the checks of a Studio session: the parse of the editor (<c>ExtendParse</c>) and the parse for play
/// (<c>ExtendModules</c>). The plugin is a fixture in a temp folder, found through AMPLE_PLUGIN_PATH.
/// </summary>
[Collection("Plugin folder (process-wide AMPLE_PLUGIN_PATH)")]
public sealed class PluginSessionTests : IAsyncLifetime
{
    // decay is 0..5 in the fixture, so 9 is refused only when the session knows the plugin's schema
    private const string Song = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\nmidi-clip m at 1 for 1 {\n  notes 1:0:1:60:100\n}\n"
        + "plugin-instrument cat {\n  plugin \"test.fixture\"\n  decay 9\n  from m.notes -> notes\n}\n";

    private const string Manifest = """
        {"standard":"0.1","id":"test.fixture","version":"1.0.0","kind":"instrument","name":"Fixture",
         "entry":{"windows":"fixture.exe","linux":"fixture","macos":"fixture"},
         "params":[{"id":"decay","name":"Decay","min":0,"max":5,"default":1}]}
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-plugin-session-" + Guid.NewGuid().ToString("N"));
    private readonly string? before = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_PATH");
    private StudioSession session = null!;

    public async Task InitializeAsync()
    {
        string plugin = Directory.CreateDirectory(Path.Combine(folder, "plugins", "test.fixture", "1.0.0")).FullName;
        foreach (string program in new[] { "fixture.exe", "fixture" }) File.WriteAllText(Path.Combine(plugin, program), "not run");
        File.WriteAllText(Path.Combine(plugin, "plugin.json"), Manifest);
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_PATH", Path.Combine(folder, "plugins"));
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), StudioSession.FindAmpleRoot());
    }

    public Task DisposeAsync()
    {
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_PATH", before);
        session.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // a database file that is still held must not fail the run
        }

        return Task.CompletedTask;
    }

    [Fact]
    public void The_parse_of_the_editor_knows_the_installed_plugin_and_its_lines()
    {
        IReadOnlyList<Diagnostic> found = session.Parse(Song).Diagnostics;
        Assert.DoesNotContain(found, d => d.Code == "AMP5001");   // installed
        Assert.Contains(found, d => d.Code == "AMP2021");   // decay 9 is past the plugin's range
    }

    [Fact]
    public void The_parse_for_play_knows_the_installed_plugin_and_its_lines()
    {
        IReadOnlyList<Diagnostic> found = session.ParseForPlay(Song).Diagnostics;
        Assert.DoesNotContain(found, d => d.Code == "AMP5001");
        Assert.Contains(found, d => d.Code == "AMP2021");
    }
}
