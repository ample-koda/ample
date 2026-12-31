using System.Text.Json;

namespace Ample.Language;

/// <summary>What an edit may read besides the text: the language data and the parser of the caller (the project's own options live in it).</summary>
/// <param name="Spec">The language data.</param>
/// <param name="Parse">Parses a text of this song (an edit of the view block or of a sequence never calls it).</param>
/// <param name="NoteOptions">
/// Gives the options that work out the notes of a pipeline of this project (its files, its MIDI files, its capabilities and the note limit), from the factory of
/// the host: an edit that writes out the notes of a clip needs them. It has no default, so that no host can leave it out.
/// </param>
public sealed record SongEditContext(SpecData Spec, Func<string, AmpleDocument> Parse, Func<ParseOptions> NoteOptions)
{
    /// <summary>Gets what stops a list of edits (the page that asked for it went away): looked at before every edit and before every parse.</summary>
    public CancellationToken Cancellation { get; init; }

    /// <summary>
    /// Gets what parses a text of this song when the components of some files are known and the files are not in the project yet (a paste from another project). It has the options of this
    /// project, as <see cref="Parse"/> has. Null when the host cannot do it: such a paste is refused then.
    /// </summary>
    public Func<string, ComingComponents, AmpleDocument>? ParseWith { get; init; }
}

/// <summary>Components of files that are copied into the project together with an edit.</summary>
/// <param name="Components">The components.</param>
/// <param name="Files">The files as the import lines name them.</param>
public sealed record ComingComponents(IReadOnlyList<ComponentDefinition> Components, IReadOnlyList<string> Files);

/// <summary>One edit as data: its type and its fields, read with a check of each field (a field of another kind is a refusal, never an exception for the caller).</summary>
/// <param name="json">The edit: an object with a <c>type</c>.</param>
public readonly struct SongEditOp(JsonElement json)
{
    /// <summary>The longest list a field may hold.</summary>
    public const int MaxItems = 10_000;

    /// <summary>Gets the edit as it came.</summary>
    public JsonElement Json { get; } = json;

    /// <summary>Gets the type (<c>view.ungroup</c>).</summary>
    public string Type => Text("type");

    /// <summary>A required text.</summary>
    /// <param name="name">The field.</param>
    /// <returns>The text.</returns>
    public string Text(string name) => TextOrNull(name) ?? throw new SongEditFieldException(name, "a text");

    /// <summary>A text, or null when the field is not there (or null).</summary>
    /// <param name="name">The field.</param>
    /// <returns>The text.</returns>
    public string? TextOrNull(string name) => Field(name) switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } v => v.GetString(),
        _ => throw new SongEditFieldException(name, "a text"),
    };

    /// <summary>A required whole number.</summary>
    /// <param name="name">The field.</param>
    /// <returns>The number.</returns>
    public int Whole(string name) => WholeOrNull(name) ?? throw new SongEditFieldException(name, "a whole number");

    /// <summary>A whole number, or null when the field is not there (or null).</summary>
    /// <param name="name">The field.</param>
    /// <returns>The number.</returns>
    public int? WholeOrNull(string name) => Field(name) switch
    {
        null => null,
        { ValueKind: JsonValueKind.Number } v when v.TryGetInt32(out int whole) => whole,
        _ => throw new SongEditFieldException(name, "a whole number"),
    };

    /// <summary>A required finite number.</summary>
    /// <param name="name">The field.</param>
    /// <returns>The number.</returns>
    public double Number(string name) => NumberOrNull(name) ?? throw new SongEditFieldException(name, "a number");

    /// <summary>A finite number, or null when the field is not there (or null).</summary>
    /// <param name="name">The field.</param>
    /// <returns>The number.</returns>
    public double? NumberOrNull(string name) => Field(name) switch
    {
        null => null,
        { ValueKind: JsonValueKind.Number } v when v.TryGetDouble(out double d) && double.IsFinite(d) => d,
        _ => throw new SongEditFieldException(name, "a number"),
    };

    /// <summary>A required yes or no.</summary>
    /// <param name="name">The field.</param>
    /// <returns>The answer.</returns>
    public bool Flag(string name) => FlagOrNull(name) ?? throw new SongEditFieldException(name, "true or false");

    /// <summary>A yes or no, or null when the field is not there (or null).</summary>
    /// <param name="name">The field.</param>
    /// <returns>The answer.</returns>
    public bool? FlagOrNull(string name) => Field(name) switch
    {
        null => null,
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        _ => throw new SongEditFieldException(name, "true or false"),
    };

    /// <summary>A required list of texts.</summary>
    /// <param name="name">The field.</param>
    /// <returns>The texts.</returns>
    public IReadOnlyList<string> Texts(string name) =>
        [.. Items(name).Select(v => v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new SongEditFieldException(name, "a list of texts"))];

    /// <summary>A list of objects, each read as an edit is (none when the field is not there).</summary>
    /// <param name="name">The field.</param>
    /// <returns>The objects.</returns>
    public IReadOnlyList<SongEditOp> Objects(string name) => Field(name) is null
        ? []
        : [.. Items(name).Select(v => v.ValueKind == JsonValueKind.Object ? new SongEditOp(v) : throw new SongEditFieldException(name, "a list of objects"))];

    /// <summary>An object, read as an edit is, or null when the field is not there (or null).</summary>
    /// <param name="name">The field.</param>
    /// <returns>The object.</returns>
    public SongEditOp? ObjectOrNull(string name) => Field(name) switch
    {
        null => null,
        { ValueKind: JsonValueKind.Object } v => new SongEditOp(v),
        _ => throw new SongEditFieldException(name, "an object"),
    };

    /// <summary>Whether the field is there, also when it is null (a value that is taken away).</summary>
    /// <param name="name">The field.</param>
    /// <returns>True when it is.</returns>
    public bool Has(string name) => Json.TryGetProperty(name, out _);

    private List<JsonElement> Items(string name)
    {
        if (Field(name) is not { ValueKind: JsonValueKind.Array } list) throw new SongEditFieldException(name, "a list");
        if (list.GetArrayLength() > MaxItems) throw new SongEditFieldException(name, "a list of at most 10000 items");
        return [.. list.EnumerateArray()];
    }

    private JsonElement? Field(string name) =>
        Json.ValueKind == JsonValueKind.Object && Json.TryGetProperty(name, out JsonElement v) && v.ValueKind != JsonValueKind.Null ? v : null;
}

/// <summary>A field of an edit is missing or of another kind; <see cref="SongEdits.Run"/> answers it as a refusal.</summary>
/// <param name="field">The field.</param>
/// <param name="wanted">What it must be.</param>
internal sealed class SongEditFieldException(string field, string wanted) : Exception($"The field '{field}' of the edit must be {wanted}.");
