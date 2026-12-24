using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>What an edit does to the text on screen.</summary>
/// <param name="Patches">The changes of the host text (the song or the file), sorted and apart: one step of undo.</param>
/// <param name="Files">New sample files, by their path in the project; they are written first.</param>
/// <param name="Issues">What the core says about it: losses, or why it was refused.</param>
/// <param name="Selection">The selection afterwards, or null.</param>
/// <param name="Problem">Why nothing changes, or null.</param>
/// <param name="Elsewhere">Whether a number or a name changed in a file, so that the lists of a song that plays it may mean something else now.</param>
public sealed record TrackerDocumentEdit(
    IReadOnlyList<TextPatch> Patches, IReadOnlyList<(string Path, byte[] Bytes)> Files, IReadOnlyList<TrackerIssue> Issues, TrackerSelection? Selection, string? Problem = null,
    bool Elsewhere = false);

/// <summary>
/// A module as the editors have it: the text of a <c>.ampletracker</c>, the <c>source { }</c> of a block in a song, or a module file that is only looked at. It turns a command into
/// changes of the text that is really open, and an issue of the core into a line of it. It never changes: an edit gives a new one. The twin of
/// <c>web/lib/tracker-host/tracker-document.mjs</c>.
/// </summary>
public sealed class TrackerDocument
{
    private TrackerDocument(string host, int headerLine, string folder, EmbeddedText? part, string text, TrackerLoadResult load)
    {
        Host = host;
        HeaderLine = headerLine;
        Folder = folder;
        Part = part;
        Text = text;
        Load = load;
    }

    /// <summary>The text that is open: the song, or the tracker file.</summary>
    public string Host { get; }

    /// <summary>The 0-based line of the block in the song, or -1 for a file.</summary>
    public int HeaderLine { get; }

    /// <summary>What the editor says after a change in a file that the lists of a song cannot follow (<see cref="TrackerDocumentEdit.Elsewhere"/>).</summary>
    public const string LookAtSongs = "Songs that play this file keep their own lanes, mute, solo and subsong: check them.";

    /// <summary>The folder of the text in the project; empty for a song.</summary>
    public string Folder { get; }

    /// <summary>The body in the song, or null for a file.</summary>
    public EmbeddedText? Part { get; }

    /// <summary>The tracker text itself, its fill lines in it.</summary>
    public string Text { get; }

    /// <summary>What was read.</summary>
    public TrackerLoadResult Load { get; }

    /// <summary>The module, or null while the text cannot be read.</summary>
    public TrackerModule? Module => Load.Loaded?.Module;

    /// <summary>Whether it can be edited: a module file is only looked at.</summary>
    public bool IsText { get; private init; } = true;

    /// <summary>Reads a tracker file that is open as text.</summary>
    /// <param name="text">The text in the editor.</param>
    /// <param name="path">Its path in the project.</param>
    /// <param name="files">The files of the project.</param>
    /// <param name="token">Ends the wait.</param>
    /// <returns>The document.</returns>
    public static TrackerDocument OfFile(string text, string path, BuildFiles files, CancellationToken token)
    {
        string folder = path.Contains('/', StringComparison.Ordinal) ? path[..path.LastIndexOf('/')] : "";
        TrackerLoadResult load = TrackerFiles.TryLoadText(files, text, folder, TrackerPaths.SamplesOf(path), null, TrackerLimits.Default, token);
        return new TrackerDocument(text, -1, folder, null, text, load);
    }

    /// <summary>Reads the source of a block in a song that is open.</summary>
    /// <param name="song">The song in the editor.</param>
    /// <param name="block">The block, from a parse of that text.</param>
    /// <param name="files">The files of the project.</param>
    /// <param name="token">Ends the wait.</param>
    /// <returns>The document, or null when the block has no source.</returns>
    public static TrackerDocument? OfBlock(string song, BlockNode block, BuildFiles files, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (EmbeddedText.Find(song, block.Line, "source") is not { } part) return null;
        string samples = block.Parameters.FirstOrDefault(p => p.Name == "samples")?.Value is { } written ? Comments.WithoutTrailing(written).Trim().Trim('"') : TrackerPaths.SamplesOf(block.Name);
        TrackerLoadResult load = TrackerFiles.TryLoadText(files, part.Text, "", samples, block.NoteContext, TrackerLimits.Default, token);
        return new TrackerDocument(song, block.Line, "", part, part.Text, load);
    }

    /// <summary>Reads a module file, to look at and to play.</summary>
    /// <param name="path">Its path in the project.</param>
    /// <param name="files">The files of the project.</param>
    /// <param name="token">Ends the wait.</param>
    /// <param name="host">The song that plays it, when its block is open and not the file; empty for the file.</param>
    /// <returns>The document; its commands are refused.</returns>
    public static TrackerDocument OfModule(string path, BuildFiles files, CancellationToken token, string host = "")
    {
        string folder = path.Contains('/', StringComparison.Ordinal) ? path[..path.LastIndexOf('/')] : "";
        return new TrackerDocument(host, -1, folder, null, "", TrackerFiles.TryLoadFile(files, path, null, TrackerLimits.Default, token)) { IsText = false };
    }

    /// <summary>The line of the host text (0-based) that an issue is about.</summary>
    /// <param name="issue">The issue.</param>
    /// <returns>The line, or -1.</returns>
    public int LineOf(TrackerIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return Written(issue.Place.Line - 1);
    }

    /// <summary>The line of the open text that a row stands on, or the line where the module begins when the row is not written.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="row">The row.</param>
    /// <returns>The 0-based line.</returns>
    public int LineOf(int pattern, int row)
    {
        int line = Load.Loaded?.Parse?.Map.LineOfRow(pattern, row) ?? 0;
        return Math.Max(Part?.FirstLine ?? 0, Written(line - 1));
    }

    // a line of the text that the core read (0-based) in the text that is open
    private int Written(int line)
    {
        if (line < 0) return -1;
        if (Load.Fill is { } fill && line < fill.Lines.Count) line = fill.Lines[line].Line;
        return line + (Part?.FirstLine ?? 0);
    }

    /// <summary>Works out what a command changes.</summary>
    /// <param name="command">The command.</param>
    /// <param name="samples">Gives the sample files.</param>
    /// <returns>The changes, or why there are none.</returns>
    public TrackerDocumentEdit Apply(TrackerEditCommand command, TrackerSampleSource samples)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!IsText) return Refused("This is the original file. Make it editable first.");
        bool fills = TrackerFill.Has(Text);
        string text = fills ? WithoutFills(Text) : Text;
        if (fills && Module is { } now && FillProblem(command, now) is { } problem) return Refused(problem);
        TrackerEditResult result = TrackerEdit.Apply(text, command, samples);
        if (result.Patches.Count == 0 && result.Files.Count == 0)
        {
            TrackerIssue? error = result.Issues.FirstOrDefault(i => i.Severity == TrackerSeverity.Error);
            return new TrackerDocumentEdit([], [], result.Issues, result.Selection, error?.Message);
        }

        List<TextPatch> patches = [.. result.Patches];
        TrackerNewNumbers? numbers = Module is { } module ? TrackerBlockFollow.Numbers(command, module) : null;
        if (fills && numbers is { } n && !Join(patches, FillPatches(n.Channel))) return Refused("Bake the fill lines first: they stand where this changes the text.");
        List<TextPatch> host = Part is null ? patches : [.. Part.ToSong(patches)];
        if (Part is not null && numbers is { } m && !Join(host, TrackerBlockFollow.Patches(Host, HeaderLine, m)))
        {
            return Refused("The lists of the block could not follow this change.");
        }

        return new TrackerDocumentEdit(host, [.. result.Files.Select(f => (Folder.Length > 0 ? Folder + "/" + f.Path : f.Path, f.Bytes))], result.Issues, result.Selection,
            Elsewhere: Part is null && numbers is { Moves: true });
    }

    /// <summary>Writes the notes of fill lines out as plain rows.</summary>
    /// <param name="lines">The 0-based lines of the tracker text, or null for all.</param>
    /// <param name="song">What the expressions are worked out with, or null.</param>
    /// <returns>The changes, or why there are none.</returns>
    public TrackerDocumentEdit Bake(IReadOnlySet<int>? lines, Func<NotePipeline.Context>? song)
    {
        if (!IsText || !TrackerFill.Has(Text)) return Refused("There is no fill line here.");
        TrackerFillResult baked = TrackerFill.Bake(Text, song, lines);
        if (baked.Issues.FirstOrDefault(i => i.Severity == Severity.Error) is { } issue) return Refused(issue.Message);
        List<TextPatch> patches = [TextDifference(Text, baked.Text)];
        return new TrackerDocumentEdit(Part is null ? patches : Part.ToSong(patches), [], [], null);
    }

    /// <summary>Adds a fill line at the end of the text.</summary>
    /// <param name="line">The line, as <c>fill pattern 3 channel 2 rows 0..63 instrument 4 = ...</c>.</param>
    /// <param name="song">The song around it, for its helpers and tempo.</param>
    /// <returns>The change, or why there is none.</returns>
    public TrackerDocumentEdit AddFill(string line, Func<NotePipeline.Context>? song) => AddFills([line], bake: false, song);

    /// <summary>Adds fill lines at the end of the text, or the rows that they make.</summary>
    /// <param name="fills">The lines.</param>
    /// <param name="bake">Whether they are written out as rows at once.</param>
    /// <param name="song">The song around it, for its helpers and tempo.</param>
    /// <returns>The change, or why there is none.</returns>
    public TrackerDocumentEdit AddFills(IReadOnlyList<string> fills, bool bake, Func<NotePipeline.Context>? song)
    {
        ArgumentNullException.ThrowIfNull(fills);
        if (!IsText) return Refused("This is the original file. Make it editable first.");
        if (fills.Count == 0) return Refused("There is nothing to add.");
        string newline = Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n", text = Text.TrimEnd('\r', '\n', ' ', '\t');
        string next = text + newline + string.Join(newline, fills.Select(f => f.ReplaceLineEndings(" ").Trim())) + newline;
        int at = text.Count(c => c == '\n') + 1;
        if (TrackerFill.Expand(next, song).Issues.FirstOrDefault(i => i.Severity == Severity.Error && i.Line >= at) is { } issue) return Refused(issue.Message);
        if (bake)
        {
            next = TrackerFill.Bake(next, song, Enumerable.Range(at, fills.Count).ToHashSet()).Text;
            if (!next.EndsWith('\n')) next += newline;
        }

        List<TextPatch> patches = [TextDifference(Text, next)];
        return new TrackerDocumentEdit(Part is null ? patches : Part.ToSong(patches), [], [], null);
    }

    /// <summary>The host text with changes in it.</summary>
    /// <param name="patches">Sorted changes.</param>
    /// <returns>The text.</returns>
    public string Patched(IReadOnlyList<TextPatch> patches) => TrackerEdit.Patched(Host, patches);

    /// <summary>The one change that makes one text of another: what is equal at both ends stays.</summary>
    /// <param name="before">The old text.</param>
    /// <param name="after">The new text.</param>
    /// <returns>The change.</returns>
    public static TextPatch TextDifference(string before, string after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        int same = 0, most = Math.Min(before.Length, after.Length);
        while (same < most && before[same] == after[same]) same++;
        // whole lines, so that the indent of a song is put in the right places
        same = same == 0 ? 0 : before.LastIndexOf('\n', same - 1) + 1;
        int tail = 0;
        while (tail < most - same && before[^(tail + 1)] == after[^(tail + 1)]) tail++;
        while (tail > 0 && tail < before.Length && before[^(tail + 1)] != '\n') tail--;
        return new TextPatch(same, before.Length - same - tail, after[same..^tail]);
    }

    private static TrackerDocumentEdit Refused(string problem) => new([], [], [], null, problem);

    // the core never sees a fill line: it gets spaces in its place, so every other place stays the same
    private static string WithoutFills(string text)
    {
        char[] all = text.ToCharArray();
        HashSet<int> fills = [.. TrackerFill.Statements(text).Select(f => f.Line)];
        for (int i = 0, line = 0; i < all.Length; i++)
        {
            if (all[i] == '\n') line++;
            else if (all[i] != '\r' && fills.Contains(line)) all[i] = ' ';
        }

        return new string(all);
    }

    // a command that moves or numbers what a fill line makes needs plain rows
    private string? FillProblem(TrackerEditCommand command, TrackerModule module)
    {
        const string bake = "A fill line makes these notes. Bake it first, then change the notes.";
        const string all = "Bake the fill lines first: this gives patterns other numbers or rows.";
        TrackerSelection? s = command switch
        {
            TrackerEditCommand.SetCell c => Cell(c.Pattern, c.Row, c.Channel),
            TrackerEditCommand.TypeNote c => Cell(c.Pattern, c.Row, c.Channel),
            TrackerEditCommand.Clear c => c.Sel,
            TrackerEditCommand.Transpose c => c.Sel,
            TrackerEditCommand.ChangeInstrument c => c.Sel,
            TrackerEditCommand.Interpolate c => c.Sel,
            TrackerEditCommand.Amplify c => c.Sel,
            TrackerEditCommand.Randomize c => c.Sel,
            TrackerEditCommand.ReverseRows c => c.Sel,
            TrackerEditCommand.SwapChannels c => c.Sel,
            TrackerEditCommand.Grow c => c.Sel,
            TrackerEditCommand.Shrink c => c.Sel,
            TrackerEditCommand.Spread c => c.Sel,
            TrackerEditCommand.Rotate c => c.Sel,
            TrackerEditCommand.InsertRow c => Rest(c.Pattern, c.Row, c.Channels.IsDefaultOrEmpty ? 0 : c.Channels.Min(), c.Channels.IsDefaultOrEmpty ? 0 : c.Channels.Max()),
            TrackerEditCommand.DeleteRow c => Rest(c.Pattern, c.Row, c.Channels.IsDefaultOrEmpty ? 0 : c.Channels.Min(), c.Channels.IsDefaultOrEmpty ? 0 : c.Channels.Max()),
            TrackerEditCommand.Paste c => Rest(c.Pattern, c.Row, c.Channel, module.Channels.Length),
            _ => null,
        };
        if (s is not null) return TrackerFill.Touching(Text, s.Pattern, (s.Row1, s.Row2), (s.Channel1, s.Channel2)).Count > 0 ? bake : null;
        if (command is TrackerEditCommand.SetMany many)
        {
            return many.Cells.Any(c => TrackerFill.Touching(Text, c.Pattern, (c.Row, c.Row), (c.Channel, c.Channel)).Count > 0) ? bake : null;
        }

        return command is TrackerEditCommand.PatternAdd { At: not null } or TrackerEditCommand.PatternDelete or TrackerEditCommand.PatternSplit or TrackerEditCommand.PatternJoin
            or TrackerEditCommand.PatternDuplicate or TrackerEditCommand.PatternResize or TrackerEditCommand.PatternsRenumber or TrackerEditCommand.PatternsRemoveUnused
            or TrackerEditCommand.MakeUnique or TrackerEditCommand.CleanUp or TrackerEditCommand.ConvertFormat or TrackerEditCommand.FindReplace or TrackerEditCommand.InstrumentMove
            or TrackerEditCommand.ToInstruments or TrackerEditCommand.ChannelDuplicate ? all : null;

        static TrackerSelection Cell(int pattern, int row, int channel) => new(pattern, row, channel, TrackerColumn.Note, row, channel, TrackerColumn.Param);
        static TrackerSelection Rest(int pattern, int row, int first, int last) =>
            new(pattern, row, first == 0 ? 1 : first, TrackerColumn.Note, int.MaxValue, last == 0 ? int.MaxValue : last, TrackerColumn.Param);
    }

    private List<TextPatch> FillPatches(Func<int, int?> channel)
    {
        TextPatch change = TextDifference(Text, TrackerFill.Renumber(Text, p => p, channel));
        return change.Length == 0 && change.Replacement.Length == 0 ? [] : LineByLine(change);
    }

    // the difference reaches from the first fill line to the last; rows between them are left alone
    private List<TextPatch> LineByLine(TextPatch change)
    {
        string old = Text.Substring(change.Start, change.Length);
        string[] before = old.Split('\n'), after = change.Replacement.Split('\n');
        if (before.Length != after.Length) return [change];
        List<TextPatch> patches = [];
        int at = change.Start;
        for (int i = 0; i < before.Length; i++)
        {
            if (before[i] != after[i]) patches.Add(new TextPatch(at, before[i].Length, after[i]));
            at += before[i].Length + 1;
        }

        return patches;
    }

    // puts more changes in a list, by place; false when two of them touch the same text
    private static bool Join(List<TextPatch> patches, IReadOnlyList<TextPatch> more)
    {
        patches.AddRange(more);
        patches.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (int i = 1; i < patches.Count; i++) if (patches[i].Start < patches[i - 1].Start + patches[i - 1].Length) return false;
        return true;
    }
}
