using Ample.Storage.BlackBox;

namespace Ample.Serendipity;

/// <summary>A branch (a line of the project history) as the history views read it.</summary>
/// <param name="Name">The name.</param>
/// <param name="Head">The newest revision.</param>
/// <param name="Archived">Whether it was dropped (it can be brought back).</param>
public sealed record OutlineLine(string Name, string Head, bool Archived);

/// <summary>A locked tag of the project history.</summary>
/// <param name="Name">The name.</param>
/// <param name="NodeId">The revision it names.</param>
/// <param name="Reason">Why it was made.</param>
public sealed record OutlineTag(string Name, string NodeId, string Reason);

/// <summary>A revision of the project history (only what the history views need).</summary>
/// <param name="NodeId">The id.</param>
/// <param name="ParentId">The revision before it, or null for the first.</param>
/// <param name="Message">Its note.</param>
/// <param name="At">When it was made (as the history writes it), or empty.</param>
/// <param name="Kind">What made it (start, checkpoint, promote, ...), or empty.</param>
/// <param name="Files">How many source files it holds.</param>
/// <param name="Redux">The AMPLE Redux record that made it, or null.</param>
/// <param name="Reclaimed">Whether a clean-up removed its content.</param>
public sealed record OutlineNode(string NodeId, string? ParentId, string Message, string At = "", string Kind = "", int Files = 0, long? Redux = null, bool Reclaimed = false)
{
    /// <summary>Gets the checkpoint of the other branch that a merge brought in, or null.</summary>
    public string? OtherId { get; init; }

    /// <summary>Gets a value indicating whether this merge counts no more: the files of its branch went back to a checkpoint from before it.</summary>
    public bool Undone { get; init; }

    /// <summary>
    /// Gets the open branches whose files are made from this merge, or null when the history does not say (a checkpoint that is no merge, or a history that was read
    /// without it). One branch can have taken a merge back with a restore while another one still holds it.
    /// </summary>
    public IReadOnlyList<string>? HeldBy { get; init; }

    /// <summary>Gets the name of its AMPLE Redux record ("AR-12"), or null.</summary>
    public string? ReduxRef => Redux is long sequence ? ReduxRecordReference.Compact(sequence) : null;
}

/// <summary>The project history the views read: the lines, the tags, the revisions (oldest first) and the line the working files belong to.</summary>
/// <param name="Current">The current line.</param>
/// <param name="Lines">The lines.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Nodes">The revisions in the order they were made.</param>
public sealed record OutlineHistory(string Current, IReadOnlyList<OutlineLine> Lines, IReadOnlyList<OutlineTag> Tags, IReadOnlyList<OutlineNode> Nodes)
{
    /// <summary>Gets an empty history (a project without one yet).</summary>
    public static OutlineHistory Empty { get; } = new(string.Empty, [], [], []);

    /// <summary>Whether another read of the history says the same, so a view has nothing to draw again.</summary>
    /// <param name="other">The other read, or null.</param>
    /// <returns>True when the branch, the lines, the tags and the revisions are the same.</returns>
    public bool SameAs(OutlineHistory? other) =>
        other is not null && Current == other.Current && Lines.SequenceEqual(other.Lines) && Tags.SequenceEqual(other.Tags) && Nodes.SequenceEqual(other.Nodes);
}
