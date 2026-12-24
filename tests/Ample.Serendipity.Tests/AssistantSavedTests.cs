using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>The saved points and the Faer status.</summary>
public sealed class AssistantSavedTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-saved-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        for (int attempt = 0; attempt < 50 && Directory.Exists(temp); attempt++)
        {
            try { Directory.Delete(temp, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    private static string Call(AssistantTools tools, string tool) => tools.HandleLine(
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = new JsonObject() } }.ToJsonString())!;

    [Fact]
    public async Task Saved_points_are_listed_and_reading_makes_no_history()
    {
        string copy = Path.Combine(temp, "copy"), project = Path.Combine(temp, "project"), empty = Path.Combine(temp, "empty");
        Directory.CreateDirectory(copy);
        Directory.CreateDirectory(Path.Combine(empty, ".ample"));
        SourceControlChoices choices = new(project + "-home");
        choices.Write(empty, AmpleSourceControl.ProviderId, null);
        AssistantTools none = new(copy, StudioSession.FindAmpleRoot(), empty) { SourceControlChoices = choices };
        Assert.Contains("no saved points", Call(none, "ample_revisions"), StringComparison.Ordinal);
        Assert.Equal("source-control.json", Path.GetFileName(Assert.Single(Directory.EnumerateFiles(empty, "*", SearchOption.AllDirectories))));

        using (StudioSession session = (await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot())).WithSourceControl(project + "-home"))
        {
            await session.CheckpointAsync("start");
            await File.WriteAllTextAsync(Path.Combine(project, "new.amplet"), "composition \"n\" { ample 1  tempo 90 }\n");
            await session.CheckpointAsync("added a song");
        }

        string listed = Call(new AssistantTools(copy, StudioSession.FindAmpleRoot(), project) { SourceControlChoices = choices }, "ample_revisions");
        Assert.Contains("added a song", listed, StringComparison.Ordinal);
        Assert.Contains("new.amplet", listed, StringComparison.Ordinal);
    }

    [Fact]
    public void Faer_says_when_there_is_none_and_passes_its_status_on()
    {
        Directory.CreateDirectory(temp);
        AssistantTools tools = new(temp, StudioSession.FindAmpleRoot()) { FaerStatus = _ => Task.FromResult<string?>(null) };
        Assert.Contains("No Faer machine", Call(tools, "ample_faer_status"), StringComparison.Ordinal);
        tools.FaerStatus = _ => Task.FromResult<string?>("{\"models\":1}");
        Assert.Contains("models", Call(tools, "ample_faer_status"), StringComparison.Ordinal);
        tools.FaerStatus = _ => throw new HttpRequestException("secret address");
        string failed = Call(tools, "ample_faer_status");
        Assert.Contains("did not answer", failed, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", failed, StringComparison.Ordinal);
    }
}
