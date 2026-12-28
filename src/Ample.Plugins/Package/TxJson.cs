using System.Text.Json.Nodes;
using Ample.Core.Abstractions;

namespace Ample.Plugins.Package;

/// <summary>
/// Reads the manifest and the entry facts of a package, which anyone can write: a value that is not there is null, a value of another kind than it should be makes
/// it a damaged package (AMP5421), never an error of the program.
/// </summary>
internal static class TxJson
{
    /// <summary>A field of an object.</summary>
    /// <param name="node">The object, or null.</param>
    /// <param name="name">The name.</param>
    /// <returns>The value, or null when the object or the field is not there.</returns>
    public static JsonNode? Field(this JsonNode? node, string name) => node switch
    {
        null => null,
        JsonObject o => o[name],
        _ => throw Damaged(name),
    };

    /// <summary>A field that is a text.</summary>
    /// <param name="node">The object, or null.</param>
    /// <param name="name">The name.</param>
    /// <returns>The text, or null when it is not there.</returns>
    public static string? Text(this JsonNode? node, string name) => node.Field(name) switch
    {
        null => null,
        JsonValue v when v.TryGetValue(out string? text) => text,
        _ => throw Damaged(name),
    };

    /// <summary>A field that has to be there and is a text.</summary>
    /// <param name="node">The object.</param>
    /// <param name="name">The name.</param>
    /// <returns>The text.</returns>
    public static string Need(this JsonNode? node, string name) => node.Text(name) ?? throw Damaged(name);

    /// <summary>A field that is a whole number.</summary>
    /// <param name="node">The object, or null.</param>
    /// <param name="name">The name.</param>
    /// <returns>The number, or null when it is not there.</returns>
    public static long? Number(this JsonNode? node, string name) => node.Field(name) switch
    {
        null => null,
        JsonValue v when v.TryGetValue(out long whole) => whole,
        JsonValue v when v.TryGetValue(out int small) => small,
        _ => throw Damaged(name),
    };

    /// <summary>A field that is a list.</summary>
    /// <param name="node">The object, or null.</param>
    /// <param name="name">The name.</param>
    /// <returns>The list; empty when it is not there.</returns>
    public static JsonArray List(this JsonNode? node, string name) => node.Field(name) switch
    {
        null => [],
        JsonArray list => list,
        _ => throw Damaged(name),
    };

    private static AmpleException Damaged(string name) => new("AMP5421", $"The package says something about itself that cannot be right (\"{name}\"): it is damaged.");
}
