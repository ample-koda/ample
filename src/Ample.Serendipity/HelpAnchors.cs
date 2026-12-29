using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>
/// The help anchors of the native Studio (plan Q2): one place that maps a diagnostic code (<c>AMP5351</c>) or a block type (<c>midi-clip</c>) to its place in the help page
/// (<c>docs/help/help.html</c>, the page the web Studio serves as /help: a code is <c>#AMP5351</c>, a block type <c>#template-midi-clip</c>), and opens it.
/// <c>UseShellExecute</c> opens anything, so only an anchor of the two shapes is accepted, and only the help file of this installation (found from the AMPLE folder, never from a
/// project) is opened: a path, a program or another address is never handed to the shell.
/// </summary>
public static partial class HelpAnchors
{
    /// <summary>The anchor of a diagnostic code, or null when the text is not a code.</summary>
    /// <param name="code">The code (<c>AMP</c> and four digits).</param>
    /// <returns>The anchor without the hash.</returns>
    public static string? ForCode(string? code) => code is not null && CodeShape().IsMatch(code) ? code : null;

    /// <summary>The anchor of the manual of a block type, or null for an empty or odd type.</summary>
    /// <param name="type">The block type (letters, digits and hyphens).</param>
    /// <returns>The anchor without the hash.</returns>
    public static string? ForBlock(string? type) => type is not null && TypeShape().IsMatch(type) ? "template-" + type.ToLowerInvariant() : null;

    /// <summary>Whether a text is an anchor this class made (so the shell never gets anything else).</summary>
    /// <param name="anchor">The text.</param>
    /// <returns>True for a code anchor or a template anchor.</returns>
    public static bool IsAnchor(string? anchor) => anchor is not null && (CodeShape().IsMatch(anchor) || TemplateShape().IsMatch(anchor) || SectionShape().IsMatch(anchor));

    /// <summary>The anchor of a section of the language reference in the help page (Q1: <c>language-index</c>, <c>language-03-syntax--meter</c>), or null.</summary>
    /// <param name="section">The section id.</param>
    /// <returns>The anchor without the hash.</returns>
    public static string? ForSection(string? section) => section is not null && SectionShape().IsMatch(section) ? section : null;

    /// <summary>The address of the help page without an anchor (Assistance > Help > Help page), or null when it is not installed.</summary>
    /// <param name="ampleRoot">The AMPLE folder of this installation.</param>
    /// <returns>A file address, or null.</returns>
    public static string? PageUrl(string? ampleRoot)
    {
        if (string.IsNullOrWhiteSpace(ampleRoot)) return null;
        string file = Path.GetFullPath(Path.Combine(ampleRoot, "docs", "help", "help.html"));
        return File.Exists(file) ? new Uri(file).AbsoluteUri : null;
    }

    /// <summary>
    /// The address of a page of the guide (Q1, the web's <c>/guide/</c>: <c>docs/guide/&lt;page&gt;.html</c> of this installation), or null when the name is not a
    /// plain page name or the page is not there. The name is checked against one shape (letters, digits and hyphens, then <c>.html</c>), so no path is ever opened.
    /// </summary>
    /// <param name="ampleRoot">The AMPLE folder of this installation.</param>
    /// <param name="page">The page ("index.html", "piano-roll.html").</param>
    /// <returns>A file address, or null.</returns>
    public static string? GuideUrl(string? ampleRoot, string? page = "index.html")
    {
        if (string.IsNullOrWhiteSpace(ampleRoot) || page is null || !GuidePageShape().IsMatch(page)) return null;
        string folder = Path.GetFullPath(Path.Combine(ampleRoot, "docs", "guide"));
        string file = Path.GetFullPath(Path.Combine(folder, page));
        if (!string.Equals(Path.GetDirectoryName(file), folder, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return null;
        return new Uri(file).AbsoluteUri;
    }

    /// <summary>The guide page that explains a view of a song (0 Blocks, 1 Source, 2 Arrangement, 3 Piano roll, 4 Mixer, 5 Playlist), the start page otherwise.</summary>
    /// <param name="view">The view index of the song, or null when no song is open.</param>
    /// <returns>The page name.</returns>
    public static string GuidePageFor(int? view) => view switch
    {
        0 => "first-song.html",
        1 => "code-examples.html",
        2 => "arrangement.html",
        3 => "piano-roll.html",
        4 => "effects.html",
        5 => "playlist.html",
        _ => "index.html",
    };

    /// <summary>Opens an address this class made (a help or guide file of this installation) in the browser of the person.</summary>
    /// <param name="url">The address, from <see cref="Url"/>, <see cref="PageUrl"/> or <see cref="GuideUrl"/>; null opens nothing.</param>
    /// <param name="launch">What opens an address (the shell by default; a test gives its own).</param>
    /// <returns>Whether something was opened.</returns>
    public static bool OpenUrl(string? url, Func<string, bool>? launch = null)
    {
        // only a file address may reach the shell: anything else (a program, a protocol) is refused here as well
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || !uri.IsFile) return false;
        return (launch ?? Shell)(url);
    }

    /// <summary>Opens a new issue of the project (<see cref="ProblemReport.IsAllowed"/>) in the browser of the person; any other text (another
    /// address, a look-alike, a file) is refused. File addresses of the help keep going through <see cref="OpenUrl"/>.</summary>
    /// <param name="url">The address.</param>
    /// <param name="launch">What opens an address (the shell by default; a test gives its own).</param>
    /// <returns>Whether something was opened.</returns>
    public static bool OpenSite(string? url, Func<string, bool>? launch = null)
    {
        // the one https page the Studio opens, checked part by part: nothing else reaches the shell
        if (!ProblemReport.IsAllowed(url)) return false;
        return (launch ?? Shell)(url);
    }

    /// <summary>The first diagnostic code in a line of text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Where it starts and the code, or null.</returns>
    public static (int Start, string Code)? FindCode(string? text)
    {
        Match m = CodeInText().Match(text ?? string.Empty);
        return m.Success ? (m.Index, m.Value) : null;
    }

    /// <summary>The address of the help page at an anchor: the file of this installation, or null when it is not there or the anchor is not one of ours.</summary>
    /// <param name="ampleRoot">The AMPLE folder of this installation.</param>
    /// <param name="anchor">The anchor.</param>
    /// <returns>A file address with the anchor, or null.</returns>
    public static string? Url(string? ampleRoot, string? anchor)
    {
        if (string.IsNullOrWhiteSpace(ampleRoot) || !IsAnchor(anchor)) return null;
        string file = Path.GetFullPath(Path.Combine(ampleRoot, "docs", "help", "help.html"));
        return File.Exists(file) ? new Uri(file).AbsoluteUri + "#" + anchor : null;
    }

    /// <summary>Opens the help page at an anchor in the browser of the person.</summary>
    /// <param name="ampleRoot">The AMPLE folder of this installation.</param>
    /// <param name="anchor">The anchor (see <see cref="ForCode"/> and <see cref="ForBlock"/>).</param>
    /// <param name="launch">What opens an address (the shell by default; a test gives its own).</param>
    /// <returns>Whether something was opened.</returns>
    public static bool Open(string? ampleRoot, string? anchor, Func<string, bool>? launch = null)
    {
        if (Url(ampleRoot, anchor) is not { } url) return false;
        return (launch ?? Shell)(url);
    }

    private static bool Shell(string url)
    {
        try
        {
            // security-ok: UseShellExecute opens a file address of the help of this installation (checked by OpenUrl) or a new issue of the project (OpenSite)
            using Process? started = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;   // a browser that is already open hands the address on and may give no process back
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^AMP\d{4}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex CodeShape();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9-]{0,40}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex TypeShape();

    [GeneratedRegex(@"^template-[a-z][a-z0-9-]{0,40}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex TemplateShape();

    [GeneratedRegex(@"^language-[a-z0-9][a-z0-9-]{0,120}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SectionShape();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,60}\.html\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex GuidePageShape();

    [GeneratedRegex(@"AMP\d{4}", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex CodeInText();
}
