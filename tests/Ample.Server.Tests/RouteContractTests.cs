namespace Ample.Server.Tests;

/// <summary>
/// The contract of the route table (#2541, F2): the <c>mutating</c> flag of a route is what the OpenAPI document tells clients, so it must follow the method.
/// A GET reads and a POST, PUT or DELETE changes state; a route that does otherwise is named here with the reason.
/// </summary>
public sealed class RouteContractTests
{
    // GET routes that act, with the reason they keep GET (none today: every acting route is a POST)
    private static readonly Dictionary<string, string> ActingGets = new(StringComparer.Ordinal)
    {
    };

    // POST routes that only read (a dry run, a preview, or a query with a body too large or too structured for a URL)
    private static readonly Dictionary<string, string> ReadingPosts = new(StringComparer.Ordinal)
    {
        ["/api/acts/cleanup"] = "dry run: returns a token and what to type; the act itself is the confirm route",
        ["/api/acts/drop-line"] = "dry run: returns a token and what to type",
        ["/api/acts/master-seed"] = "dry run: returns a token and what to type",
        ["/api/acts/prune-backups"] = "dry run: returns a token and what to type",
        ["/api/acts/replace-take"] = "dry run of replacing the selected take",
        ["/api/acts/restore-in-place"] = "dry run: returns a token and what to type",
        ["/api/acts/retag"] = "dry run of moving or removing a tag",
        ["/api/acts/unlink-mount"] = "dry run: returns a token and what to type",
        ["/api/ai/context/find-patterns"] = "a query with notes in the body",
        ["/api/ai/context/present"] = "trial edits are temporary; reports settings and audio, writes nothing",
        ["/api/ai/context/resolve-notes"] = "a query with notes in the body",
        ["/api/components/check-text"] = "diagnostics of a text in the body; nothing is read or written",
        ["/api/components/complete"] = "completion for a text in the body",
        ["/api/components/embed-preview"] = "says what embedding would do; writes nothing",
        ["/api/components/graph-values"] = "a graph view with trial values; writes nothing",
        ["/api/components/migrate-preview"] = "says what migrating would do; writes nothing",
        ["/api/doc/parse"] = "parses a text that is not open; opens and changes nothing",
        ["/api/effects/impulse"] = "returns an impulse response",
        ["/api/effects/preview"] = "a bounded preview without a take",
        ["/api/game/state"] = "kept in memory and published as an event; never changes the project",
        ["/api/gm/audition"] = "a bounded preview without a take",
        ["/api/midi/clip-notes"] = "returns the notes of a clip as text",
        ["/api/midi/module-download"] = "an export: returns a file",
        ["/api/migrate/midi"] = "reads which tracks a MIDI file brings; nothing is kept",
        ["/api/notes/bake"] = "returns the new text; the client writes it as an edit",
        ["/api/notes/duplicate"] = "returns the new text; the client writes it as an edit",
        ["/api/notes/editable"] = "returns the new text; nothing is written",
        ["/api/notes/provenance"] = "a query",
        ["/api/notes/random-seed"] = "returns the new text; nothing is written",
        ["/api/packs/without"] = "returns the text without the blocks of a missing pack; the song is not changed",
        ["/api/storage/plan"] = "the dry run of a clean-up",
        ["/api/tracker/audition"] = "a short sound without a take",
        ["/api/tracker/export/plan"] = "says what a format would lose; writes nothing",
        ["/api/tracker/export/sound"] = "an export: returns a file",
        ["/api/tracker/song"] = "returns the new text, the commands and the files; the client writes them as an edit",
        ["/api/text/song-edits"] = "edits a text in the body and returns it; nothing is written",
        ["/api/text/take-plan"] = "says what keeping a take would do to a text in the body; nothing is written",
        ["/api/remix/blobs/missing"] = "says which hashes the server lacks",
        ["/api/remix/components/check"] = "diagnostics of texts in the body",
        ["/api/remix/components/complete"] = "completion for texts in the body",
        ["/api/remix/notes/origins"] = "a query over texts in the body",
    };

    [Fact]
    public void Every_route_says_it_changes_state_exactly_when_its_method_does()
    {
        string[] wrong = [.. Routes.Catalog
            .Where(op => op.Mutating != (op.Method != "GET") && !(op.Method == "GET" ? ActingGets : ReadingPosts).ContainsKey(op.Path))
            .Select(op => $"{op.Method} {op.Path} mutating={op.Mutating}")];
        Assert.True(wrong.Length == 0, "the flag does not follow the method (fix the flag, or name the route with a reason):\n" + string.Join("\n", wrong));
    }

    [Fact]
    public void Every_named_exception_is_a_route_that_needs_it()
    {
        string[] stale = [.. ActingGets.Keys.Where(p => !Routes.Catalog.Any(op => op.Path == p && op.Method == "GET" && op.Mutating))
            .Concat(ReadingPosts.Keys.Where(p => !Routes.Catalog.Any(op => op.Path == p && op.Method != "GET" && !op.Mutating)))];
        Assert.True(stale.Length == 0, "named but not needed: " + string.Join(", ", stale));
    }
}
