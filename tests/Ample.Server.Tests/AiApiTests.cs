namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 9: the handlers of the AI routes with a body live in AiApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class AiApiTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("GET", "/api/ai/context/faer", "Faer"),
        ("POST", "/api/ai/context/memory", "AddMemory"),
        ("POST", "/api/ai/context/write-outside", "WriteOutside"),
        ("POST", "/api/ai/context/findings", "Findings"),
        ("POST", "/api/ai/grants/revoke", "RevokeGrant"),
        ("POST", "/api/ai/hum", "KeepHum"),
        ("POST", "/api/ai/attachment", "KeepAttachment"),
        ("POST", "/api/ai/context/listen", "ListenTrial"),
        ("POST", "/api/ai/context/present", "PresentTrial"),
        ("GET", "/api/ai/tasks/{id}/clip/{clip}", "Clip"),
        ("POST", "/api/ai/attachments", "KeepMessageAttachment"),
        ("GET", "/api/ai/context/file", "ContextFile"),
        ("POST", "/api/ai/policy", "SetPolicy"),
        ("POST", "/api/ai/tasks", "StartTask"),
        ("POST", "/api/ai/tasks/{id}/resume", "ResumeTask"),
        ("GET", "/api/ai/tasks/{id}", "GetTask"),
        ("POST", "/api/ai/tasks/{id}/answer", "AnswerTask"),
        ("GET", "/api/ai/tasks/{id}/log/{seq}", "LogEntry"),
        ("POST", "/api/ai/tasks/{id}/assistant", "ChangeAssistant"),
        ("POST", "/api/ai/tasks/{id}/accept-selected-continue", "AcceptSelectedContinue"),
        ("POST", "/api/ai/tasks/{id}/accept-selected", "AcceptSelected"),
        ("GET", "/api/ai/tasks/{id}/audio", "TaskAudio"),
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
            Assert.InRange(end - at, 0, 4);   // the registration: its summary may take a few lines, no body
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
