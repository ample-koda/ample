namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 27: the handlers of the AI grants, asset, fetch and browser routes live in AiApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class AiBrowserRoutesTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("GET", "/api/ai/grants", "Grants"),
        ("GET", "/api/ai/context/request-asset", "ContextRequestAsset"),
        ("GET", "/api/ai/context/fetch", "ContextFetch"),
        ("GET", "/api/ai/context/install-pack", "ContextInstallPack"),
        ("GET", "/api/ai/context/browser-open", "ContextBrowserOpen"),
        ("GET", "/api/ai/context/browser-show", "ContextBrowserShow"),
        ("GET", "/api/ai/browser/view", "BrowserView"),
        ("POST", "/api/ai/browser/input", "BrowserInput"),
        ("GET", "/api/ai/context/browser-read", "ContextBrowserRead"),
        ("GET", "/api/ai/context/browser-click", "ContextBrowserClick"),
        ("GET", "/api/ai/context/web-search", "ContextWebSearch"),
        ("GET", "/api/ai/context/web-read", "ContextWebRead"),
        ("GET", "/api/ai/context/browser-type", "ContextBrowserType"),
        ("GET", "/api/ai/context/browser-mouse-move", "ContextBrowserMouseMove"),
        ("GET", "/api/ai/context/browser-media-mute", "ContextBrowserMediaMute"),
        ("GET", "/api/ai/context/browser-screenshot", "ContextBrowserScreenshot"),
        ("GET", "/api/ai/context/browser-network-stats", "ContextBrowserNetworkStats"),
        ("POST", "/api/ai/context/browser-js", "ContextBrowserJs"),
    ];

    [Fact]
    public void Each_moved_ai_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"ai\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 10);   // the registration: its summary may take a few lines, no body
            string line = string.Join(' ', routes[at..(end + 1)]);
            Assert.Contains($"AiApi.{handler}(", line, StringComparison.Ordinal);   // no body grows back inside Declare
        }
    }

    [Fact]
    public void The_catalogue_still_lists_every_moved_route()
    {
        foreach ((string verb, string path, _) in Moved)
        {
            Assert.Contains(Routes.Catalog, op => op.Method == verb && op.Path == path);
        }
    }
}
