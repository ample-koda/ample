namespace Ample.Language;

/// <summary>What is chosen after an edit: the thing the person goes on with (the new group, the copied block, the renamed pattern).</summary>
/// <param name="Kind">What the names are: <c>block</c>, <c>group</c>, <c>pattern</c>, <c>channel</c>, <c>clip</c>, <c>section</c>, <c>marker</c> ...</param>
/// <param name="Names">The names, in order (none: nothing is chosen any more).</param>
/// <param name="Index">The place in its list, for a thing without a name of its own (a clip), or -1.</param>
public sealed record SongSelection(string Kind, IReadOnlyList<string> Names, int Index = -1)
{
    /// <summary>One chosen block.</summary>
    /// <param name="name">The block.</param>
    /// <returns>The selection.</returns>
    public static SongSelection Block(string name) => new("block", [name]);

    /// <summary>Several chosen blocks.</summary>
    /// <param name="names">The blocks.</param>
    /// <returns>The selection.</returns>
    public static SongSelection Blocks(IEnumerable<string> names) => new("block", [.. names]);

    /// <summary>One chosen thing of a kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The selection.</returns>
    public static SongSelection One(string kind, string name) => new(kind, [name]);

    /// <summary>One chosen thing without a name of its own, by its place in its list.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="index">Its place.</param>
    /// <returns>The selection.</returns>
    public static SongSelection At(string kind, int index) => new(kind, [], index);

    /// <summary>Nothing of a kind is chosen any more.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The selection.</returns>
    public static SongSelection None(string kind) => new(kind, []);

    /// <inheritdoc/>
    public bool Equals(SongSelection? other) =>
        other is not null && Kind == other.Kind && Index == other.Index && Names.SequenceEqual(other.Names, StringComparer.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Kind, Index, Names.Count);
}

/// <summary>
/// The result of an edit of a song text (docs/song-edits.md): the new text and what is chosen after it, or the reason it was refused. The same text comes back when
/// the edit changes nothing, so that it is no step of Undo.
/// </summary>
/// <param name="Text">The new text, or null when the edit was refused.</param>
/// <param name="Selection">What is chosen after the edit, or null when the edit leaves the selection as it is.</param>
/// <param name="Error">Why the edit was refused, or null.</param>
public sealed record SongEditResult(string? Text, SongSelection? Selection, string? Error)
{
    /// <summary>Gets a value indicating whether the edit was made.</summary>
    public bool Ok => Error is null;

    /// <summary>Gets a short account of what the edit did, for the person, or null.</summary>
    public string? Summary { get; init; }

    /// <summary>A text, and what is chosen after the edit.</summary>
    /// <param name="text">The new text.</param>
    /// <param name="selection">The selection, or null when it stays.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Of(string text, SongSelection? selection = null) => new(text, selection, null);

    /// <summary>A refusal: nothing changes.</summary>
    /// <param name="error">Why, in a sentence for the person.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Refuse(string error) => new(null, null, error);

    /// <summary>The result of an operation of <see cref="Edits"/> on a text.</summary>
    /// <param name="text">The text the edits were made for.</param>
    /// <param name="edits">The edits, or their refusal.</param>
    /// <param name="selection">The selection, or null when it stays.</param>
    /// <returns>The result (the same text when there are no edits).</returns>
    public static SongEditResult From(string text, EditResult edits, SongSelection? selection = null)
    {
        ArgumentNullException.ThrowIfNull(edits);
        return edits.Ok
            ? new SongEditResult(edits.Edits.Count == 0 ? text : Edits.Apply(text, edits.Edits), selection, null) { Summary = edits.Summary }
            : Refuse(edits.Error!);
    }
}
