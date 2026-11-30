using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Stairway.Tests;

/// <summary>Web search and the person's browser (finding 73). Nothing here opens a page or reaches the network.</summary>
public sealed class AssistantWebTests
{
    private static string Arg(IReadOnlyList<string> args, string name) => args[args.ToList().IndexOf(name) + 1];

    [Fact]
    public void Claude_searches_and_gets_the_browser_only_when_accepted_and_in_auto_mode()
    {
        IReadOnlyList<string> plain = ClaudeAssistantBackend.Arguments(new ClaudeOptions(Accepted: true), "do", "{}", "x");
        Assert.Contains("WebSearch,WebFetch", Arg(plain, "--tools"), StringComparison.Ordinal);
        Assert.DoesNotContain("--chrome", plain);
        Assert.Contains("--chrome", ClaudeAssistantBackend.Arguments(new ClaudeOptions(Accepted: true, Browser: true), "do", "{}", "x"));
        Assert.DoesNotContain("--chrome", ClaudeAssistantBackend.Arguments(new ClaudeOptions("haiku", Accepted: true, Browser: true), "do", "{}", "x"));
        Assert.DoesNotContain("--chrome", ClaudeAssistantBackend.Arguments(new ClaudeOptions(Accepted: true, Browser: true), "explain", "{}", "x"));

        IReadOnlyList<string> browser = ClaudeAssistantBackend.Arguments(new ClaudeOptions(Accepted: true, Browser: true), "do", "{}", "x");
        Assert.Contains("mcp__claude-in-chrome__file_upload", Arg(browser, "--disallowedTools"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://example.com/a", true)]
    [InlineData("http://localhost:5000/", false)]
    [InlineData("http://127.0.0.1/", false)]
    [InlineData("http://192.168.1.1/", false)]
    [InlineData("http://[::1]/", false)]
    [InlineData("http://printer/", false)]
    [InlineData("file:///C:/x", false)]
    public void In_manual_mode_only_a_public_page_is_fetched(string url, bool allowed) =>
        Assert.Equal(allowed, ClaudeAssistantBackend.MayUse(Path.GetTempPath(), "do", "WebFetch", new JsonObject { ["url"] = url }));

    [Fact]
    public void A_page_opens_only_after_a_yes_to_a_plain_address()
    {
        string copy = Path.Combine(Path.GetTempPath(), "ample-web-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(copy);
        try
        {
            AssistantTools tools = new(copy, StudioSession.FindAmpleRoot());
            List<string> asked = [], opened = [];
            bool answer = false;
            tools.ConfirmUrl = url =>
            {
                asked.Add(url);
                return answer;
            };
            tools.OpenUrl = url => opened.Add(url.AbsoluteUri);
            string Call(string url) => tools.HandleLine(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = "ample_open_url", ["arguments"] = new JsonObject { ["url"] = url } },
            }.ToJsonString())!;

            Assert.Contains("said no", Call("https://example.com/"), StringComparison.Ordinal);
            Assert.Empty(opened);
            answer = true;
            Call("https://example.com/");
            Assert.Equal(["https://example.com/"], opened);
            foreach (string bad in (string[])["file:///C:/Windows/win.ini", "javascript:alert(1)", "https://user:pw@example.com/", "calc.exe", "https://a b.com/", "https://x.com/" + new string('a', 600)])
            {
                Call(bad);
            }

            Assert.Equal(2, asked.Count);
            Assert.Single(opened);
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }
}
