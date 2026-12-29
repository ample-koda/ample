namespace Ample.Lsp.Tests;

/// <summary>The address behind the code of a problem can come from the settings of the folder that is open: a click on it must never run a command of the editor.</summary>
public sealed class HelpAddressTests
{
    [Theory]
    [InlineData("/help", true)]
    [InlineData("https://docs.example/help", true)]
    [InlineData("http://127.0.0.1:55077/help", true)]
    [InlineData("file:///srv/koda/help.html", true)]
    [InlineData("file:///C:/ample/help.html", true)]
    [InlineData("command:workbench.extensions.installExtension?%5B%22evil.ext%22%5D", false)]
    [InlineData("COMMAND:workbench.action.quit", false)]
    [InlineData(" command:x", false)]
    [InlineData("vscode://evil.ext/run", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file://server/share/help.html", false)]
    [InlineData("//evil.example/help", false)]
    [InlineData("help", false)]
    [InlineData("", false)]
    public void Only_a_page_or_a_file_of_this_computer_is_a_help_address(string address, bool good) => Assert.Equal(good, LspServer.IsHelpAddress(address));

    [Theory]
    [InlineData("command:workbench.action.quit", "/help#")]
    [InlineData("https://docs.example/help", "https://docs.example/help#")]
    public async Task A_problem_links_to_the_default_when_the_client_names_something_else(string asked, string start)
    {
        await using LspClient client = await LspClient.StartAsync(helpBase: asked);
        string text = (await client.DiagnosticsAfterOpenAsync("file:///x.amplet", "nonsense {\n")).ToJsonString();
        Assert.Contains("\"href\":\"" + start, text.Replace("\\u002B", "+", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("command:", text, StringComparison.Ordinal);
    }
}
