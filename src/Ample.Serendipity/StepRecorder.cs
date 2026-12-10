namespace Ample.Serendipity;

/// <summary>
/// Turns what happens in one document into Redux steps, as plan/native-studio-redux.md says: typing is one step per group (the text from before the first key to the text now, flushed
/// by the caller after a pause, at a blur, a build, a save or a close), a graphical edit is one step of its own, and an undo or a redo is a step of its own. It knows nothing about
/// windows or timers: the caller says when a group ends. A step is only made when the text really changed.
/// </summary>
/// <param name="path">The project-relative path of the document (forward slashes).</param>
/// <param name="record">Where the steps go (<see cref="StudioRedux.Record"/>).</param>
/// <param name="clock">The clock, for a test; null for the real time.</param>
public sealed class StepRecorder(string path, Func<ReduxStep, ReduxRecordResult> record, Func<DateTimeOffset>? clock = null)
{
    private string? typingBefore;
    private string? typingAfter;
    private long typingRevision;

    /// <summary>Gets whether typed text waits for the end of its group.</summary>
    public bool HasPendingTyping => typingBefore is not null;

    /// <summary>Tells the recorder that the text changed by typing (or by anything that is not a graphical edit, an undo or a redo).</summary>
    /// <param name="before">The text before this change.</param>
    /// <param name="after">The text after it.</param>
    /// <param name="revision">The revision of the document text after the change.</param>
    public void Typed(string before, string after, long revision)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        typingBefore ??= before;   // the group starts with the text before its first change
        typingAfter = after;
        typingRevision = revision;
    }

    /// <summary>Ends the typing group: one step from the text before the first key to the text now (nothing when the text is the same again).</summary>
    public void FlushTyping()
    {
        if (typingBefore is not { } before || typingAfter is not { } after) return;
        typingBefore = typingAfter = null;
        if (string.Equals(before, after, StringComparison.Ordinal)) return;   // typed and deleted again: nothing changed
        record(new ReduxStep(ReduxKind.Typing, path, DescribeTyping(before, after), NewGroup(), typingRevision, before, after, Now()));
    }

    /// <summary>Records a graphical edit (the typing before it ends first, so the order is right).</summary>
    /// <param name="description">What was done, for people ("Moved riff.").</param>
    /// <param name="before">The text before.</param>
    /// <param name="after">The text after.</param>
    /// <param name="revision">The revision of the text after the edit.</param>
    public void Edit(string description, string before, string after, long revision) => Step(ReduxKind.Edit, description, before, after, revision);

    /// <summary>Records a moment that changed the text (a big paste, a replace all): a step of its own, after the typing before it.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="description">What was done.</param>
    /// <param name="before">The text before.</param>
    /// <param name="after">The text after.</param>
    /// <param name="revision">The revision of the text after.</param>
    public void Moment(ReduxKind kind, string description, string before, string after, long revision) => Step(kind, description, before, after, revision);

    /// <summary>Records a moment that leaves the text as it is (a build): the typing before it ends first, and the text it was about is kept.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="description">What was done.</param>
    /// <param name="text">The text at that moment.</param>
    /// <param name="revision">Its revision.</param>
    public void Marker(ReduxKind kind, string description, string text, long revision)
    {
        ArgumentNullException.ThrowIfNull(text);
        FlushTyping();
        record(new ReduxStep(kind, path, description, NewGroup(), revision, null, text, Now()));
    }

    /// <summary>Records an undo or a redo.</summary>
    /// <param name="description">"Undone" or "Redone".</param>
    /// <param name="before">The text before.</param>
    /// <param name="after">The text after.</param>
    /// <param name="revision">The revision of the text after.</param>
    public void Navigated(string description, string before, string after, long revision) => Step(ReduxKind.UndoRedo, description, before, after, revision);

    private void Step(ReduxKind kind, string description, string before, string after, long revision)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        FlushTyping();
        if (string.Equals(before, after, StringComparison.Ordinal)) return;
        record(new ReduxStep(kind, path, description.TrimEnd('.'), NewGroup(), revision, before, after, Now()));
    }

    /// <summary>Makes the one-line description of a typing group: the line it started at and how many characters came and went.</summary>
    /// <param name="before">The text before the group.</param>
    /// <param name="after">The text after it.</param>
    /// <returns>The description.</returns>
    public static string DescribeTyping(string before, string after)
    {
        ReduxPatch patch = ReduxPatch.Compute(before, after);
        int line = 1;
        for (int i = 0; i < patch.Start && i < before.Length; i++)
        {
            if (before[i] == '\n') line++;
        }

        string added = patch.Inserted.Length == 0 ? string.Empty : $"+{patch.Inserted.Length}";
        string removed = patch.Removed.Length == 0 ? string.Empty : $"-{patch.Removed.Length}";
        return $"Typed at line {line} ({string.Join(' ', new[] { added, removed }.Where(s => s.Length > 0))} characters)";
    }

    private static string NewGroup() => Guid.NewGuid().ToString("N");

    private DateTimeOffset Now() => clock?.Invoke() ?? DateTimeOffset.UtcNow;
}
