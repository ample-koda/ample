using System.Text.Json.Nodes;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Lsp.Tests;

/// <summary>Tracker texts in the language server: a <c>.ampletracker</c> file as a document, and the blocks of a song that play one (TEST-MATRIX-product.md H-06, H-09, H-11).</summary>
public sealed class TrackerLspTests
{
    // a folder that is a full path on every system; nothing in it is read
    private static readonly string Project = Path.Combine(Path.GetTempPath(), "ample-lsp-tracker");
    private static readonly string FileUri = new Uri(Path.Combine(Project, "trackers", "tiny.ampletracker")).AbsoluteUri;
    private static readonly string SongUri = new Uri(Path.Combine(Project, "song.amplet")).AbsoluteUri;

    private static readonly object CreatesFiles = new
    {
        workspace = new { workspaceEdit = new { documentChanges = true, resourceOperations = new[] { "create", "rename", "delete" } } },
    };

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(Root.Dir, "spec-tests", "tracker-block", "fixtures", name + ".ampletracker")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static TrackerHost Host() => new(Project)
    {
        Music = block => block.Parameters.Any(p => p.Name == "file") ? TrackerScore.OfText(Fixture("tiny"), "trackers/tiny.ampletracker") : null,
        Samples = _ => _ => null,
        FullPath = file => file.Contains("..", StringComparison.Ordinal) ? null : Path.Combine(Project, file.Replace('/', Path.DirectorySeparatorChar)),
        Extract = (song, block) => new TrackerMove(song + "# moved", $"trackers/{block}.ampletracker", "tracker 1\n"),
        Embed = (song, block) => new TrackerMove(song + $"# {block} kept", null, null),
    };

    private static object In(string uri) => new { textDocument = new { uri } };

    private static object At(string uri, string text, string what, int further = 0)
    {
        int at = text.IndexOf(what, StringComparison.Ordinal) + further, start = text.LastIndexOf('\n', at) + 1;
        return new { textDocument = new { uri }, position = new { line = text.AsSpan(0, at).Count('\n'), character = at - start } };
    }

    private static string Apply(string text, JsonArray edits)
    {
        foreach (JsonNode edit in edits.Select(e => e!).OrderByDescending(e => (int)e["range"]!["start"]!["line"]!).ThenByDescending(e => (int)e["range"]!["start"]!["character"]!))
        {
            JsonNode start = edit["range"]!["start"]!, end = edit["range"]!["end"]!;
            text = Positions.Apply(text, (int)start["line"]!, (int)start["character"]!, (int)end["line"]!, (int)end["character"]!, (string)edit["newText"]!);
        }

        return text;
    }

    private static async Task<JsonArray> OpenAsync(LspClient c, string text)
    {
        await c.OpenAsync(FileUri, text, languageId: "ampletracker");
        return (JsonArray)(await c.NextAsync("textDocument/publishDiagnostics"))["params"]!["diagnostics"]!;
    }

    [Fact]
    public async Task A_newer_text_stops_the_check_of_the_older_one_and_only_the_newest_says_its_problems()
    {
        TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool stopped = false;
        await using LspClient c = await LspClient.StartAsync(preflight: (text, token) =>
        {
            if (!text.Contains("old", StringComparison.Ordinal)) return;
            reading.TrySetResult();
            // the files of the old text take as long as it takes: only the newer text ends it
            stopped = token.WaitHandle.WaitOne(TimeSpan.FromSeconds(60));
            token.ThrowIfCancellationRequested();
        });
        await c.OpenAsync(SongUri, "# old\n");
        await reading.Task.WaitAsync(TimeSpan.FromSeconds(60));
        await c.NotifyAsync("textDocument/didChange", new { textDocument = new { uri = SongUri, version = 7 }, contentChanges = new[] { new { text = "# new\n" } } });
        JsonObject said = await c.NextAsync("textDocument/publishDiagnostics").WaitAsync(TimeSpan.FromSeconds(90));
        Assert.True(stopped);
        Assert.Equal(7, (int)said["params"]!["version"]!);
    }

    [Fact]
    [Trait("Tracker", "H-06")]
    public async Task A_tracker_file_is_a_document_with_issues_of_its_own()
    {
        await using LspClient c = await LspClient.StartAsync(trackers: Host());
        string text = Fixture("tiny").Replace("4  1 C-5", "4  1 H-5", StringComparison.Ordinal);
        JsonNode issue = Assert.Single(await OpenAsync(c, text), d => (string?)d!["code"] == "AMP7011")!;
        int line = text[..text.IndexOf("H-5", StringComparison.Ordinal)].Count(ch => ch == '\n');
        Assert.Equal(line, (int)issue["range"]!["start"]!["line"]!);
        Assert.Equal(8, (int)issue["range"]!["start"]!["character"]!);
    }

    [Fact]
    [Trait("Tracker", "H-06")]
    public async Task A_tracker_file_has_colours_an_outline_and_a_layout()
    {
        await using LspClient c = await LspClient.StartAsync(trackers: Host());
        string text = Fixture("tiny");
        await OpenAsync(c, text);
        int[] data = [.. ((JsonArray)(await c.RequestAsync("textDocument/semanticTokens/full", In(FileUri)))!["data"]!).Select(x => (int)x!)];
        Assert.Equal(5 * TrackerText.Tokens(text).Count(t => t.Kind is not (TrackerTokenKind.Unknown or TrackerTokenKind.Punctuation)), data.Length);   // braces and bars are left to the editor
        Assert.Equal([0, 0, 7, 0, 0], data[..5]);       // tracker, a keyword
        JsonArray symbols = (JsonArray)(await c.RequestAsync("textDocument/documentSymbol", In(FileUri)))!;
        Assert.Equal(["Lead", "Bass", "Drum", "Empty", "pluck", "saw", "tick", "A", "Main"], symbols.Select(s => (string?)s!["name"]));
        Assert.Equal("pattern 0", (string?)symbols[7]!["detail"]);
        string messy = text.Replace("speed 6  tempo", "speed 6 tempo", StringComparison.Ordinal);
        await c.NotifyAsync("textDocument/didChange", new { textDocument = new { uri = FileUri, version = 2 }, contentChanges = new[] { new { text = messy } } });
        await c.NextAsync("textDocument/publishDiagnostics");
        JsonArray layout = (JsonArray)(await c.RequestAsync("textDocument/formatting", new { textDocument = new { uri = FileUri }, options = new { tabSize = 2 } }))!;
        Assert.Equal(TrackerText.FormatText(messy), Apply(messy, layout));
    }

    [Fact]
    [Trait("Tracker", "H-06")]
    public async Task A_tracker_file_has_completion_help_and_definitions()
    {
        await using LspClient c = await LspClient.StartAsync(trackers: Host());
        string text = Fixture("tiny");
        await OpenAsync(c, text);
        JsonArray items = (JsonArray)(await c.RequestAsync("textDocument/completion", At(FileUri, text, "format it", 7)))!["items"]!;
        JsonNode xm = Assert.Single(items, i => (string?)i!["label"] == "xm")!;
        Assert.Equal(text.Replace("format it", "format xm", StringComparison.Ordinal), Apply(text, [xm["textEdit"]!.DeepClone()]));
        string help = (string)(await c.RequestAsync("textDocument/hover", At(FileUri, text, "loop 0", 1)))!["contents"]!["value"]!;
        Assert.Contains(TrackerText.Hover(text, text.IndexOf("loop 0", StringComparison.Ordinal) + 1)!.Body, help, StringComparison.Ordinal);
        JsonNode pattern = (await c.RequestAsync("textDocument/definition", At(FileUri, text, "{ 0 }", 2)))!;
        Assert.Equal(text[..text.IndexOf("pattern 0", StringComparison.Ordinal)].Count(ch => ch == '\n'), (int)pattern["range"]!["start"]!["line"]!);
    }

    [Fact]
    [Trait("Tracker", "H-06")]
    public async Task A_tracker_file_without_a_project_says_nothing_of_its_samples()
    {
        await using LspClient c = await LspClient.StartAsync();
        Assert.DoesNotContain(await OpenAsync(c, Fixture("tiny")), d => (string?)d!["code"] == "AMP7021");
    }

    private const string Head = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\n";
    private const string Plays = Head + "tracker t at 1 for 4 {\n  file trackers/tiny.ampletracker\n  lanes lane1=\"Lead\" lane2=rest\n}\n";

    private static async Task<List<JsonNode>> ActionsAsync(LspClient c, int line) =>
    [
        .. ((JsonArray)(await c.RequestAsync("textDocument/codeAction", new
        {
            textDocument = new { uri = SongUri },
            range = new { start = new { line, character = 0 }, end = new { line, character = 0 } },
            context = new { diagnostics = Array.Empty<object>() },
        }))!).Select(a => a!),
    ];

    [Theory]
    [InlineData("AMP7101", "tracker t {\n  file \"a.it\"\n  source {\n    tracker 1\n  }\n}\n")]
    [InlineData("AMP7102", "tracker t {\n  source {\n    tracker 1\n}\n")]
    [InlineData("AMP7108", "tracker t {\n  file \"a.it\"\n}\nvolume v {\n  from t.lane3 -> audio\n}\n")]
    [InlineData("AMP7109", "tracker t {\n  file \"a.it\"\n  lanes lane1=1\n}\nmixer m {\n  from t.audio -> audio1\n  from t.lane1 -> audio2\n}\n")]
    [Trait("Tracker", "H-09")]
    public async Task Each_quick_fix_is_one_change_after_which_the_problem_is_gone(string code, string block)
    {
        await using LspClient c = await LspClient.StartAsync(trackers: Host());
        string song = Head + block;
        JsonArray issues = await c.DiagnosticsAfterOpenAsync(SongUri, song);
        JsonNode issue = Assert.Single(issues, d => (string?)d!["code"] == code)!;
        List<JsonNode> fixes = [.. (await ActionsAsync(c, (int)issue["range"]!["start"]!["line"]!)).Where(a => (string?)a["diagnostics"]?[0]?["code"] == code)];
        Assert.NotEmpty(fixes);
        foreach (JsonNode fix in fixes)
        {
            string done = Apply(song, (JsonArray)fix["edit"]!["changes"]![SongUri]!);
            Assert.NotEqual(song, done);
            Assert.DoesNotContain(Parser.Parse(done, Root.Spec).Diagnostics, d => d.Code == code);
        }
    }

    [Fact]
    [Trait("Tracker", "H-09")]
    public async Task Moving_the_source_to_a_file_is_one_change_that_makes_the_file()
    {
        await using LspClient c = await LspClient.StartAsync(trackers: Host(), capabilities: CreatesFiles);
        await c.DiagnosticsAfterOpenAsync(SongUri, Head + "tracker t {\n  source {\n    tracker 1\n  }\n}\n");
        JsonNode move = Assert.Single(await ActionsAsync(c, 1), a => (string?)a["kind"] == "refactor.extract");
        Assert.Equal("Move the source to a file (trackers/t.ampletracker)", (string?)move["title"]);
        JsonArray steps = (JsonArray)move["edit"]!["documentChanges"]!;
        Assert.Equal(3, steps.Count);
        Assert.Equal("create", (string?)steps[0]!["kind"]);
        Assert.False((bool)steps[0]!["options"]!["overwrite"]!);
        Assert.Equal((string?)steps[0]!["uri"], (string?)steps[1]!["textDocument"]!["uri"]);
        Assert.Equal(SongUri, (string?)steps[2]!["textDocument"]!["uri"]);
    }

    [Fact]
    [Trait("Tracker", "H-09")]
    public async Task An_editor_that_cannot_make_a_file_is_not_offered_the_move()
    {
        await using LspClient c = await LspClient.StartAsync(trackers: Host());
        await c.DiagnosticsAfterOpenAsync(SongUri, Head + "tracker t {\n  source {\n    tracker 1\n  }\n}\n");
        Assert.DoesNotContain(await ActionsAsync(c, 1), a => (string?)a["kind"] == "refactor.extract");
        await c.DiagnosticsAfterOpenAsync(SongUri, Plays);
        JsonNode keep = Assert.Single(await ActionsAsync(c, 1), a => (string?)a["kind"] == "refactor.inline");
        Assert.Equal(Plays + "# t kept", Apply(Plays, (JsonArray)keep["edit"]!["changes"]![SongUri]!));
    }

    [Fact]
    [Trait("Tracker", "H-11")]
    public async Task A_name_changes_in_the_file_and_in_the_open_song_from_either_side()
    {
        await using LspClient c = await LspClient.StartAsync(trackers: Host());
        string text = Fixture("tiny");
        await OpenAsync(c, text);
        await c.DiagnosticsAfterOpenAsync(SongUri, Plays);
        (string Uri, string Text, string Needle)[] places = [(FileUri, text, "\"Lead\""), (SongUri, Plays, "\"Lead\"")];
        foreach (JsonNode place in places.Select(p => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(At(p.Uri, p.Text, p.Needle, 2)))!))
        {
            JsonNode prepare = (await c.RequestAsync("textDocument/prepareRename", place))!;
            Assert.Equal("Lead", (string?)prepare["placeholder"]);
            place["newName"] = "Top";
            JsonNode changes = (await c.RequestAsync("textDocument/rename", place))!["changes"]!;
            Assert.Equal(text.Replace("\"Lead\"", "\"Top\"", StringComparison.Ordinal), Apply(text, (JsonArray)changes[FileUri]!));
            Assert.Equal(Plays.Replace("\"Lead\"", "\"Top\"", StringComparison.Ordinal), Apply(Plays, (JsonArray)changes[SongUri]!));
        }
    }

    [Fact]
    [Trait("Tracker", "H-12")]
    public async Task A_lane_of_the_song_leads_into_the_file()
    {
        await using LspClient c = await LspClient.StartAsync(trackers: Host());
        await c.DiagnosticsAfterOpenAsync(SongUri, Plays);
        JsonNode there = (await c.RequestAsync("textDocument/definition", At(SongUri, Plays, "\"Lead\"", 2)))!;
        Assert.Equal(FileUri, (string?)there["uri"]);
        string text = Fixture("tiny");
        Assert.Equal(text[..text.IndexOf("channel 1", StringComparison.Ordinal)].Count(ch => ch == '\n'), (int)there["range"]!["start"]!["line"]!);
    }
}
