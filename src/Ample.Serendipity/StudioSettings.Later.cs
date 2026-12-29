using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Ample.Serendipity;

/// <summary>Settings of a later version of the Studio: this version does not know their names, keeps them and writes them back.</summary>
public sealed partial class StudioSettings
{
    private JsonObject? later;   // the names of the file this version does not know, each in its group

    private JsonObject Node()
    {
        JsonObject all = (JsonObject)JsonSerializer.SerializeToNode(this, Json)!;
        if (later is not null) PutBack(later, all);
        return all;
    }

    private static JsonObject? LaterOf(string text)
    {
        try
        {
            return JsonNode.Parse(text) is JsonObject file ? Unknown(file, typeof(StudioSettings)) : null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;   // no JSON, or a name that is there twice
        }
    }

    // only the names of a settings class: a dictionary has the names of the person, and one that was removed must not come back
    private static JsonObject? Unknown(JsonObject file, Type type)
    {
        JsonTypeInfo known = Json.GetTypeInfo(type);
        if (known.Kind != JsonTypeInfoKind.Object) return null;
        JsonObject found = [];
        foreach ((string name, JsonNode? value) in file)
        {
            JsonPropertyInfo? own = known.Properties.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            JsonNode? keep = own is null ? value?.DeepClone() : value is JsonObject group ? Unknown(group, own.PropertyType) : null;
            if (own is null || keep is not null) found[own?.Name ?? name] = keep;
        }

        return found.Count == 0 ? null : found;
    }

    private static void PutBack(JsonObject from, JsonObject to)
    {
        foreach ((string name, JsonNode? value) in from)
        {
            if (!to.ContainsKey(name)) to[name] = value?.DeepClone();
            else if (value is JsonObject group && to[name] is JsonObject own) PutBack(group, own);
        }
    }
}
