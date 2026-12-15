namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 7: the handlers of the project file routes live in ProjectFilesApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class ProjectFilesApiTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("POST", "/api/project/last-song", "LastSong"),
        ("GET", "/api/project/files", "Files"),
        ("GET", "/api/project/export", "Export"),
        ("POST", "/api/project/export", "ExportTo"),
        ("GET", "/api/project/audio", "Audio"),
        ("GET", "/api/sampleset/file", "SampleSetFile"),
        ("GET", "/api/project/tree", "Tree"),
        ("GET", "/api/project/hash", "Hash"),
        ("GET", "/api/project/peaks", "WavePeaks"),
        ("GET", "/api/project/preview", "Preview"),
        ("GET", "/api/project/usage", "Usage"),
        ("DELETE", "/api/project/file", "DeleteFile"),
        ("DELETE", "/api/project/folder", "DeleteFolder"),
        ("POST", "/api/project/folder", "NewFolder"),
        ("POST", "/api/project/convert-audio", "ConvertAudio"),
        ("POST", "/api/project/copy", "Copy"),
        ("POST", "/api/project/new", "NewProject"),
        ("GET", "/api/file", "GetFile"),
        ("PUT", "/api/file", "PutFile"),
        ("POST", "/api/songs", "NewSong"),
    ];

    [Fact]
    public void Each_moved_project_file_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"project\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 4);   // the registration: its summary may take a few lines, no body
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
