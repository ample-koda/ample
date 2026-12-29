using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Core.Abstractions;

/// <summary>
/// The one way to read a JSON file of a project. A key that is there twice makes the file damaged, as any other mistake in it does: a <see cref="JsonException"/>.
/// <see cref="JsonNode.Parse(string, JsonNodeOptions?, JsonDocumentOptions)"/> takes such a file and throws an ArgumentException at the first read of the object, which
/// no reader caught, and <see cref="JsonDocument"/> takes the last of the two, so two readers of one file could see two values (security finding 215).
/// </summary>
public static class StrictJson
{
    /// <summary>Reads JSON as a node.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The node, or null for <c>null</c>.</returns>
    /// <exception cref="JsonException">It is not JSON, or a key is there twice.</exception>
    public static JsonNode? Parse(string text)
    {
        using JsonDocument document = ParseDocument(text);
        return JsonNode.Parse(text);
    }

    /// <summary>Reads JSON as a document.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The document; the caller disposes of it.</returns>
    /// <exception cref="JsonException">It is not JSON, or a key is there twice.</exception>
    public static JsonDocument ParseDocument(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        JsonDocument document = JsonDocument.Parse(text);
        try
        {
            Check(document.RootElement);
            return document;
        }
        catch (Exception ex)
        {
            document.Dispose();
            if (ex is InvalidOperationException) throw new JsonException("A key is not valid text.", ex);   // half of a surrogate pair
            throw;
        }
    }

    // the depth is bounded: JsonDocument refuses more than 64 levels
    private static void Check(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in value.EnumerateArray()) Check(item);
        }

        if (value.ValueKind != JsonValueKind.Object) return;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (!seen.Add(property.Name)) throw new JsonException("A key is there twice.");
            Check(property.Value);
        }
    }
}
