namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 16: the handlers of the dangerous-act routes live in ActsApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class ActsApiTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("POST", "/api/acts/master-seed", "MasterSeed"),
        ("POST", "/api/acts/drop-line", "DropLine"),
        ("POST", "/api/acts/cleanup", "Cleanup"),
        ("POST", "/api/acts/retag", "Retag"),
        ("POST", "/api/acts/replace-take", "ReplaceTake"),
        ("POST", "/api/acts/prune-backups", "PruneBackups"),
        ("POST", "/api/acts/restore-in-place", "RestoreInPlace"),
        ("POST", "/api/acts/unlink-mount", "UnlinkMount"),
        ("POST", "/api/acts/confirm", "Confirm"),
    ];

    [Fact]
    public void Each_moved_act_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"acts\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 4);   // the registration: its summary may take a few lines, no body
            string line = string.Join(' ', routes[at..(end + 1)]);
            Assert.Contains($"ActsApi.{handler}(", line, StringComparison.Ordinal);   // no body grows back inside Declare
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
