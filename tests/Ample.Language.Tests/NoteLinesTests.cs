using System.Diagnostics;
using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// Notes one to a line (ample 2): the shared table that web/lib/test/note-lines.test.mjs reads too, the round trip of every notes line of the
/// songs in the repository, and the parse of a song in both forms.
/// </summary>
public sealed class NoteLinesTests
{
    private static string Root()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static JsonDocument Read() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "spec-tests", "note-lines", "cases.json")));

    private static string? Text(JsonElement e) => e.ValueKind == JsonValueKind.Null ? null : e.GetString();

    private static List<string>? List(JsonElement e) => e.ValueKind == JsonValueKind.Null ? null : [.. e.EnumerateArray().Select(x => x.GetString()!)];

    [Fact]
    public void Every_case_of_the_shared_table_gives_its_text()
    {
        using JsonDocument doc = Read();
        JsonElement root = doc.RootElement;
        List<string> wrong = [];
        void Check(string name, string? expected, string? actual)
        {
            if (expected != actual) wrong.Add($"{name}: expected {expected ?? "null"}, got {actual ?? "null"}");
        }

        foreach (JsonElement c in root.GetProperty("entries").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!, entry = c.GetProperty("entry").GetString()!, line = c.GetProperty("line").GetString()!;
            Check(name, line, NoteLines.ToLine(entry));
            Check(name + " (back)", entry, NoteLines.ToEntry(line));
        }

        foreach (JsonElement c in root.GetProperty("lines").EnumerateArray())
        {
            Check(c.GetProperty("name").GetString()!, Text(c.GetProperty("entry")), NoteLines.ToEntry(c.GetProperty("line").GetString()!));
        }

        foreach (JsonElement c in root.GetProperty("expand").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            List<string>? expected = List(c.GetProperty("lines"));
            IReadOnlyList<string>? actual = NoteLines.Expand(c.GetProperty("line").GetString()!);
            Check(name, expected is null ? null : string.Join('\n', expected), actual is null ? null : string.Join('\n', actual));
            if (actual is not null) Check(name + " (collapsed)", Text(c.GetProperty("collapsed")), NoteLines.Collapse(actual));
        }

        foreach (JsonElement c in root.GetProperty("collapse").EnumerateArray())
        {
            Check(c.GetProperty("name").GetString()!, Text(c.GetProperty("line")), NoteLines.Collapse(List(c.GetProperty("lines"))!));
        }

        foreach (JsonElement c in root.GetProperty("rewrite").EnumerateArray())
        {
            List<string>? expected = List(c.GetProperty("lines"));
            IReadOnlyList<string>? actual = NoteLines.Rewrite(List(c.GetProperty("block"))!, c.GetProperty("value").GetString()!);
            Check(c.GetProperty("name").GetString()!, expected is null ? null : string.Join('\n', expected), actual is null ? null : string.Join('\n', actual));
        }

        foreach (JsonElement c in root.GetProperty("summary").EnumerateArray())
        {
            Check(c.GetProperty("name").GetString()!, Text(c.GetProperty("text")), NoteLines.Summary(c.GetProperty("line").GetString()!)?.ToString());
        }

        foreach (JsonElement c in root.GetProperty("hints").EnumerateArray())
        {
            Check(c.GetProperty("name").GetString()!, c.GetProperty("text").GetString(), NoteLines.Hint(NotePipeline.ReadEntry(c.GetProperty("entry").GetString()!)!));
        }

        Assert.Empty(wrong);
    }

    // the example songs are not in every copy of the sources; the counts below are for the full set
    private static bool HasExamples() => File.Exists(Path.Combine(Root(), "docs", "examples", "24-tutorial-song", "song.amplet"));

    // the tracked songs, read through git so that untracked work of others is not read
    private static IEnumerable<string> Songs()
    {
        ProcessStartInfo info = new("git") { WorkingDirectory = Root(), RedirectStandardOutput = true, UseShellExecute = false };
        foreach (string a in new[] { "ls-files", "-z", "--", "*.amplet" }) info.ArgumentList.Add(a);
        using Process git = Process.Start(info)!;
        string output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(p => Path.Combine(Root(), p)).Where(File.Exists);
    }

    [Fact]
    public void Every_notes_line_of_the_songs_in_the_repository_comes_back_from_its_expanded_form()
    {
        int lines = 0, exact = 0, unquoted = 0;
        List<string> wrong = [];
        foreach (string path in Songs())
        {
            foreach (string raw in File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                if (NoteLines.ReadCompact(raw) is not { } n) continue;
                lines++;
                string canonical = n.Indent + "notes " + string.Join(' ', n.Words.Select(w => w.Text));
                string? back = NoteLines.Collapse(NoteLines.Expand(raw)!);
                if (back != canonical) wrong.Add($"{path}: {raw[..Math.Min(raw.Length, 80)]}");
                if (back == raw) exact++;
                if (!n.Quoted) unquoted++;
            }
        }

        Assert.Empty(wrong);
        Assert.True(lines > (HasExamples() ? 500 : 300), $"only {lines} notes lines found");
        // every unquoted line (the form AMPLE writes) comes back byte for byte; a quoted one comes back without its quotes
        Assert.Equal(unquoted, exact);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_song_of_the_repository_parses_and_none_meets_the_new_rule()
    {
        int songs = 0;
        List<string> hit = [];
        foreach (string path in Songs())
        {
            if (Path.GetFileName(path).StartsWith("AMP1147-", StringComparison.Ordinal)) continue;   // the corpus case of the rule itself
            AmpleDocument doc = Parser.Parse(File.ReadAllText(path), Corpus.Spec);
            songs++;
            if (doc.Diagnostics.Any(d => d.Code == "AMP1147")) hit.Add(path);
        }

        Assert.True(songs > 300, $"only {songs} songs");
        Assert.Empty(hit);
    }

    private static string Expanded(string song)
    {
        List<string> output = [];
        foreach (string raw in song.Split('\n')) output.AddRange(NoteLines.Expand(raw) ?? [raw]);
        return string.Join('\n', output);
    }

    private static string AsVersion2(string song) =>
        string.Join('\n', song.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(ToAmple2));

    private static string ToAmple2(string line) =>
        line.Contains("ample 1", StringComparison.Ordinal) && line.StartsWith("composition", StringComparison.Ordinal)
            ? line.Replace("ample 1", "ample 2", StringComparison.Ordinal)
            : line;

    private static IEnumerable<(string Block, string Notes)> NotesOf(AmpleDocument doc) =>
        doc.Blocks.Where(b => b.Type == "midi-clip").Select(b => (b.Name, b.Parameters.FirstOrDefault(p => p.Name == "notes")?.Value ?? string.Empty));

    // #2523: the tutorial song is not in the public tree, so it is its own case, Skipped there with the reason instead of passed without running
    [SourceFileTheory("docs/examples/24-tutorial-song/song.amplet")]
    [InlineData("docs/examples/24-tutorial-song/song.amplet")]
    public void The_tutorial_song_with_its_notes_expanded_parses_to_the_same_notes_and_no_new_problem(string file) =>
        A_song_with_its_notes_expanded_parses_to_the_same_notes_and_no_new_problem(file);

    [Theory]
    [InlineData("spec/demo/demo.amplet")]
    [InlineData("web/remix/demos/funk-it-up/song.amplet")]
    public void A_song_with_its_notes_expanded_parses_to_the_same_notes_and_no_new_problem(string file)
    {
        string compact = AsVersion2(File.ReadAllText(Path.Combine(Root(), file)));
        string expanded = Expanded(compact);
        Assert.NotEqual(compact, expanded);
        AmpleDocument a = Parser.Parse(compact, Corpus.Spec), b = Parser.Parse(expanded, Corpus.Spec);
        Assert.Equal(NotesOf(a).Select(x => (x.Block, x.Notes.Trim('"'))), NotesOf(b));
        Assert.Equal(a.Diagnostics.Select(d => d.Code).Order(), b.Diagnostics.Select(d => d.Code).Order());
    }

    private const string Head2 = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\n";
    private const string Clip = "midi-clip lead {\n  notes {\n    note A2  at 1:0  len 1  vel 100\n    note C#4  at 1:2  len 1  vel 90  ch 0  bank 0  prog 5  pan=20\n  }\n}\n";

    [Fact]
    public void Ample_2_reads_notes_one_to_a_line()
    {
        AmpleDocument doc = Parser.Parse(Head2 + Clip, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("1:0:1:45:100 1:2:1:61:90:0:0:5;pan=20", doc.Blocks.Single(b => b.Name == "lead").Parameters.Single(p => p.Name == "notes").Value);
    }

    [Fact]
    public void Ample_1_refuses_a_note_on_its_own_line()
    {
        AmpleDocument doc = Parser.Parse(Head2.Replace("ample 2", "ample 1", StringComparison.Ordinal) + Clip, Corpus.Spec);
        Diagnostic d = Assert.Single(doc.Diagnostics, d => d.Code == "AMP1147");
        Assert.Equal(5, d.Line);
    }

    [Fact]
    public void A_bad_note_line_is_an_error()
    {
        AmpleDocument doc = Parser.Parse(Head2 + Clip.Replace("vel 100", "vel 100  gate 2", StringComparison.Ordinal), Corpus.Spec);
        Assert.Contains(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    private const string Song2 = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\nmidi-clip lead {\n  notes 1:0:1:45:100 1:2:1:45:90\n  bars 2\n}\n";

    private const string Block2 = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\nmidi-clip lead {\n  notes {\n    note A2   at 1:0  len 1  vel 100\n"
        + "    note C#4  at 1:2  len 1  vel 90\n  }\n  bars 2\n}\n";

    [Fact]
    public void A_note_editor_that_moves_one_note_of_notes_one_to_a_line_changes_that_line_only()
    {
        AmpleDocument doc = Parser.Parse(Block2, Corpus.Spec);
        Assert.Equal("1:0:1:45:100 1:2:1:61:90", doc.Blocks.Single(b => b.Name == "lead").Parameters.Single(p => p.Name == "notes").Value);
        EditResult set = Edits.SetParameter(doc, "lead", "notes", "1:0:1:45:100 1:3:1:61:90");
        Assert.True(set.Ok, set.Error);
        string after = Edits.Apply(Block2, set.Edits);
        Assert.Equal(Block2.Replace("at 1:2", "at 1:3", StringComparison.Ordinal), after);
        AmpleDocument again = Parser.Parse(after, Corpus.Spec);
        Assert.DoesNotContain(again.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("1:0:1:45:100 1:3:1:61:90", again.Blocks.Single(b => b.Name == "lead").Parameters.Single(p => p.Name == "notes").Value);
    }

    [Fact]
    public void Notes_written_as_note_blocks_are_not_rewritten_by_a_note_editor()
    {
        string text = Block2.Replace("    note A2   at 1:0  len 1  vel 100\n    note C#4  at 1:2  len 1  vel 90\n",
            "    note {\n      bar 1\n      start 0\n      length 1\n      pitch 45\n      velocity 100\n    }\n", StringComparison.Ordinal);
        EditResult set = Edits.SetParameter(Parser.Parse(text, Corpus.Spec), "lead", "notes", "1:0:1:45:90");
        Assert.False(set.Ok);
    }

    [Fact]
    public void A_notes_line_of_an_ample_2_clip_offers_expand_and_the_block_offers_collapse()
    {
        LineAction expand = Assert.Single(LineActions.At(Song2, 3), a => a.Id == "notes.expand");
        Assert.Equal("Expand notes", expand.Title);
        Assert.Equal(2, expand.Items);
        Assert.Equal("Expand 2 notes into 2 lines?", expand.Question);
        Assert.Equal(["fold", "expand"], LineActions.GutterAt(Song2, 3).Select(g => g.Kind));
        string expanded = LineActions.Apply(Song2, expand);
        Assert.Contains("    note A2  at 1:2  len 1  vel 90\n  }\n  bars 2", expanded, StringComparison.Ordinal);
        foreach (int line in new[] { 3, 4, 5, 6 })
        {
            LineAction collapse = Assert.Single(LineActions.At(expanded, line), a => a.Id == "notes.collapse");
            Assert.Equal(Song2, LineActions.Apply(expanded, collapse));
        }

        Assert.Equal(["collapse"], LineActions.GutterAt(expanded, 3).Select(g => g.Kind));
        Assert.Empty(LineActions.GutterAt(expanded, 4));
    }

    [Fact]
    public void Ample_1_offers_no_expand_but_still_folds()
    {
        string song = Song2.Replace("ample 2", "ample 1", StringComparison.Ordinal);
        Assert.DoesNotContain(LineActions.At(song, 3), a => a.Id == "notes.expand");
        Assert.Equal(["fold"], LineActions.GutterAt(song, 3).Select(g => g.Kind));
    }

    [Fact]
    public void Notes_outside_a_midi_clip_are_not_offered()
    {
        string song = Song2.Replace("midi-clip lead", "synth lead", StringComparison.Ordinal);
        Assert.Empty(LineActions.At(song, 3));
        Assert.Empty(LineActions.GutterAt(song, 3));
    }

    [Fact]
    public void A_line_with_two_statements_offers_split_and_no_gutter_control()
    {
        string song = Song2.Replace("1:2:1:45:90\n  bars 2", "1:2:1:45:90; bars 2  # two", StringComparison.Ordinal);
        Assert.Empty(LineActions.GutterAt(song, 3));
        Assert.DoesNotContain(LineActions.At(song, 3), a => a.Id == "notes.expand");
        LineAction split = Assert.Single(LineActions.At(song, 3), a => a.Id == "line.split");
        Assert.Equal("Split into 2 lines", split.Title);
        Assert.Equal(["  notes 1:0:1:45:100 1:2:1:45:90", "  bars 2  # two"], split.NewLines);
    }

    /// <summary>A theory on a file that is not in every copy of the sources: Skipped with the reason where it is missing.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class SourceFileTheoryAttribute(string file) : TheoryAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? (File.Exists(Path.Combine(Root(), file)) ? null : file + " is not in this copy of the sources");
            set => base.Skip = value;
        }
    }
}
