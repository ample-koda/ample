using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows;

namespace Ample.Stairway;

/// <summary>
/// <c>ample_open_url</c>: shows the person a web page in their own browser, only after they said yes to that exact address (finding 73). The assistant sees nothing of the page.
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>The longest address that is offered: longer ones cannot be read in the question.</summary>
    public const int MaxUrl = 500;

    /// <summary>Asks the person about an address (the tests answer themselves).</summary>
    public Func<string, bool> ConfirmUrl { get; set; } = AskAboutUrl;

    /// <summary>Opens an address the person said yes to (the tests only note it).</summary>
    public Action<Uri> OpenUrl { get; set; } = OpenInBrowser;

    /// <summary>Whether an address can be offered at all: http or https, a host, no name or password in it, short enough to read.</summary>
    public static Uri? WebAddress(string? text) =>
        text is { Length: > 0 and <= MaxUrl } && !text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) && Uri.TryCreate(text, UriKind.Absolute, out Uri? address)
        && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp) && address.Host.Length > 0 && address.UserInfo.Length == 0 ? address : null;

    private static JsonObject BrowserTool() => Editing(Tool(
        "ample_open_url",
        "Show the person a web page in their own browser. They are asked first and see the whole address. You do not see the page.",
        ("url", "string", "An http or https address.", true)));

    private string Open(string url)
    {
        Uri address = WebAddress(url) ?? throw new ArgumentException("Give a plain http or https address of at most 500 characters.");
        if (!ConfirmUrl(address.AbsoluteUri)) return "The person said no: the page was not opened.";
        OpenUrl(address);
        return "Opened in the person's browser.";
    }

    private static bool AskAboutUrl(string address) => MessageBox.Show(
        "The assistant wants to open this page in your browser:\n\n" + address + "\n\nAn address can carry information out. Open it?",
        "AMPLE: open a web page?",
        MessageBoxButton.YesNo,
        MessageBoxImage.Warning,
        MessageBoxResult.No,
        MessageBoxOptions.DefaultDesktopOnly) == MessageBoxResult.Yes;

    private static void OpenInBrowser(Uri address)
    {
        // security-ok: UseShellExecute opens only an http or https address that the person just said yes to
        using Process? opened = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
    }
}
