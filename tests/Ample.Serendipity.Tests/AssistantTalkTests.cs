using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>The tools that talk to the person, and a folder for one task.</summary>
public sealed class AssistantTalkTests
{
    [Fact]
    public void The_talking_tools_become_lines_and_a_folder_is_asked_for()
    {
        Assert.Equal(("thinking", "hm"), AssistantTools.Line("ample_thinking", new() { ["thinking"] = "hm" }));
        Assert.Equal(("assistant", "T\nA"), AssistantTools.Line("ample_answer", new() { ["title"] = "T", ["answer"] = "A" }));
        Assert.Null(AssistantTools.Line("ample_check", []));

        string copy = Path.Combine(Path.GetTempPath(), "ample-talk-" + Guid.NewGuid().ToString("N")[..8]);
        string outside = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ample-test-talk-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(copy);
        try
        {
            int asked = 0;
            AssistantTools tools = new(copy, StudioSession.FindAmpleRoot())
            {
                Permissions = () => new AssistantSettings(),
                ConfirmFolder = _ => ++asked > 0,
                ConfirmWrite = _ => false,
            };
            string Call(string tool, JsonObject arguments) => tools.HandleLine(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments },
            }.ToJsonString())!;
            JsonObject Write() => new() { ["path"] = Path.Combine(outside, "a.txt"), ["text"] = "x" };

            Assert.Contains("Not allowed", Call("ample_write_outside", Write()), StringComparison.Ordinal);
            Assert.Contains("Allowed for this task", Call("ample_request_access", new() { ["path"] = outside, ["why"] = "notes" }), StringComparison.Ordinal);
            Assert.Contains("Created", Call("ample_write_outside", Write()), StringComparison.Ordinal);
            Assert.Equal(1, asked);
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
            if (Directory.Exists(outside)) Directory.Delete(outside, recursive: true);
        }
    }
}
