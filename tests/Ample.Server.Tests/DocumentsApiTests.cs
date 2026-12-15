namespace Ample.Server.Tests;

/// <summary>
/// #2544, steps 1 to 3: the handlers of the document routes live in DocumentsApi and Routes.Declare only registers them (one line each), so the handlers can
/// be read, reviewed and tested on their own. What they answer is tested through HTTP in ProjectRoutesTests, RouteContractTests and ServerTests; that
/// no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class DocumentsApiTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("POST", "/api/doc/parse", "Parse"),
        ("GET", "/api/doc", "Open"),
        ("GET", "/api/doc/saved", "Saved"),
        ("GET", "/api/doc/disk", "Disk"),
        ("POST", "/api/doc/resolve", "Resolve"),
        ("GET", "/api/doc/expanded", "Expanded"),
        ("PUT", "/api/doc", "Change"),
        ("POST", "/api/doc/edit", "Edit"),
        ("POST", "/api/doc/edits", "EditAll"),
        ("POST", "/api/doc/layouts", "Layouts"),
        ("POST", "/api/doc/save", "Save"),
        ("POST", "/api/doc/revert", "Revert"),
        ("POST", "/api/doc/save-as", "SaveAs"),
        ("GET", "/api/wc", "WorkingCopy"),
        ("PUT", "/api/wc", "SetWorkingCopy"),
        ("POST", "/api/wc/save", "SaveWorkingCopy"),
        ("POST", "/api/wc/revert", "RevertWorkingCopy"),
        ("GET", "/api/tabs/state", "TabsState"),
        ("POST", "/api/doc/bake-clock-as", "BakeClockAs"),
        ("GET", "/api/doc/inputs", "Inputs"),
    ];

    [Fact]
    public void Each_moved_document_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"documents\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 4);   // the registration: its summary may take a few lines, no body
            string line = string.Join(' ', routes[at..(end + 1)]);
            Assert.Contains($"await DocumentsApi.{handler}(", line, StringComparison.Ordinal);   // no body grows back inside Declare
            Assert.EndsWith("));", line.TrimEnd(), StringComparison.Ordinal);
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
