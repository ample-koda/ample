using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>A pack is installed only after a yes. A stand-in answers; nothing reaches the network or the person's library.</summary>
public sealed class AssistantPackTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-pack-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { /* left for the next clean-up */ }
    }

    [Fact]
    public void Without_a_yes_nothing_is_downloaded_and_a_bad_archive_installs_nothing()
    {
        string copy = Path.Combine(temp, "copy"), home = Path.Combine(temp, "home");
        Directory.CreateDirectory(copy);
        int downloads = 0;
        bool answer = false;
        AssistantTools tools = new(copy, StudioSession.FindAmpleRoot())
        {
            LibraryHome = home,
            ConfirmPack = _ => answer,
            WebHandler = () =>
            {
                downloads++;
                return new NotAZip();
            },
        };
        string Call(string url) => tools.HandleLine(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "ample_install_pack", ["arguments"] = new JsonObject { ["url"] = url } },
        }.ToJsonString())!;

        Assert.Contains("said no", Call("https://example.com/p.zip"), StringComparison.Ordinal);
        Assert.Equal(0, downloads);
        answer = true;
        Assert.Contains("\"isError\":true", Call("https://example.com/p.zip"), StringComparison.Ordinal);
        Assert.Contains("\"isError\":true", Call("file:///C:/p.zip"), StringComparison.Ordinal);
        Assert.Equal(1, downloads);
        Assert.False(Directory.Exists(Path.Combine(home, "packs")));
    }

    private sealed class NotAZip : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not a zip"), RequestMessage = request });
    }
}
