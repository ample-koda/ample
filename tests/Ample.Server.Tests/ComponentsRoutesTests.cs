namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 20: the handlers of the component routes live in ComponentsApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class ComponentsRoutesTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("GET", "/api/components", "GetComponents"),
        ("GET", "/api/components/graph", "GetGraph"),
        ("POST", "/api/components/graph-values", "PostGraphValues"),
        ("GET", "/api/components/files", "GetFiles"),
        ("GET", "/api/components/library", "GetLibrary"),
        ("POST", "/api/components/import", "PostImport"),
        ("POST", "/api/components/complete", "PostComplete"),
        ("POST", "/api/components/check-text", "PostCheckText"),
        ("POST", "/api/components/seal", "Seal"),
        ("POST", "/api/components/unseal", "Unseal"),
        ("POST", "/api/components/new-version", "NewVersion"),
        ("POST", "/api/components/embed-preview", "EmbedPreview"),
        ("POST", "/api/components/embed", "Embed"),
        ("POST", "/api/components/use-template", "UseTemplate"),
        ("POST", "/api/components/extract", "Extract"),
        ("POST", "/api/components/detach", "Detach"),
        ("POST", "/api/components/migrate-preview", "MigratePreview"),
        ("POST", "/api/components/migrate", "Migrate"),
    ];

    [Fact]
    public void Each_moved_components_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"components\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 10);   // the registration: its summary may take a few lines, no body
            string line = string.Join(' ', routes[at..(end + 1)]);
            Assert.Contains($"ComponentsApi.{handler}(", line, StringComparison.Ordinal);   // no body grows back inside Declare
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
