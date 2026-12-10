using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>R1: the assistant builds a song of its copy and hears how the master measures.</summary>
public sealed class AssistantBuildTests : IDisposable
{
    private const string Song = """
        composition "first" { ample 1  tempo 100  master-seed 1 }

        sequencer sq at 1 for 1 {
          lanes lane1=lead
          sequence {
            sequencer 1
            channel lead notes wave=triangle vol=-8
            pattern a bars=1
              lead 1:0:1:60:96 1:1:1:64:96 1:2:2:67:96
            playlist
              clip a track=1 at=1 for=1
          }
        }

        mixer mix {
          from sq.lane1 -> audio1
        }
        """;

    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-build-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    [Fact]
    public void A_build_measures_the_master_and_leaves_the_copy_and_the_project_alone()
    {
        string copy = Path.Combine(temp, "task", "project"), real = Path.Combine(temp, "real");
        Directory.CreateDirectory(copy);
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(copy, "beat.amplet"), Song);
        AssistantTools tools = new(copy, StudioSession.FindAmpleRoot(), real);
        JsonObject request = new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "ample_build", ["arguments"] = new JsonObject { ["path"] = "beat.amplet" } },
        };

        JsonNode result = JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!["result"]!;
        string text = (string)result["content"]![0]!["text"]!;

        Assert.False((bool)result["isError"]!, text);
        Assert.Contains("Master:", text, StringComparison.Ordinal);
        Assert.Contains("LUFS", text, StringComparison.Ordinal);
        Assert.Equal(["beat.amplet"], Directory.EnumerateFileSystemEntries(copy).Select(Path.GetFileName));
        Assert.Empty(Directory.EnumerateFileSystemEntries(real));
        Assert.Equal(["project"], Directory.EnumerateFileSystemEntries(Path.Combine(temp, "task")).Select(Path.GetFileName));
    }
}
