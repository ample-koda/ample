using System.IO;
using System.Text.Json.Nodes;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>The tracker tools of the assistant in the Studio: they read samples and modules from the project, write only in the copy, and what they make is part of the proposal.</summary>
public sealed class AssistantTrackerToolTests : IDisposable
{
    private const string Master = "master m {\n  from t.audio -> audio\n}\n";
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-tracker-tools-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string project;
    private readonly AssistantWorkspace copy;
    private readonly AssistantTools tools;

    public AssistantTrackerToolTests()
    {
        project = Path.Combine(temp, "project");
        Directory.CreateDirectory(project);
        TrackerSongs.CopyTo(project, "tiny", "big");
        File.WriteAllText(Path.Combine(project, "song.amplet"), TrackerSongs.Song("tiny", more: Master));
        File.WriteAllBytes(Path.Combine(project, "trackers", "old.it"), TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.It));
        copy = AssistantWorkspace.Create(project, Path.Combine(temp, "work"));
        tools = new AssistantTools(copy.CopyRoot, StudioSession.FindAmpleRoot(), project);
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    private (string Text, bool Error) Call(string tool, JsonObject arguments)
    {
        string line = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments },
        }.ToJsonString();
        JsonNode answer = JsonNode.Parse(tools.HandleLine(line)!)!["result"]!;
        return ((string)answer["content"]![0]!["text"]!, (bool)answer["isError"]!);
    }

    private static JsonObject Edit(string path, params string[] cells) => new()
    {
        ["path"] = path,
        ["ops"] = new JsonArray(new JsonObject
        {
            ["op"] = "tracker",
            ["commands"] = new JsonArray([.. cells.Select((text, i) => (JsonNode)new JsonObject
            {
                ["op"] = "set-many",
                ["cells"] = new JsonArray(new JsonObject { ["pattern"] = 0, ["row"] = i + 1, ["channel"] = 2, ["text"] = text }),
            })]),
        }),
    };

    [Fact]
    [Trait("Tracker", "K-01")]
    public void The_copy_has_every_tracker_text_also_a_big_one_and_the_tool_reads_a_part()
    {
        Assert.True(File.Exists(Path.Combine(copy.CopyRoot, "trackers", "big.ampletracker")));
        Assert.False(File.Exists(Path.Combine(copy.CopyRoot, "trackers", "old.it")));   // read from the project
        (string text, bool error) = Call("ample_tracker", new JsonObject { ["path"] = "trackers/big.ampletracker", ["what"] = "pattern", ["pattern"] = 3 });
        Assert.False(error, text);
        Assert.Contains("Ask again from channel 17", text, StringComparison.Ordinal);
        Assert.False(Call("ample_tracker", new JsonObject { ["path"] = "trackers/old.it" }).Error);
        Assert.True(Call("ample_tracker", new JsonObject { ["path"] = "../old.it" }).Error);
        Assert.True(Call("ample_tracker", new JsonObject { ["path"] = "./.ample/x.it" }).Error);
    }

    [Fact]
    [Trait("Tracker", "S-UI-51")]
    public void Rows_of_the_assistant_are_a_proposal_with_before_and_after()
    {
        string was = File.ReadAllText(Path.Combine(project, "trackers", "tiny.ampletracker"));
        (string refused, bool wrong) = Call("ample_edit", Edit("song.amplet", "D-4 2", "H-4 2"));
        Assert.True(wrong);
        Assert.Contains("Nothing was changed", refused, StringComparison.Ordinal);
        Assert.Empty(copy.Changes());

        (string text, bool error) = Call("ample_edit", Edit("song.amplet", "D-4 2", "E-4 2"));
        Assert.False(error, text);
        AssistantChange change = Assert.Single(copy.Changes());
        Assert.Equal(("trackers/tiny.ampletracker", "modified"), (change.Path, change.Status));
        Assert.Contains("D-4 02", change.Diff, StringComparison.Ordinal);
        Assert.Equal(was, File.ReadAllText(Path.Combine(project, "trackers", "tiny.ampletracker")));
        Assert.Contains("trackers/tiny.ampletracker: no problems.", Call("ample_check", new JsonObject { ["path"] = "trackers/tiny.ampletracker" }).Text, StringComparison.Ordinal);
        Assert.True(Call("ample_edit", new JsonObject
        {
            ["path"] = "trackers/tiny.ampletracker",
            ["ops"] = new JsonArray(new JsonObject { ["op"] = "set_parameter", ["block"] = "t", ["name"] = "gain", ["value"] = "1" }),
        }).Error);
    }

    [Fact]
    [Trait("Tracker", "K-04")]
    public void An_import_brings_its_samples_into_the_proposal_and_no_other_binary_file()
    {
        (string text, bool error) = Call("ample_import_tracker", new JsonObject { ["source"] = "trackers/old.it", ["path"] = "song.amplet", ["mode"] = "edit" });
        Assert.False(error, text);
        File.WriteAllBytes(Path.Combine(copy.CopyRoot, "trackers", "program.wav"), new byte[64]);   // no WAV
        File.WriteAllBytes(Path.Combine(copy.CopyRoot, "trackers", "program.exe"), [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVE"u8]);
        string[] made = [.. JsonNode.Parse(text)!["files"]!.AsArray().Select(f => (string)f!)];
        string[] changed = [.. copy.Changes().Select(c => c.Path)];
        Assert.Equal(made.Append("song.amplet").Order(StringComparer.Ordinal), changed.Order(StringComparer.Ordinal));
        (IReadOnlyList<string> written, IReadOnlyList<string> skipped) = copy.Apply(copy.Changes());
        Assert.Empty(skipped);
        Assert.Equal(changed.Length, written.Count);
        Assert.All(made, f => Assert.True(File.Exists(Path.Combine(project, f)), f));
    }
}
