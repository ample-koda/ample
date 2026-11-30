using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Stairway.Tests;

/// <summary>R1: what a code means and what a block reaches.</summary>
public sealed class AssistantLookupTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-lookup-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    private string Ask(string topic, string name, string? path = null)
    {
        Directory.CreateDirectory(temp);
        File.WriteAllText(Path.Combine(temp, "s.amplet"), "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\n"
            + "sequencer a at 1 for 1 {\n  lanes lane1=lead\n}\n\neq b {\n  from a.lane1 -> audio\n}\n"
            + "\nmixer m {\n  from b.audio -> audio1\n}\n");
        AssistantTools tools = new(temp, StudioSession.FindAmpleRoot());
        JsonObject arguments = new() { ["topic"] = topic, ["name"] = name, ["path"] = path };
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "ample_lookup", ["arguments"] = arguments } };
        return (string)JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!["result"]!["content"]![0]!["text"]!;
    }

    [Fact]
    public void A_code_is_explained() => Assert.Contains("Block implicitly disabled", Ask("diagnostic", "amp5253"), StringComparison.Ordinal);

    [Theory]
    [InlineData("units", "dB")]
    [InlineData("parameter", "reverb.mix")]
    [InlineData("howto", "fades")]
    [InlineData("search", "reverb")]
    public void The_reference_topics_answer(string topic, string name) => Assert.Contains("{", Ask(topic, name), StringComparison.Ordinal);

    [Fact]
    public void A_block_names_what_it_feeds_and_what_feeds_it()
    {
        string text = Ask("impact", "a", "s.amplet");
        Assert.Contains("Feeds directly: b", text, StringComparison.Ordinal);
        Assert.Contains("Further down (all): b, m", text, StringComparison.Ordinal);
        Assert.Contains("Fed by (all): none", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("other", "dB", null, "The topics are")]
    [InlineData("impact", "a", "../s.amplet", "")]
    [InlineData("diagnostic", "", null, "Give a name")]
    public void Anything_else_is_refused(string topic, string name, string? path, string says) => Assert.Contains(says, Ask(topic, name, path), StringComparison.Ordinal);
}
