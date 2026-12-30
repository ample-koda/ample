namespace Ample.Language;

/// <summary>A change of whole lines that an editor offers at a line (in the quick actions, and from a control in the gutter).</summary>
/// <param name="Id">What it does, for the editors (<c>notes.expand</c>, <c>notes.collapse</c>, <c>line.split</c>); a gutter control names it.</param>
/// <param name="Title">The label in the list (<c>Expand notes</c>).</param>
/// <param name="FirstLine">The first line it replaces (0-based).</param>
/// <param name="LastLine">The last line it replaces (0-based, inclusive).</param>
/// <param name="NewLines">The lines that take their place.</param>
public sealed record LineAction(string Id, string Title, int FirstLine, int LastLine, IReadOnlyList<string> NewLines)
{
    /// <summary>Gets how many items the action writes out one to a line (notes); an editor asks first above its limit (<see cref="NoteLines.AskAbove"/>). 0: never asks.</summary>
    public int Items { get; init; }

    /// <summary>Gets the question an editor asks before it applies an action of more than its limit of items (<c>Expand 480 notes into 480 lines?</c>), or null.</summary>
    public string? Question { get; init; }
}

/// <summary>A control in the gutter of a line: the editors draw <see cref="Glyph"/> and run the action <see cref="ActionId"/> (or their own view command) on a click.</summary>
/// <param name="Kind">What it is: <c>expand</c> and <c>collapse</c> (text actions), <c>fold</c> (a view of the editor that leaves the text alone).</param>
/// <param name="Glyph">The character drawn (<c>+</c>, <c>-</c>, <c>▸</c>).</param>
/// <param name="Tooltip">The text of its tooltip.</param>
/// <param name="ActionId">The <see cref="LineAction.Id"/> it runs, or null for a view command.</param>
public sealed record GutterMark(string Kind, string Glyph, string Tooltip, string? ActionId);

/// <summary>The text an action provider looks at.</summary>
/// <param name="Lines">The lines of the text.</param>
/// <param name="Line">The line (0-based).</param>
/// <param name="Version">The AMPLE version of the song (<see cref="AmpleVersions.OfText"/>).</param>
public sealed record LineContext(IReadOnlyList<string> Lines, int Line, int Version);

/// <summary>One kind of line action (notes, drums): what it offers at a line, and the controls it puts in the gutter.</summary>
public interface ILineActionProvider
{
    /// <summary>The actions at a line, in the order of the list.</summary>
    /// <param name="context">The text and the line.</param>
    /// <returns>The actions (none: empty).</returns>
    IEnumerable<LineAction> Actions(LineContext context);

    /// <summary>The gutter controls of a line.</summary>
    /// <param name="context">The text and the line.</param>
    /// <returns>The controls (none: empty).</returns>
    IEnumerable<GutterMark> Gutter(LineContext context);
}

/// <summary>
/// The line actions of the editors: the language server (code actions, with <c>data.id</c>) and the native Studio (quick actions) both ask here, so every
/// editor offers the same list. A new kind of action is a class that implements <see cref="ILineActionProvider"/> and one entry in <see cref="Providers"/>
/// (the browser twin of the gutter is web/lib/line-actions.mjs; see plan/notes-expand/HOOKS.md).
/// </summary>
public static class LineActions
{
    /// <summary>The providers, in the order their actions are listed.</summary>
    public static IReadOnlyList<ILineActionProvider> Providers { get; } = [new NoteLineActions(), new DrumLineActions(), new SplitLineActions(), new SpreadBlockActions()];

    private static LineContext Context(string text, int line)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new LineContext(text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'), line, AmpleVersions.OfText(text));
    }

    /// <summary>The actions at a line of a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line (0-based).</param>
    /// <returns>The actions.</returns>
    public static IReadOnlyList<LineAction> At(string text, int line)
    {
        LineContext c = Context(text, line);
        return line < 0 || line >= c.Lines.Count ? [] : [.. Providers.SelectMany(p => p.Actions(c))];
    }

    /// <summary>The gutter controls of a line of a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line (0-based).</param>
    /// <returns>The controls.</returns>
    public static IReadOnlyList<GutterMark> GutterAt(string text, int line)
    {
        LineContext c = Context(text, line);
        return line < 0 || line >= c.Lines.Count ? [] : [.. Providers.SelectMany(p => p.Gutter(c))];
    }

    /// <summary>The text with an action applied (line ends become LF where the text had CRLF).</summary>
    /// <param name="text">The text.</param>
    /// <param name="action">The action.</param>
    /// <returns>The new text.</returns>
    public static string Apply(string text, LineAction action)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(action);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];
        lines.RemoveRange(action.FirstLine, action.LastLine - action.FirstLine + 1);
        lines.InsertRange(action.FirstLine, action.NewLines);
        return string.Join(newline, lines);
    }

    /// <summary>Whether a line lies in the body of a midi-clip: the nearest line above it with less indent is the head of a midi-clip.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="line">The line (0-based).</param>
    /// <returns>True inside a midi-clip.</returns>
    public static bool InMidiClip(IReadOnlyList<string> lines, int line)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int indent = Indent(lines[line]);
        for (int k = line - 1; k >= 0; k--)
        {
            string t = lines[k].Trim();
            if (t.Length == 0 || t[0] == '#' || Indent(lines[k]) >= indent) continue;
            return t.StartsWith("midi-clip", StringComparison.Ordinal) && t.Length > 9 && t[9] is ' ' or '\t' && t.EndsWith('{');
        }

        return false;
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;
}

/// <summary>Expand a notes line one note to a line, collapse it back (<see cref="NoteLines"/>); ample 2 only.</summary>
public sealed class NoteLineActions : ILineActionProvider
{
    /// <inheritdoc/>
    public IEnumerable<LineAction> Actions(LineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Version < NoteLines.From) yield break;
        string line = context.Lines[context.Line];
        if (NoteLines.ReadCompact(line) is { } n && LineActions.InMidiClip(context.Lines, context.Line) && NoteLines.Expand(line) is { } lines)
        {
            int count = n.Words.Count;
            string noun = count == 1 ? "note" : "notes";
            string what = count == 1 ? "line" : "lines";
            yield return new LineAction("notes.expand", "Expand notes", context.Line, context.Line, lines)
            {
                Items = count,
                Question = $"Expand {count} {noun} into {count} {what}?",
            };
        }

        if (NoteLines.BlockAt(context.Lines, context.Line) is ({ } first, { } last) && LineActions.InMidiClip(context.Lines, first)
            && NoteLines.Collapse([.. context.Lines.Skip(first).Take(last - first + 1)]) is { } one)
        {
            yield return new LineAction("notes.collapse", "Collapse notes", first, last, [one]);
        }
    }

    /// <inheritdoc/>
    public IEnumerable<GutterMark> Gutter(LineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        string line = context.Lines[context.Line];
        if (NoteLines.ReadCompact(line) is not null && LineActions.InMidiClip(context.Lines, context.Line))
        {
            yield return new GutterMark("fold", "▸", "Fold line", null);
            if (context.Version >= NoteLines.From) yield return new GutterMark("expand", "+", "Expand notes", "notes.expand");
        }
        else if (context.Version >= NoteLines.From && context.Lines[context.Line].Trim() == "notes {"
            && NoteLines.BlockAt(context.Lines, context.Line) is not null && LineActions.InMidiClip(context.Lines, context.Line))
        {
            yield return new GutterMark("collapse", "-", "Collapse notes", "notes.collapse");
        }
    }
}

/// <summary>A line with more than one statement in a block body (<c>notes 1:0:1:45:100; bars 2</c>): "Split into 2 lines".</summary>
public sealed class SplitLineActions : ILineActionProvider
{
    /// <inheritdoc/>
    public IEnumerable<LineAction> Actions(LineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        string line = context.Lines[context.Line];
        string t = line.Trim();
        // a block head or a line with a brace of its own is left alone
        if (OneLineBlock.Read(line) is not null || t.EndsWith('{') || t.StartsWith('}') || t.StartsWith("composition", StringComparison.Ordinal)) yield break;
        IReadOnlyList<Statement> parts = Statements.Split(line, context.Version);
        if (parts.Count < 2 || parts.Any(p => p.Text is "}" or "{")) yield break;
        string indent = line[..(line.Length - line.TrimStart().Length)];
        // a comment after the last statement is part of its text (Statements.Split), so it stays on the last line
        List<string> lines = [.. parts.Select(p => indent + p.Text)];
        yield return new LineAction("line.split", $"Split into {parts.Count} lines", context.Line, context.Line, lines);
    }

    /// <inheritdoc/>
    public IEnumerable<GutterMark> Gutter(LineContext context) => [];
}

/// <summary>A block on one line (<see cref="OneLineBlock"/>): "Write the block over several lines".</summary>
public sealed class SpreadBlockActions : ILineActionProvider
{
    /// <inheritdoc/>
    public IEnumerable<LineAction> Actions(LineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        string line = context.Lines[context.Line];
        if (OneLineBlock.Read(line) is not { Problem: null } form || !SpreadText.Outside(context.Lines, context.Line)) yield break;   // a section is no block
        yield return new LineAction("block.spread", "Write the block over several lines", context.Line, context.Line, OneLineBlock.Lines(line, form));
    }

    /// <inheritdoc/>
    public IEnumerable<GutterMark> Gutter(LineContext context) => [];
}
