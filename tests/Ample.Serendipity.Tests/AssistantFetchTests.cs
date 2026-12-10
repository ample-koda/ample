using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>A sample from the web: licence checked by AMPLE, part of the proposal. A stand-in answers; nothing reaches the network.</summary>
public sealed class AssistantFetchTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-fetch-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    [Fact]
    public void Only_a_free_licence_brings_the_file_and_the_person_gets_it_by_accepting()
    {
        string project = Path.Combine(temp, "project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "a.amplet"), "x");
        AssistantWorkspace workspace = AssistantWorkspace.Create(project, Path.Combine(temp, "task"));
        string page = "<a href=\"https://creativecommons.org/licenses/by/4.0/\">by</a>";
        List<string> asked = [];
        AssistantTools tools = new(workspace.CopyRoot, StudioSession.FindAmpleRoot(), project)
        {
            WebHandler = () => new Answers(request =>
            {
                asked.Add(request.RequestUri!.Host);
                return request.RequestUri.AbsolutePath.EndsWith(".wav", StringComparison.Ordinal) ? new ByteArrayContent(new byte[4000]) : new StringContent(page);
            }),
        };
        (string Text, bool Error) Fetch(string at, string file)
        {
            JsonObject arguments = new() { ["page"] = at, ["file"] = file, ["title"] = "Kick One" };
            JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "ample_fetch_sample", ["arguments"] = arguments } };
            JsonNode result = JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!["result"]!;
            return ((string)result["content"]![0]!["text"]!, (bool)result["isError"]!);
        }

        Assert.True(Fetch("https://freesound.org/s/1/", "https://freesound.org/data/k.wav").Error);   // another licence
        Assert.True(Fetch("https://example.com/s", "https://freesound.org/data/k.wav").Error);
        Assert.True(Fetch("https://freesound.org/s/1/", "https://127.0.0.1/k.wav").Error);
        Assert.True(Fetch("https://freesound.org/s/1/", "https://freesound.org/data/k.exe").Error);
        Assert.Empty(workspace.Changes());

        // a CC0 page that offers another sound: its licence says nothing about this file
        page = "<a href=\"https://creativecommons.org/publicdomain/zero/1.0/\">cc0</a> <a href=\"/data/snare.wav\">Snare</a>";
        (string other, bool refused) = Fetch("https://freesound.org/s/1/", "https://cdn.freesound.org/previews/0/1_5-hq.wav");
        Assert.True(refused, other);
        Assert.Contains("does not link this file", other, StringComparison.Ordinal);
        Assert.Empty(workspace.Changes());

        page = "<a href=\"https://creativecommons.org/publicdomain/zero/1.0/\">cc0</a> <a href=\"https://cdn.freesound.org/previews/0/1_5-hq.wav\">Kick</a>";
        (string text, bool error) = Fetch("https://freesound.org/s/1/", "https://cdn.freesound.org/previews/0/1_5-hq.wav");
        Assert.False(error, text);
        Assert.Equal(["assets/web/kick-one.wav", "assets/web/kick-one.wav.source.md"], workspace.Changes().Select(c => c.Path));
        Assert.DoesNotContain(asked, host => !host.EndsWith("freesound.org", StringComparison.Ordinal));

        (IReadOnlyList<string> written, IReadOnlyList<string> skipped) = workspace.Apply(workspace.Changes().Select(c => c.Path));
        Assert.Empty(skipped);
        Assert.Equal(2, written.Count);
        Assert.Equal(4000, new FileInfo(Path.Combine(project, "assets", "web", "kick-one.wav")).Length);
    }

    private sealed class Answers(Func<HttpRequestMessage, HttpContent> content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content(request), RequestMessage = request });
    }
}
