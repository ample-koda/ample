using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Ample.Audio.Engine;

/// <summary>
/// The notes of a notes input grouped by bar, parsed once per input: the renderers that read one bar at a time ask here instead of parsing the whole
/// input for every bar. The notes of a bar keep the order of the input. Kept per byte array (the inputs of a render are never written after they are made).
/// </summary>
internal static class NotesByBar
{
    private static readonly ConditionalWeakTable<byte[], Dictionary<int, JsonElement[]>> Parsed = new();

    /// <summary>The notes of one bar of a notes input, in input order; a parse error, or a note without a bar, throws on every call as a parse per call did.</summary>
    public static JsonElement[] Of(byte[] data, int bar) =>
        Parsed.GetValue(data, Index).TryGetValue(bar, out JsonElement[]? notes) ? notes : [];

    private static Dictionary<int, JsonElement[]> Index(byte[] data)
    {
        using JsonDocument doc = JsonDocument.Parse(data);
        JsonElement root = doc.RootElement.Clone();   // the clone owns its memory, so the document can go back to the pool
        Dictionary<int, List<JsonElement>> bars = [];
        foreach (JsonElement n in root.GetProperty("notes").EnumerateArray())
        {
            int bar = n.GetProperty("bar").GetInt32();
            if (!bars.TryGetValue(bar, out List<JsonElement>? list)) bars[bar] = list = [];
            list.Add(n);
        }

        return bars.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
    }
}
