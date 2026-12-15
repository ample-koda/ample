namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 17: the handlers of the take routes live in TakesApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class TakesApiTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("GET", "/api/takes", "List"),
        ("GET", "/api/takes/{id}", "Get"),
        ("GET", "/api/takes/{id}/verify", "Verify"),
        ("GET", "/api/data/{id}", "Data"),
        ("GET", "/api/takes/{id}/download", "Download"),
        ("POST", "/api/takes/{id}/export", "Export"),
        ("GET", "/api/takes/{id}/peaks", "Peaks"),
        ("GET", "/api/takes/{id}/control", "Control"),
        ("GET", "/api/plans/{id}", "Plan"),
    ];

    [Fact]
    public void Each_moved_take_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"takes\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 8);   // the registration: its summary may take a few lines, no body
            string line = string.Join(' ', routes[at..(end + 1)]);
            Assert.Contains($"TakesApi.{handler}(", line, StringComparison.Ordinal);   // no body grows back inside Declare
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
