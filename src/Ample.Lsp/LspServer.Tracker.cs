using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Lsp;

/// <content>
/// Tracker texts: a <c>.ampletracker</c> file as a document of its own, and the parts of a song that point into one (going to a pattern, renaming a channel, moving the music between
/// the song and a file). The answers come from <see cref="TrackerLanguage"/>, as those inside <c>source { }</c>.
/// </content>
public sealed partial class LspServer
{
    // what the editor said it can do: make a file, as part of a change
    private bool createsFiles;

    private static bool IsTrackerText(string uri, string? language) =>
        language == "ampletracker" || PathOf(uri).EndsWith(TrackerLanguage.Extension, StringComparison.OrdinalIgnoreCase);

    private static string PathOf(string uri) => System.Uri.TryCreate(uri, UriKind.Absolute, out Uri? at) ? at.IsFile ? at.LocalPath : at.AbsolutePath : uri;

    // the path of an open document in the project, with slashes; null when it lies outside
    private string? InProject(string uri)
    {
        if (trackers is null || !System.Uri.TryCreate(uri, UriKind.Absolute, out Uri? at) || !at.IsFile) return null;
        string path = Path.GetRelativePath(trackers.Root, at.LocalPath);
        return path == ".." || path.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(path) ? null : path.Replace(Path.DirectorySeparatorChar, '/');
    }

    private string? UriOf(string file) => trackers?.FullPath(file) is { } full ? new Uri(full).AbsoluteUri : null;

    private IReadOnlyList<Ample.Language.Diagnostic> TrackerProblems(string uri, Doc d) =>
        TrackerLanguage.Check(d.Text, InProject(uri) is { } file ? trackers!.Samples(file) : null);

    // every request about a tracker file; a request that has no meaning there gets the empty answer of its kind, never one for a song
    private (bool Known, object? Result) TrackerRequest(string method, Doc d, JsonNode? p)
    {
        switch (method)
        {
            case "textDocument/hover":
                return (true, TrackerHover(d, p));
            case "textDocument/definition":
                {
                    (int line, int col) = Pos(p);
                    return (true, TrackerLanguage.DefinitionInFile(d.Text, line, col) is { } at ? new { uri = Uri(p), range = Positions.Range(at) } : null);
                }

            case "textDocument/completion":
                {
                    (int line, int col) = Pos(p);
                    return (true, new { isIncomplete = false, items = TrackerLanguage.InFileAt(d.Text, line, col).Select(i => Replacing(i, line)).ToArray() });
                }

            case "textDocument/documentSymbol":
                return (true, TrackerLanguage.Outline(d.Text).Select(s => TrackerSymbolOf(d, s)).ToArray());
            case "textDocument/foldingRange":
                return (true, TrackerLanguage.Outline(d.Text).Where(s => s.LastLine > s.At.Line + 1)
                    .Select(s => (object)new { startLine = s.At.Line - 1, endLine = s.LastLine - 2, kind = "region" }).ToArray());
            case "textDocument/formatting":
            case "textDocument/rangeFormatting":
                {
                    string formatted = Formatter.FormatTracker(d.Text);
                    return (true, formatted == d.Text ? Array.Empty<object>() : [new { range = Positions.Whole(d.Text), newText = formatted }]);
                }

            case "textDocument/prepareRename":
                {
                    (int line, int col) = Pos(p);
                    return (true, TrackerLanguage.NameInFile(d.Text, line, col) is { } name ? new { range = Positions.Range(name.At), placeholder = name.Name } : null);
                }

            case "textDocument/rename":
                return (true, RenameInTracker(d, p));
            case "textDocument/semanticTokens/full":
                return (true, new { data = SemanticTokens.Encode(SemanticTokens.OfTracker(d.Text)) });
            case "textDocument/semanticTokens/range":
                {
                    int a = (int)p!["range"]!["start"]!["line"]!, b = (int)p["range"]!["end"]!["line"]!;
                    return (true, new { data = SemanticTokens.Encode(SemanticTokens.OfTracker(d.Text).Where(t => t.Line >= a && t.Line <= b)) });
                }

            case "textDocument/references":
            case "textDocument/codeAction":
            case "textDocument/inlayHint":
                return (true, Array.Empty<object>());
            case "textDocument/signatureHelp":
            case "textDocument/selectionRange":
                return (true, null);
            default:
                return (false, null);       // shutdown, diagnostics: the same as for a song
        }
    }

    private static object? TrackerHover(Doc d, JsonNode? p)
    {
        (int line, int col) = Pos(p);
        return TrackerLanguage.HoverInFile(d.Text, line, col) is { } text ? new { contents = new { kind = "markdown", value = text } } : null;
    }

    private static object TrackerSymbolOf(Doc d, TrackerSymbol s)
    {
        string[] lines = Positions.Lines(d.Text);
        int last = Math.Clamp(s.LastLine - 1, 0, lines.Length - 1);
        return new
        {
            name = s.Name,
            detail = $"{s.Kind} {s.Number}",
            kind = s.Kind switch { "pattern" => 18, "sequence" => 23, "channel" => 8, _ => 13 },      // array, struct, field, variable
            range = Positions.RangeOf(s.At.Line - 1, 0, last, lines[last].Length),
            selectionRange = Positions.Range(s.At),
        };
    }

    // a proposal that says itself what it takes the place of (a name in quotes, a cell of a pattern)
    private static object Replacing(Ample.Language.CompletionItem c, int line)
    {
        string text = c.Insert ?? c.Label;
        ReplacedColumns at = c.Replace!;
        return new
        {
            label = c.Label,
            kind = c.Kind == "lane" ? 5 : 14,
            detail = c.Detail,
            insertText = text,
            insertTextFormat = 1,
            filterText = text,
            textEdit = new { range = Positions.RangeOf(line - 1, at.From - 1, line - 1, at.To - 1), newText = text },
        };
    }

    // a place in a tracker file of the project; file is its path in the project, for the editors of AMPLE
    private object InTrackerFile(JsonNode? p, string file, Location at) =>
        new { uri = InProject(Uri(p)) is null ? Uri(p) : UriOf(file) ?? Uri(p), range = Positions.Range(at), file };

    private object Renamed(JsonNode? p, TrackerRename made)
    {
        if (made.Error is { } why) throw new InvalidOperationException(why);
        Dictionary<string, object[]> changes = [];
        if (made.Song.Count > 0) changes[Uri(p)] = [.. made.Song.Select(Positions.Edit)];
        if (made.File is { } file)
        {
            // an editor that does not name its documents by their files (the web) could only carry out half of the change
            string there = (InProject(Uri(p)) is null ? null : UriOf(file)) ?? throw new InvalidOperationException($"The name stands in \"{file}\". Rename it there, in the Tracker editor.");
            changes[there] = [.. made.InFile.Select(Positions.Edit)];
        }

        return new { changes };
    }

    // a name in a tracker file: the file, and the lists of the open songs that play it
    private object RenameInTracker(Doc d, JsonNode? p)
    {
        (int line, int col) = Pos(p);
        string name = (string?)p!["newName"] ?? string.Empty, uri = Uri(p), file = InProject(uri) ?? string.Empty;
        TrackerRename made = TrackerLanguage.RenameInFile(d.Text, file, line, col, name) ?? throw new InvalidOperationException("There is no name at this position.");
        if (made.Error is { } why) throw new InvalidOperationException(why);
        Dictionary<string, object[]> changes = new() { [uri] = [.. made.InFile.Select(Positions.Edit)] };
        foreach ((string song, Doc open) in docs.Where(o => !o.Value.IsTracker && file.Length > 0))
        {
            EditResult lists = TrackerLanguage.RenameInSong(open.Parse(spec), d.Text, file, line, col, name);
            if (!lists.Ok) throw new InvalidOperationException(lists.Error);
            if (lists.Edits.Count > 0) changes[song] = [.. lists.Edits.Select(Positions.Edit)];
        }

        return new { changes };
    }

    // "Move the source to a file" and "Keep the file in the song": the change makes the file itself, so an editor that cannot do that is not offered it
    private IEnumerable<object> TrackerActions(string uri, Doc d, AmpleDocument parsed, int startLine, int endLine)
    {
        if (trackers is null || InProject(uri) is null) yield break;
        BlockNode? block = parsed.Blocks.FirstOrDefault(b => b.Type == "tracker" && !b.Skipped && b.Line + 1 <= endLine && b.CloseLine + 1 >= startLine);
        if (block is null) yield break;
        bool inline = block.Parameters.Any(x => RawBodies.IsWritten(block.Type, x));
        string file = Comments.WithoutTrailing(block.Parameters.LastOrDefault(x => x.Name == "file")?.Value ?? string.Empty).Trim().Trim('"');
        if (inline && file.Length == 0 && createsFiles && trackers.Extract(d.Text, block.Name) is { File: { } made } move && UriOf(made) is { } created)
        {
            object[] steps =
            [
                new { kind = "create", uri = created, options = new { overwrite = false, ignoreIfExists = false } },
                new { textDocument = new { uri = created, version = (int?)null }, edits = new[] { new { range = Positions.RangeOf(0, 0, 0, 0), newText = move.Text } } },
                new { textDocument = new { uri, version = (int?)d.Version }, edits = new[] { new { range = Positions.Whole(d.Text), newText = move.Song } } },
            ];
            yield return new { title = $"Move the source to a file ({made})", kind = "refactor.extract", edit = new { documentChanges = steps } };
        }
        else if (!inline && file.EndsWith(TrackerLanguage.Extension, StringComparison.OrdinalIgnoreCase) && trackers.Embed(d.Text, block.Name) is { } inside)
        {
            Dictionary<string, object[]> changes = new() { [uri] = [new { range = Positions.Whole(d.Text), newText = inside.Song }] };
            yield return new { title = "Keep the file in the song", kind = "refactor.inline", edit = new { changes } };
        }
    }
}
