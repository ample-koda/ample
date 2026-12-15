namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 25: the handlers of the project file routes that were still inline live in ProjectFilesApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class ProjectInlineRoutesTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("GET", "/api/project", "GetProject"),
        ("GET", "/api/packs/files", "PackFiles"),
        ("GET", "/api/project/export/status", "ExportStatus"),
        ("POST", "/api/project/export/cancel", "ExportCancel"),
        ("GET", "/api/project/export/download", "ExportDownload"),
        ("GET", "/api/sampleset/list", "SampleSetList"),
        ("GET", "/api/sampleset/voices", "SampleSetVoices"),
        ("POST", "/api/project/upload", "Upload"),
        ("GET", "/api/project/kinds", "Kinds"),
        ("GET", "/api/samples", "Samples"),
    ];

    [Fact]
    public void Each_moved_project_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"project\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 10);   // the registration: its summary may take a few lines, no body
            string line = string.Join(' ', routes[at..(end + 1)]);
            Assert.Contains($"ProjectFilesApi.{handler}(", line, StringComparison.Ordinal);   // no body grows back inside Declare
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
