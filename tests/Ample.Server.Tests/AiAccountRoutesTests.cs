namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 30: the handlers of the AI status, settings, device, session and koda routes live in AiApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class AiAccountRoutesTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("GET", "/api/ai/status", "Status"),
        ("GET", "/api/ai/models", "Models"),
        ("GET", "/api/ai/policy", "Policy"),
        ("POST", "/api/ai/settings", "Settings"),
        ("POST", "/api/ai/device/start", "DeviceStart"),
        ("GET", "/api/ai/device/status", "DeviceStatus"),
        ("POST", "/api/ai/device/cancel", "DeviceCancel"),
        ("POST", "/api/ai/unlink", "Unlink"),
        ("GET", "/api/ai/sessions", "Sessions"),
        ("POST", "/api/ai/sessions", "PostSessions"),
        ("PATCH", "/api/ai/sessions/{id}", "PatchSessions"),
        ("DELETE", "/api/ai/sessions/{id}", "DeleteSessions"),
        ("GET", "/api/koda/status", "KodaStatus"),
        ("POST", "/api/koda/login/start", "KodaLoginStart"),
        ("POST", "/api/koda/login/cancel", "KodaLoginCancel"),
        ("POST", "/api/koda/unlink", "KodaUnlink"),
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
