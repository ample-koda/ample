namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 21: the handlers of the history routes live in HistoryApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class HistoryApiTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("POST", "/api/history/restore-line", "RestoreLine"),
        ("GET", "/api/history", "GetHistory"),
        ("POST", "/api/history/checkpoint", "Checkpoint"),
        ("POST", "/api/history/fork", "Fork"),
        ("POST", "/api/history/go", "Go"),
        ("GET", "/api/history/graph", "Graph"),
        ("GET", "/api/history/diff", "Diff"),
        ("GET", "/api/history/peek", "Peek"),
        ("POST", "/api/history/tag", "Tag"),
        ("GET", "/api/history/promote-preview", "PromotePreview"),
        ("GET", "/api/history/promote-lost", "PromoteLost"),
        ("POST", "/api/history/promote", "Promote"),
    ];

    [Fact]
    public void Each_moved_history_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"history\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 8);   // the registration: its summary may take a few lines, no body
            string line = string.Join(' ', routes[at..(end + 1)]);
            Assert.Contains($"HistoryApi.{handler}(", line, StringComparison.Ordinal);   // no body grows back inside Declare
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
