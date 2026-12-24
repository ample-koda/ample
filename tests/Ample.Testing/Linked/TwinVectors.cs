using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Tests.Common;

/// <summary>
/// The C# side of one file of shared twin vectors (spec-tests/twins/README.md): the functions its cases name. The JavaScript side is
/// web/lib/test/twins/&lt;topic&gt;.mjs. A test project that links this file finds its adapters by itself.
/// </summary>
public abstract class TwinAdapter
{
    /// <summary>Gets the name of the vector file, without .json.</summary>
    public abstract string Topic { get; }

    /// <summary>Gets the functions: the named arguments of a case in, the value to compare out.</summary>
    public abstract IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; }
}

/// <summary>Reads the shared twin vectors and compares them with what an adapter gives.</summary>
public static class TwinVectors
{
    /// <summary>Gets the folder of the vector files.</summary>
    public static string Folder => Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "twins");

    /// <summary>The adapters in a test assembly, by topic (a class inside another class is a test of this file, not an adapter).</summary>
    /// <param name="assembly">The assembly.</param>
    /// <returns>The adapters.</returns>
    public static IReadOnlyList<TwinAdapter> AdaptersIn(Assembly assembly) =>
        [.. assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(TwinAdapter)) && !t.IsAbstract && !t.IsNested)
            .Select(t => (TwinAdapter)Activator.CreateInstance(t)!).OrderBy(a => a.Topic, StringComparer.Ordinal)];

    /// <summary>Runs every case of the file of an adapter.</summary>
    /// <param name="adapter">The adapter.</param>
    /// <returns>What is wrong; empty when this side does what the vectors say.</returns>
    public static List<string> ProblemsOf(TwinAdapter adapter)
    {
        string path = Path.Combine(Folder, adapter.Topic + ".json");
        if (!File.Exists(path)) return [$"spec-tests/twins/{adapter.Topic}.json is missing"];
        return ProblemsOf(adapter, JsonNode.Parse(File.ReadAllText(path))!.AsObject());
    }

    /// <summary>Runs every case of a file that was read.</summary>
    /// <param name="adapter">The adapter.</param>
    /// <param name="file">The file.</param>
    /// <returns>What is wrong.</returns>
    public static List<string> ProblemsOf(TwinAdapter adapter, JsonObject file)
    {
        List<string> wrong = [];
        HashSet<string> used = new(StringComparer.Ordinal);
        double tolerance = file["tolerance"]?.GetValue<double>() ?? 0;
        JsonArray cases = file["cases"]?.AsArray() ?? [];
        if (cases.Count == 0) wrong.Add("there are no cases");
        foreach (JsonNode? node in cases)
        {
            JsonObject c = node!.AsObject();
            string fn = c["fn"]!.GetValue<string>(), label = $"{fn}: {c["name"]}";
            used.Add(fn);
            string side = c.ContainsKey("csharp") ? "csharp" : "out";   // a difference on purpose says what each side gives, with the reason in "why"
            if (!c.ContainsKey(side))
            {
                wrong.Add($"{label}: the case has no \"out\" (node tools/twin-vectors.mjs --fill {adapter.Topic})");
            }
            else if (!adapter.Functions.TryGetValue(fn, out Func<JsonObject, JsonNode?>? run))
            {
                wrong.Add($"{label}: the C# adapter has no function {fn}");
            }
            else if (Try(run, c["in"]!.DeepClone().AsObject(), out JsonNode? got) is { } thrown)
            {
                wrong.Add($"{label}: {thrown}");
            }
            else if (Difference(c[side], got, tolerance, "out") is { } found)
            {
                wrong.Add($"{label}: {found}");
            }
        }

        wrong.AddRange(adapter.Functions.Keys.Where(k => !used.Contains(k)).Select(k => $"{k}: the adapter has this function but no case calls it"));
        return wrong;
    }

    /// <summary>The first place where two values differ, or null. A null field is the same as a missing one, a number is compared as a double.</summary>
    /// <param name="want">What the vectors say.</param>
    /// <param name="got">What came out.</param>
    /// <param name="tolerance">How far two numbers may lie apart.</param>
    /// <param name="path">The place.</param>
    /// <returns>The difference.</returns>
    public static string? Difference(JsonNode? want, JsonNode? got, double tolerance, string path)
    {
        JsonValueKind a = want?.GetValueKind() ?? JsonValueKind.Null, b = got?.GetValueKind() ?? JsonValueKind.Null;
        string expected = $"{path}: expected {Text(want)}, got {Text(got)}";
        if (a != b) return expected;
        if (a == JsonValueKind.Number) return Math.Abs(Number(want!) - Number(got!)) <= tolerance ? null : expected;
        if (a == JsonValueKind.String) return want!.GetValue<string>() == got!.GetValue<string>() ? null : expected;
        if (want is JsonArray list && got is JsonArray other)
        {
            if (list.Count != other.Count) return $"{path}: expected {list.Count} items, got {other.Count}: {Text(got)}";
            return Enumerable.Range(0, list.Count).Select(i => Difference(list[i], other[i], tolerance, $"{path}[{i}]")).FirstOrDefault(d => d is not null);
        }

        if (want is JsonObject fields && got is JsonObject others)
        {
            return fields.Select(p => p.Key).Union(others.Select(p => p.Key), StringComparer.Ordinal)
                .Select(k => Difference(fields[k], others[k], tolerance, $"{path}.{k}")).FirstOrDefault(d => d is not null);
        }

        return null;   // both null, true or false
    }

    /// <summary>A number for the vectors: NaN and the infinities are words, as the JavaScript side writes them.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The node.</returns>
    public static JsonNode Of(double value) =>
        double.IsFinite(value) ? JsonValue.Create(value) : JsonValue.Create(double.IsNaN(value) ? "NaN" : value > 0 ? "Infinity" : "-Infinity");

    /// <summary>A list for the vectors.</summary>
    /// <param name="items">The items.</param>
    /// <typeparam name="T">What they are.</typeparam>
    /// <param name="node">An item as a node.</param>
    /// <returns>The node.</returns>
    public static JsonArray List<T>(IEnumerable<T> items, Func<T, JsonNode?> node) => new([.. items.Select(node)]);

    /// <summary>A map for the vectors.</summary>
    /// <typeparam name="T">What the values are.</typeparam>
    /// <param name="map">The map.</param>
    /// <param name="node">A value as a node.</param>
    /// <returns>The node.</returns>
    public static JsonObject Map<T>(IEnumerable<KeyValuePair<string, T>> map, Func<T, JsonNode?> node) =>
        new(map.Select(p => KeyValuePair.Create(p.Key, node(p.Value))));

    internal static double Number(JsonNode node) => double.Parse(node.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);

    private static string Text(JsonNode? node)
    {
        string text = node?.ToJsonString() ?? "null";
        return text.Length > 300 ? text[..300] + "..." : text;
    }

    // a case that throws is one wrong case, not the end of the list
    private static string? Try(Func<JsonObject, JsonNode?> run, JsonObject arguments, out JsonNode? got)
    {
        got = null;
        try
        {
            got = run(arguments);
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return $"threw {ex.GetType().Name}: {ex.GetBaseException().Message} {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}";
        }
    }
}

/// <summary>The named arguments of a case, read as the adapters need them; an argument that is not there gives the default.</summary>
public static class TwinArguments
{
    /// <summary>A number.</summary>
    /// <param name="a">The arguments.</param>
    /// <param name="name">The name.</param>
    /// <param name="fallback">The value when it is not there.</param>
    /// <returns>The number.</returns>
    public static double Num(this JsonNode? a, string name, double fallback = 0) => a?[name] is { } n ? TwinVectors.Number(n) : fallback;

    /// <summary>A whole number.</summary>
    /// <param name="a">The arguments.</param>
    /// <param name="name">The name.</param>
    /// <param name="fallback">The value when it is not there.</param>
    /// <returns>The number.</returns>
    public static int Whole(this JsonNode? a, string name, int fallback = 0) => a?[name] is { } n ? checked((int)TwinVectors.Number(n)) : fallback;

    /// <summary>A text, or null.</summary>
    /// <param name="a">The arguments.</param>
    /// <param name="name">The name.</param>
    /// <returns>The text.</returns>
    public static string? Text(this JsonNode? a, string name) => a?[name]?.GetValue<string>();

    /// <summary>A text, or an empty one.</summary>
    /// <param name="a">The arguments.</param>
    /// <param name="name">The name.</param>
    /// <returns>The text.</returns>
    public static string Word(this JsonNode? a, string name) => a.Text(name) ?? string.Empty;

    /// <summary>A yes or no.</summary>
    /// <param name="a">The arguments.</param>
    /// <param name="name">The name.</param>
    /// <returns>True when it is there and true.</returns>
    public static bool Flag(this JsonNode? a, string name) => a?[name] is { } n && n.GetValue<bool>();

    /// <summary>A list; empty when it is not there.</summary>
    /// <typeparam name="T">What the items become.</typeparam>
    /// <param name="a">The arguments.</param>
    /// <param name="name">The name.</param>
    /// <param name="item">Reads an item.</param>
    /// <returns>The items.</returns>
    public static List<T> Items<T>(this JsonNode? a, string name, Func<JsonNode, T> item) => a?[name] is JsonArray list ? [.. list.Select(n => item(n!))] : [];

    /// <summary>A list of texts; empty when it is not there.</summary>
    /// <param name="a">The arguments.</param>
    /// <param name="name">The name.</param>
    /// <returns>The texts.</returns>
    public static List<string> Words(this JsonNode? a, string name) => a.Items(name, n => n.GetValue<string>());

    /// <summary>The fields of an object as texts; empty when it is not there.</summary>
    /// <param name="a">The arguments.</param>
    /// <param name="name">The name.</param>
    /// <returns>The fields.</returns>
    public static Dictionary<string, string> Fields(this JsonNode? a, string name) =>
        a?[name] is JsonObject o ? o.ToDictionary(p => p.Key, p => p.Value!.GetValue<string>(), StringComparer.Ordinal) : new(StringComparer.Ordinal);
}
