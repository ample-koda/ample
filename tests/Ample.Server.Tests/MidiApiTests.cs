namespace Ample.Server.Tests;

/// <summary>
/// #2544, step 4: the handlers of the MIDI and note routes live in MidiApi and Routes.Declare only registers them, as for DocumentsApi. What they answer is
/// tested through HTTP in the route tests; that no route changed is Committed_openapi_matches_the_routes.
/// </summary>
public sealed class MidiApiTests
{
    private static readonly (string Verb, string Path, string Handler)[] Moved =
    [
        ("POST", "/api/midi/upload", "Upload"),
        ("GET", "/api/midi/info", "Info"),
        ("GET", "/api/midi/notes", "Notes"),
        ("POST", "/api/midi/clip-notes", "ClipNotes"),
        ("POST", "/api/notes/bake", "Bake"),
        ("POST", "/api/notes/editable", "Editable"),
        ("POST", "/api/notes/random-seed", "RandomSeed"),
        ("POST", "/api/notes/duplicate", "Duplicate"),
        ("POST", "/api/notes/provenance", "Provenance"),
        ("POST", "/api/gm/audition", "Audition"),
        ("GET", "/api/midi/download", "Download"),
        ("POST", "/api/midi/module-download", "ModuleDownload"),
    ];

    [Fact]
    public void Each_moved_midi_route_is_one_registration_that_calls_its_handler()
    {
        string[] routes = File.ReadAllLines(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Server", "Routes.cs"));
        foreach ((string verb, string path, string handler) in Moved)
        {
            int at = Array.FindIndex(routes, l => l.Contains($"add(\"{verb}\", \"{path}\", \"documents\",", StringComparison.Ordinal));
            Assert.True(at >= 0, path);
            int end = Array.FindIndex(routes, at, l => l.TrimEnd().EndsWith(");", StringComparison.Ordinal));
            Assert.InRange(end - at, 0, 4);   // the registration: its summary may take a few lines, no body
            string line = string.Join(' ', routes[at..(end + 1)]);
            Assert.Contains($"MidiApi.{handler}(", line, StringComparison.Ordinal);   // no body grows back inside Declare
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
