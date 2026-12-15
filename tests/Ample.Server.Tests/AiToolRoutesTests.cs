namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 29: the handlers of the AI tool routes (beats, samples, components, checks) live in AiApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class AiToolRoutesTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("GET", "/api/ai/context/beats", "ContextBeats"),
        ("GET", "/api/ai/context/sample-sources", "ContextSampleSources"),
        ("GET", "/api/ai/context/find-samples", "ContextFindSamples"),
        ("GET", "/api/ai/context/fetch-sample", "ContextFetchSample"),
        ("GET", "/api/ai/context/analyze-audio", "ContextAnalyzeAudio"),
        ("GET", "/api/ai/context/generate", "ContextGenerate"),
        ("GET", "/api/ai/context/mix-hints", "ContextMixHints"),
        ("POST", "/api/ai/context/resolve-notes", "ContextResolveNotes"),
        ("POST", "/api/ai/context/find-patterns", "ContextFindPatterns"),
        ("GET", "/api/ai/context/component-library", "ContextComponentLibrary"),
        ("GET", "/api/ai/context/components", "ContextComponents"),
        ("GET", "/api/ai/context/arrangement-lint", "ContextArrangementLint"),
        ("GET", "/api/ai/context/check", "ContextCheck"),
        ("POST", "/api/ai/tasks/{id}/message", "TasksMessage"),
        ("GET", "/api/ai/context/thought", "ContextThought"),
        ("GET", "/api/ai/context/revision", "ContextRevision"),
        ("GET", "/api/ai/context/changes-since", "ContextChangesSince"),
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
