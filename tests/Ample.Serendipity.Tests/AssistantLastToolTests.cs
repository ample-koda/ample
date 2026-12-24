using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>The component library, a revision in detail, Redux, and the downloads that ask first.</summary>
public sealed class AssistantLastToolTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-last-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        for (int attempt = 0; attempt < 50 && Directory.Exists(temp); attempt++)
        {
            try { Directory.Delete(temp, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    private static (string Text, bool Error) Call(AssistantTools tools, string tool, JsonObject? arguments = null)
    {
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? [] } };
        JsonNode result = JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!["result"]!;
        return ((string)result["content"]![0]!["text"]!, (bool)result["isError"]!);
    }

    [Fact]
    public async Task A_revision_and_Redux_are_read_from_the_project()
    {
        string copy = Path.Combine(temp, "task", "project"), project = Path.Combine(temp, "project");
        Directory.CreateDirectory(copy);
        string song = Path.Combine(project, "new.amplet");
        using (StudioSession session = (await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot())).WithSourceControl(project + "-home"))
        {
            await session.SaveFileAsync(song, "composition \"n\" { ample 1  tempo 90 }\n");
            await session.CheckpointAsync("start");
            await session.SaveFileAsync(song, "composition \"n\" { ample 1  tempo 95 }\n");
            await session.CheckpointAsync("faster");
        }

        AssistantTools tools = new(copy, StudioSession.FindAmpleRoot(), project) { SourceControlChoices = new(project + "-home") };
        string listed = Call(tools, "ample_revisions").Text;
        Assert.Contains("faster", listed, StringComparison.Ordinal);
        string id = Ample.Storage.History.HistoryPeek.Newest(project)[0].NodeId;
        (string diff, bool failed) = Call(tools, "ample_revision", new() { ["id"] = id, ["path"] = "new.amplet" });
        Assert.False(failed, diff);
        Assert.Contains("tempo 95", diff, StringComparison.Ordinal);
        Assert.Contains("new.amplet", Call(tools, "ample_redux_search", new() { ["text"] = "new.amplet" }).Text, StringComparison.Ordinal);
        Assert.NotEmpty(Call(tools, "ample_component_library").Text);

        // turned off during the conversation: the same tools say so, and Redux is read as always
        tools.SourceControlChoices.Write(project, SourceControlChoices.OffWord, null);
        string[] answers =
        [
            Call(tools, "ample_revisions").Text,
            Call(tools, "ample_revision", new() { ["id"] = id }).Text,
            Call(tools, "ample_revision", new() { ["id"] = id, ["path"] = "new.amplet" }).Text,
        ];
        foreach (string hidden in answers)
        {
            Assert.StartsWith("Source control is off for this project", hidden, StringComparison.Ordinal);
            Assert.DoesNotContain("faster", hidden, StringComparison.Ordinal);
            Assert.DoesNotContain("tempo", hidden, StringComparison.Ordinal);
        }

        Assert.Contains("new.amplet", Call(tools, "ample_redux_search", new() { ["text"] = "new.amplet" }).Text, StringComparison.Ordinal);
        tools.SourceControlChoices.Write(project, "git", null);   // a system this program does not have
        Assert.DoesNotContain("faster", Call(tools, "ample_revisions").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_download_and_a_copy_wait_for_a_yes()
    {
        string copy = Path.Combine(temp, "task", "project"), project = Path.Combine(temp, "project");
        Directory.CreateDirectory(copy);
        Directory.CreateDirectory(project);
        File.WriteAllBytes(Path.Combine(project, "cover.png"), new byte[100]);
        bool answer = false;
        AssistantTools tools = new(copy, StudioSession.FindAmpleRoot(), project) { ConfirmFetch = _ => answer, WebHandler = () => new Bytes() };
        JsonObject Url(string url) => new() { ["url"] = url };

        Assert.Contains("said no", Call(tools, "ample_fetch_url", Url("https://example.com/a.wav")).Text, StringComparison.Ordinal);
        Assert.Contains("said no", Call(tools, "ample_request_asset", new() { ["path"] = "cover.png" }).Text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(copy, "assets")));
        answer = true;
        Assert.True(Call(tools, "ample_fetch_url", Url("https://example.com/a.exe")).Error);
        Assert.False(Call(tools, "ample_fetch_url", Url("https://example.com/a.wav")).Error);
        Assert.True(File.Exists(Path.Combine(copy, "assets", "web", "a.wav")));
        Assert.False(Call(tools, "ample_request_asset", new() { ["path"] = "cover.png" }).Error);
        Assert.True(Call(tools, "ample_request_asset", new() { ["path"] = "../x.png" }).Error);
    }

    private sealed class Bytes : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[900]), RequestMessage = request });
    }
}
