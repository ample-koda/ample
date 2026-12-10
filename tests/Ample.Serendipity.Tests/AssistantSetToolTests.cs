using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>Moving with the lines that follow, and adding to a sample set.</summary>
public sealed class AssistantSetToolTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-set-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string copy;
    private readonly AssistantTools tools;

    public AssistantSetToolTests()
    {
        copy = Path.Combine(temp, "copy");
        Directory.CreateDirectory(copy);
        tools = new AssistantTools(copy, StudioSession.FindAmpleRoot());
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    private (string Text, bool Error) Call(string tool, params (string Key, string Value)[] arguments)
    {
        JsonObject given = [];
        foreach ((string key, string value) in arguments) given[key] = value;
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = given } };
        JsonNode result = JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!["result"]!;
        return ((string)result["content"]![0]!["text"]!, (bool)result["isError"]!);
    }

    [Fact]
    public void A_moved_file_takes_its_lines_along()
    {
        File.WriteAllText(Path.Combine(copy, "a.ampleseq"), "sequencer 1\n");
        File.WriteAllText(Path.Combine(copy, "s.amplet"), "sequencer q {\n  file a.ampleseq\n}\n");
        (string text, bool error) = Call("ample_move", ("source", "a.ampleseq"), ("destination", "parts/a.ampleseq"));
        Assert.False(error, text);
        Assert.Contains("file parts/a.ampleseq", File.ReadAllText(Path.Combine(copy, "s.amplet")), StringComparison.Ordinal);
        Assert.True(Call("ample_move", ("source", "s.amplet"), ("destination", "../s.amplet")).Error);
    }

    [Theory]
    [InlineData("x.wav", "c3.wav")]
    [InlineData("x.wav", "samples/c3.wav")]
    [InlineData("x.wav", "samples/set/../../c3.wav")]
    [InlineData("../x.wav", "samples/set/c3.wav")]
    public void A_sample_goes_only_into_a_set_folder(string source, string destination) =>
        Assert.True(Call("ample_sample_set_add", ("source", source), ("destination", destination)).Error);
}
