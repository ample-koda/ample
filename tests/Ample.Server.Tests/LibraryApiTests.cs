namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 6: the handlers of the library routes live in LibraryApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class LibraryApiTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("POST", "/api/library/mounts", "Mount"),
        ("POST", "/api/library/scan", "Scan"),
        ("POST", "/api/library/relocate", "Relocate"),
        ("POST", "/api/library/access", "Access"),
        ("POST", "/api/library/describe", "Describe"),
        ("GET", "/api/library/audio", "Audio"),
        ("POST", "/api/library/import", "Import"),
        ("POST", "/api/bundles/save", "SaveBundle"),
        ("POST", "/api/bundles/place", "PlaceBundle"),
        ("GET", "/api/library/uses", "Uses"),
        ("POST", "/api/lock/update", "UpdateLock"),
    ];

    [Fact]
    public void Each_moved_library_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"library\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 4);   // the registration: its summary may take a few lines, no body
            string line = string.Join(' ', routes[at..(end + 1)]);
            Assert.Contains($"LibraryApi.{handler}(", line, StringComparison.Ordinal);   // no body grows back inside Declare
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
