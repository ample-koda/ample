using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Ample.Stairway;

/// <summary>
/// Report a problem (AMPLE menu): a new issue of the project with a short form and the versions filled in. The address is made here from a constant and
/// the versions of this program and machine only: no name, no path, no project or song text, no log. <see cref="IsAllowed"/> is the one check before
/// the shell opens it.
/// </summary>
public static partial class ProblemReport
{
    /// <summary>The page that makes a new issue of the project.</summary>
    public const string NewIssue = AboutInfo.ProjectSite + "/issues/new";

    /// <summary>The title of a new issue.</summary>
    public const string Title = "Problem: ";

    private const string Host = "github.com", IssuePath = "/ample-koda/ample/issues/new";

    /// <summary>The body of a new issue: the form, then the versions.</summary>
    /// <param name="ample">The AMPLE version.</param>
    /// <param name="stairway">The version of the Studio (its own line, as the About window shows it).</param>
    /// <param name="commit">The commit of the build, or null when it is not known.</param>
    /// <param name="windows">The Windows version and build.</param>
    /// <param name="dotnet">The .NET runtime version.</param>
    /// <returns>The text.</returns>
    public static string Body(string ample, string stairway, string? commit, string windows, string dotnet) =>
        "## What happened\n\n\n## What I expected\n\n\n## Steps\n\n\n---\n"
        + $"AMPLE {ample} (Stairway {stairway}, commit {(commit is { } c && Sha().IsMatch(c) ? c : "unknown")})\n"
        + $"Windows {windows}\n"
        + $".NET {dotnet}\n";

    /// <summary>The address of a new issue with this program's versions.</summary>
    /// <returns>The address.</returns>
    public static string Url()
    {
        Version os = Environment.OSVersion.Version;
        string? commit = typeof(Product).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "Commit")?.Value;
        // the same versions as the About window (AboutInfo.Rows): AMPLE and the Studio's own line; the commit as the build wrote it ("unknown" in a local build)
        return Url(Body(Product.AmpleVersion, Product.Version, commit, $"{os.Major}.{os.Minor}, build {os.Build}", Environment.Version.ToString()));   // "9.0.23": the label .NET is in the body
    }

    /// <summary>The address of a new issue with a body.</summary>
    /// <param name="body">The body.</param>
    /// <returns>The address: the constant page, the title and the body, each value encoded.</returns>
    public static string Url(string body) => $"{NewIssue}?title={Uri.EscapeDataString(Title)}&body={Uri.EscapeDataString(body ?? string.Empty)}";

    /// <summary>
    /// Whether an address may be opened: https, the host github.com exactly, no user or port, the new-issue path exactly as written (no "..", no
    /// encoded slash), no fragment, and a query of only title and body, each once and encoded as <see cref="Url(string)"/> encodes it.
    /// </summary>
    /// <param name="url">The address.</param>
    /// <returns>True when it is a new issue of the project.</returns>
    public static bool IsAllowed([NotNullWhen(true)] string? url)
    {
        int query = url?.IndexOf('?', StringComparison.Ordinal) ?? -1;
        if (url is null || query < 0 || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !string.Equals(uri.Host, Host, StringComparison.Ordinal) || uri.UserInfo.Length > 0 || !uri.IsDefaultPort) return false;
        // the path as written, not as Uri tidies it: ".." or an encoded slash is refused
        if (!string.Equals(url[..query], $"https://{uri.Authority}{IssuePath}", StringComparison.Ordinal) || uri.AbsolutePath != IssuePath || uri.Fragment.Length > 0) return false;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string pair in url[(query + 1)..].Split('&'))
        {
            int eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) return false;
            string key = pair[..eq], value = pair[(eq + 1)..];
            if (key is not ("title" or "body") || !seen.Add(key)) return false;
            if (!string.Equals(Uri.EscapeDataString(Uri.UnescapeDataString(value)), value, StringComparison.Ordinal)) return false;
        }

        return true;
    }

    [GeneratedRegex("\\A[0-9a-f]{7,40}\\z")]
    private static partial Regex Sha();
}
