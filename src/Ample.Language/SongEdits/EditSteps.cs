namespace Ample.Language;

/// <summary>A text that is changed in steps: each step is made on the parse of the text the one before left. The first refusal ends it, and then the whole edit is refused.</summary>
/// <param name="text">The text.</param>
/// <param name="context">The language data and the parser.</param>
internal sealed class EditSteps(string text, SongEditContext context)
{
    private AmpleDocument? parsed;

    /// <summary>Gets the text so far.</summary>
    public string Text { get; private set; } = text;

    /// <summary>Gets why a step was refused, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>Gets the parse of the text so far.</summary>
    public AmpleDocument Doc => parsed ??= context.Parse(Text);

    /// <summary>Gets the language data of the song, with its own components.</summary>
    public SpecData Spec => Doc.Spec ?? context.Spec;

    /// <summary>Gets the options of the project that work out the notes of a pipeline (<see cref="SongEditContext.NoteOptions"/>).</summary>
    /// <returns>The options.</returns>
    public ParseOptions NoteOptions() => context.NoteOptions();

    /// <summary>Gets what stops the edit.</summary>
    public CancellationToken Cancellation => context.Cancellation;

    /// <summary>Makes one step; nothing happens after a refusal.</summary>
    /// <param name="edit">The step.</param>
    /// <returns>True when it was made.</returns>
    public bool Do(Func<AmpleDocument, EditResult> edit)
    {
        if (Error is not null) return false;
        EditResult made = edit(Doc);
        if (!made.Ok)
        {
            Error = made.Error;
            return false;
        }

        if (made.Edits.Count == 0) return true;
        Text = Edits.Apply(Text, made.Edits);
        parsed = null;
        return true;
    }

    /// <summary>Makes one step that works on the text itself; nothing happens after a refusal.</summary>
    /// <param name="edit">The step: the text and the language data in, the new text or the reason out.</param>
    public void Take(Func<string, SpecData, (string? Text, string? Error)> edit)
    {
        if (Error is not null) return;
        (string? next, string? error) = edit(Text, Spec);
        if (next is null)
        {
            Error = error ?? "The edit could not be made.";
            return;
        }

        Text = next;
        parsed = null;
    }

    /// <summary>The result of all steps.</summary>
    /// <param name="selection">What is chosen after them, or null when that stays.</param>
    /// <returns>The new text, or the refusal.</returns>
    public SongEditResult Result(SongSelection? selection = null) => Error is null ? SongEditResult.Of(Text, selection) : SongEditResult.Refuse(Error);
}
