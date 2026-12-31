using System.Text.Json;

namespace Ample.Language;

/// <summary>One kind of edit: a text in, a text and a selection out. The same input always gives the same result.</summary>
/// <param name="text">The song text (or the text of a sequence).</param>
/// <param name="op">The fields of the edit.</param>
/// <param name="context">The language data and the parser.</param>
/// <returns>The result.</returns>
internal delegate SongEditResult SongEditRule(string text, SongEditOp op, SongEditContext context);

/// <summary>
/// Every edit of a song text that an editor makes for the person, by type (docs/song-edits.md). The native Studio calls the functions of the families in process; the web Studio
/// sends the same edits as data (<c>POST /api/doc/song-edits</c>), so a rule exists once. The shared cases are in spec-tests/song-edits.
/// </summary>
public static class SongEdits
{
    /// <summary>The most edits in one list.</summary>
    public const int MaxOps = 1000;

    /// <summary>
    /// The most work of one list, in characters read: each edit reads the text once, and a parse of it counts as <see cref="ParseWeight"/> reads. It is counted and not timed, so
    /// the same list is refused on every machine. A song of 100 KB gets about 80 parses, some 20 seconds; the first edit of a list is always made.
    /// </summary>
    public const long MaxWork = 256L * 1024 * 1024;

    /// <summary>What a parse of a text costs next to an edit of it without one (measured on the largest song: 0.4 MB/s against 12 MB/s).</summary>
    public const int ParseWeight = 32;

    // one line per family: a family is a file of its own in this folder
    private static readonly Dictionary<string, SongEditRule> Rules = new(
        [
            .. ViewEdits.Rules,
            .. ChainEdits.Rules,
            .. SendEdits.Rules,
            .. PadSoundEdits.Rules,
            .. TakeHome.Rules,
            .. RouteEdits.Rules,
            .. KeyEdits.Rules,
            .. LineEdits.Rules,
            .. ClipEdits.Rules,
            .. TemplateEdits.Rules,
            .. TimelineEdits.Rules,
            .. SongTempoEdits.Rules,
            .. CurveEdits.Rules,
            .. SynthSectionEdits.Rules,
            .. SequenceEdits.Rules,
            .. SequenceLanes.Rules,
            .. EmbeddedSequence.Rules,
        ],
        StringComparer.Ordinal);

    /// <summary>Gets the types of the edits, in order.</summary>
    public static IReadOnlyList<string> Types { get; } = [.. Rules.Keys.Order(StringComparer.Ordinal)];

    /// <summary>Makes one edit.</summary>
    /// <param name="text">The text.</param>
    /// <param name="op">The edit: an object with a <c>type</c> and the fields of that type.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <returns>The new text and the selection, or why it was refused.</returns>
    public static SongEditResult Run(string text, JsonElement op, SongEditContext context)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(context);
        SongEditOp edit = new(op);
        try
        {
            if (!Rules.TryGetValue(edit.Type, out SongEditRule? rule)) return SongEditResult.Refuse("Unknown edit type.");
            // the rules work with the lines of a block: a block on one line is spread for them, and stays so only when the edit changed it
            if (SpreadText.Of(text, context.Spec) is not { } spread) return rule(text, edit, context);
            SongEditResult made = rule(spread.Text, edit, context);
            return made.Text is { } next ? made with { Text = spread.Back(next) } : made;
        }
        catch (SongEditFieldException ex)
        {
            return SongEditResult.Refuse(ex.Message);
        }
    }

    /// <summary>The rule of an edit on the text as it is written, without the spread of <see cref="Run"/>: what a caller gets that asks a family by name (the tests).</summary>
    internal static SongEditResult RunAsWritten(string text, JsonElement op, SongEditContext context)
    {
        SongEditOp edit = new(op);
        try
        {
            return Rules.TryGetValue(edit.Type, out SongEditRule? rule) ? rule(text, edit, context) : SongEditResult.Refuse("Unknown edit type.");
        }
        catch (SongEditFieldException ex)
        {
            return SongEditResult.Refuse(ex.Message);
        }
    }

    /// <summary>Makes a list of edits, each on the text the one before left: all of them or none.</summary>
    /// <param name="text">The text.</param>
    /// <param name="ops">The edits.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <returns>The last text and the last selection an edit gave, or the first refusal.</returns>
    public static SongEditResult RunAll(string text, IReadOnlyList<JsonElement> ops, SongEditContext context) => RunAll(text, ops, context, MaxWork);

    /// <summary>The same with another limit of the work (the tests).</summary>
    internal static SongEditResult RunAll(string text, IReadOnlyList<JsonElement> ops, SongEditContext context, long maxWork)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(ops);
        if (ops.Count == 0) return SongEditResult.Refuse("There is no edit in the list.");
        if (ops.Count > MaxOps) return SongEditResult.Refuse($"A list has at most {MaxOps} edits.");
        ArgumentNullException.ThrowIfNull(context);
        long work = 0;
        SongEditContext counted = context with
        {
            Parse = t =>
            {
                context.Cancellation.ThrowIfCancellationRequested();
                work += (long)t.Length * ParseWeight;
                return context.Parse(t);
            },
        };
        SongEditResult last = SongEditResult.Of(text);
        for (int i = 0; i < ops.Count; i++)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            if (work > maxWork) return SongEditResult.Refuse($"This list is too much work for a song of this size: it stopped after {i} of {ops.Count} edits, and nothing changed.");
            work += last.Text!.Length;
            SongEditResult next = Run(last.Text!, ops[i], counted);
            if (!next.Ok) return ops.Count == 1 ? next : SongEditResult.Refuse($"Edit {i + 1} of the list was refused, so nothing changed: {next.Error}");
            // the clips of several blocks that are moved or deleted together each have their own sentence
            bool together = ops[i].TryGetProperty("type", out JsonElement kind) && kind.ValueEquals("clip.arrange");
            last = next with { Selection = next.Selection ?? last.Selection, Summary = together ? Told(last.Summary, next.Summary) : next.Summary ?? last.Summary };
        }

        return last;
    }

    private static string? Told(string? before, string? now) => before is null || now is null || before == now ? now ?? before : before + " " + now;
}
