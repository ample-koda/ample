namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 26: the handlers of the AI context routes, first group live in AiApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class AiContextRoutesTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("GET", "/api/ai/context/project", "ContextProject"),
        ("POST", "/api/ai/context/move", "ContextMove"),
        ("GET", "/api/ai/context/memory", "ContextMemory"),
        ("POST", "/api/ai/context/move-file", "ContextMoveFile"),
        ("POST", "/api/ai/context/sample-set-add", "ContextSampleSetAdd"),
        ("POST", "/api/ai/context/copy-file", "ContextCopyFile"),
        ("GET", "/api/ai/context/docs", "ContextDocs"),
        ("GET", "/api/ai/context/blocktypes", "ContextBlocktypes"),
        ("GET", "/api/ai/context/song", "ContextSong"),
        ("GET", "/api/ai/context/block", "ContextBlock"),
        ("GET", "/api/ai/context/analyze", "ContextAnalyze"),
        ("GET", "/api/ai/context/access", "ContextAccess"),
        ("POST", "/api/ai/context/import-score", "ContextImportScore"),
        ("GET", "/api/ai/context/tracker", "ContextTracker"),
        ("POST", "/api/ai/context/import-tracker", "ContextImportTracker"),
        ("GET", "/api/ai/context/project-log", "ContextProjectLog"),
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
