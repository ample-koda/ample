using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Where the notes of a midi-clip come from, for the piano roll and the code: written as notes, made by a pipeline, or written as a melody or chords.</summary>
public enum ClipNotesSource
{
    /// <summary>Not a midi-clip, or one with nothing to bake (plain notes, no notes at all).</summary>
    None,

    /// <summary>The notes are a pipeline (<c>notes a.notes |&gt; transpose(+12)</c>): the roll shows what it makes, read-only.</summary>
    Pipeline,

    /// <summary>The clip is written with a melody or chords line: the roll shows what it plays, read-only.</summary>
    Written,
}

/// <summary>
/// Turning notes that are computed into notes that can be edited, as the web does (web/app/roll-views.js, pianoroll-lite.js): a pipeline is made plain notes or baked
/// (the notes it gives, stored and signed), and a clip written with a melody or chords is written out as the notes it plays (one edit; Undo brings the line back).
/// </summary>
public static class RollBake
{
    /// <summary>Where the notes of a block come from.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The source.</returns>
    public static ClipNotesSource SourceOf(BlockNode? block)
    {
        if (block is not { Type: "midi-clip" }) return ClipNotesSource.None;
        Parameter? notes = block.Parameters.LastOrDefault(p => p.Name == "notes");
        if (notes is not null) return NotePipeline.IsExpression(notes.Value) ? ClipNotesSource.Pipeline : ClipNotesSource.None;
        return WrittenLine(block) is null ? ClipNotesSource.None : ClipNotesSource.Written;
    }

    /// <summary>The line a clip is written with: melody (it wins over chords, as in the build) or chords, or null.</summary>
    /// <param name="block">The clip.</param>
    /// <returns>"melody", "chords" or null.</returns>
    public static string? WrittenLine(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        static bool HasText(Parameter p) => p.Value.Trim().Trim('"').Trim().Length > 0;
        return block.Parameters.LastOrDefault(p => p.Name == "melody" && HasText(p)) is not null ? "melody"
            : block.Parameters.LastOrDefault(p => p.Name == "chords" && HasText(p)) is not null ? "chords" : null;
    }

    /// <summary>The notes a clip written with a melody or chords plays, as the text of a notes line, and how many there are; null when it is not such a clip.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The clip.</param>
    /// <param name="whole">Whether the bars that the clip hides at its start are in it, for notes that are written beside the word.</param>
    /// <returns>The notes text and the count, or null.</returns>
    public static (string Text, int Count)? WrittenNotes(AmpleDocument doc, string block, bool whole = false)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || SourceOf(node) != ClipNotesSource.Written) return null;
        if (NoteFlow.ShorthandOf(whole ? ClipWindow.Whole(node) : node, AmpleVersions.Of(doc), ClipBars.Of(doc.Project, node)) is not { } made) return null;
        int count = made.Text.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Length;
        return (made.Text, count);
    }

    /// <summary>
    /// Writes a clip that is written with a melody or chords out as the notes it plays: the notes line is set and the melody and chords lines are removed,
    /// in one text (so one change, one Undo). The notes are the ones the piano roll shows for that clip.
    /// </summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="block">The clip.</param>
    /// <param name="count">How many notes were written.</param>
    /// <returns>The new text, or null with a reason.</returns>
    public static (string? Text, string? Error) WriteOut(string text, SpecData spec, string block, out int count)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        count = 0;
        AmpleDocument doc = Parser.Parse(text, spec);
        if (WrittenNotes(doc, block, whole: true) is not { } made) return (null, $"{block} is not a midi-clip written with a melody or chords.");
        if (Edits.SetParameter(doc, block, "notes", "\"" + made.Text + "\"", spec) is not { Ok: true } set) return (null, $"The notes of {block} could not be written.");
        string next = Edits.Apply(text, set.Edits);
        foreach (string line in new[] { "melody", "chords" })
        {
            AmpleDocument now = Parser.Parse(next, spec);
            if (now.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || !node.Parameters.Any(p => p.Name == line)) continue;
            if (Edits.RemoveParameter(now, block, line) is not { Ok: true } removed) return (null, $"The {line} line of {block} could not be removed.");
            next = Edits.Apply(next, removed.Edits);
        }

        count = made.Count;
        return (next, null);
    }
}
