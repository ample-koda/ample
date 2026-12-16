namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 28: the handlers of the AI edit, listen, answer, history and present routes live in AiApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class AiTaskContextRoutesTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("POST", "/api/ai/context/edit", "ContextEdit"),
        ("GET", "/api/ai/context/listen", "ContextListen"),
        ("GET", "/api/ai/context/lookup", "ContextLookup"),
        ("GET", "/api/ai/context/arrangement", "ContextArrangement"),
        ("GET", "/api/ai/context/hum", "ContextHum"),
        ("GET", "/api/ai/hum/{id}/audio", "HumAudio"),
        ("GET", "/api/ai/context/offered", "ContextOffered"),
        ("GET", "/api/ai/attachment/{id}/audio", "AttachmentAudio"),
        ("POST", "/api/ai/context/answer", "ContextAnswer"),
        ("POST", "/api/ai/context/variants", "ContextVariants"),
        ("POST", "/api/ai/context/skip-build", "ContextSkipBuild"),
        ("GET", "/api/ai/context/history", "ContextHistory"),
        ("GET", "/api/ai/history", "History"),
        ("POST", "/api/ai/context/obsolete", "ContextObsolete"),
        ("GET", "/api/ai/context/present", "ContextPresent"),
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
