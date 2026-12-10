using System.Security.Cryptography;
using System.Text;

namespace Ample.Serendipity;

/// <summary>How much of what a person does goes into AMPLE Redux (the setting "Detail of the journal", plan/native-studio-redux.md).</summary>
public enum ReduxLevel
{
    /// <summary>Only the moments that matter: saves, builds, project open and close, a file closed with changes, replace all, a big paste, recovery drafts.</summary>
    Moments,

    /// <summary>The moments, plus every undoable step grouped as the plan says (the default).</summary>
    Steps,

    /// <summary>Everything, also every single undo step, the undo and redo steps themselves and preview-only changes.</summary>
    Everything,
}

/// <summary>What kind of thing a Redux record is about.</summary>
public enum ReduxKind
{
    /// <summary>A file was saved.</summary>
    Save,

    /// <summary>A build started or ended (with its take hashes).</summary>
    Build,

    /// <summary>A project was opened or closed.</summary>
    Project,

    /// <summary>A file was closed with changes (kept as a draft or discarded).</summary>
    CloseWithChanges,

    /// <summary>A replace all.</summary>
    ReplaceAll,

    /// <summary>A paste of several lines.</summary>
    Paste,

    /// <summary>A recovery draft was written.</summary>
    Draft,

    /// <summary>Typing, grouped after a pause.</summary>
    Typing,

    /// <summary>A graphical edit (move, connect, parameter, part, notes, mixer, component).</summary>
    Edit,

    /// <summary>An undo or a redo.</summary>
    UndoRedo,

    /// <summary>A change that only previews (not yet applied).</summary>
    Preview,
}

/// <summary>Which kinds a level records: one rule, used by every caller.</summary>
public static class ReduxPolicy
{
    /// <summary>Gets the lowest level that records a kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The level.</returns>
    public static ReduxLevel MinimumLevel(ReduxKind kind) => kind switch
    {
        ReduxKind.Save or ReduxKind.Build or ReduxKind.Project or ReduxKind.CloseWithChanges or ReduxKind.ReplaceAll or ReduxKind.Paste or ReduxKind.Draft => ReduxLevel.Moments,
        ReduxKind.Typing or ReduxKind.Edit => ReduxLevel.Steps,
        _ => ReduxLevel.Everything,
    };

    /// <summary>Tells whether a level records a kind. Lowering the level only records less from then on; it never deletes.</summary>
    /// <param name="level">The level that is set.</param>
    /// <param name="kind">The kind.</param>
    /// <returns>True when the kind is recorded.</returns>
    public static bool Records(ReduxLevel level, ReduxKind kind) => level >= MinimumLevel(kind);
}

/// <summary>One thing for Redux to remember, made on the UI thread (cheap) and written elsewhere. It names the document and the revision it is about.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Path">The project-relative path of the file, or empty for the project.</param>
/// <param name="Description">One short line for people ("Moved riff", "Replaced tempo (1)").</param>
/// <param name="GroupId">One action is one group (a replace all with many changes is one).</param>
/// <param name="Revision">The revision of the document text this is about, so a late record is never filed under another text.</param>
/// <param name="Before">The text before (or null when not known), hashed and diffed on the writer's thread.</param>
/// <param name="After">The text after (or null when the record is about the project).</param>
/// <param name="At">When it happened (UTC).</param>
public sealed record ReduxStep(ReduxKind Kind, string Path, string Description, string GroupId, long Revision, string? Before, string? After, DateTimeOffset At);

/// <summary>The small change between two texts: what was cut out and what was put in, around the part both have in common at the start and the end.</summary>
/// <param name="Start">Where the change starts (a character index in the old text).</param>
/// <param name="Removed">The text that was there and is gone.</param>
/// <param name="Inserted">The text that is there now.</param>
public sealed record ReduxPatch(int Start, string Removed, string Inserted)
{
    /// <summary>Works out the patch that turns one text into another (the common start and the common end are left out).</summary>
    /// <param name="before">The old text.</param>
    /// <param name="after">The new text.</param>
    /// <returns>The patch; empty strings when the texts are equal.</returns>
    public static ReduxPatch Compute(string before, string after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        int limit = Math.Min(before.Length, after.Length);
        int start = 0;
        while (start < limit && before[start] == after[start]) start++;
        int endBefore = before.Length, endAfter = after.Length;
        while (endBefore > start && endAfter > start && before[endBefore - 1] == after[endAfter - 1])
        {
            endBefore--;
            endAfter--;
        }

        return new ReduxPatch(start, before[start..endBefore], after[start..endAfter]);
    }

    /// <summary>Applies the patch to the text it was made from.</summary>
    /// <param name="before">The old text.</param>
    /// <returns>The new text.</returns>
    /// <exception cref="InvalidOperationException">The text is not the one the patch was made from.</exception>
    public string Apply(string before)
    {
        ArgumentNullException.ThrowIfNull(before);
        if (Start < 0 || Start + Removed.Length > before.Length || string.CompareOrdinal(before, Start, Removed, 0, Removed.Length) != 0)
        {
            throw new InvalidOperationException("The patch does not belong to this text.");
        }

        return string.Concat(before.AsSpan(0, Start), Inserted, before.AsSpan(Start + Removed.Length));
    }

    /// <summary>Gets the SHA-256 of a text (UTF-8) as lower case hex.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The hash.</returns>
    public static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? string.Empty)));
}
