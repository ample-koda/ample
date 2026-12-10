using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// <c>ample_lookup</c> (todo R1, two topics of the web's lookup): "diagnostic" says what an error or warning code means, from spec/diagnostics.json; "impact" says what feeds
/// a block of a song and what it feeds. Both only read.
/// </summary>
public sealed partial class AssistantTools
{
    private static JsonObject LookupTool() => Tool(
        "ample_lookup",
        "Look something up. topic: diagnostic (name = an AMP code or word), impact (path = a song, name = a block), units, parameter (name = type.parameter),"
            + " howto (name = what you want to do), search (name = a word).",
        ("topic", "string", "diagnostic, impact, units, parameter, howto or search.", true),
        ("name", "string", "The code or word, or the block.", true),
        ("path", "string", "The song, for impact.", false));

    private string Lookup(string topic, string name, string path)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100) throw new ArgumentException("Give a name: a code, a word or a block.");
        return topic switch
        {
            "diagnostic" => DiagnosticHelp(name.Trim()),
            "impact" => Impact(path, name.Trim()),
            "units" => Ample.Docs.AssistantReference.Units(spec).ToJsonString(),
            "parameter" => Ample.Docs.AssistantReference.Parameter(spec, name.Trim()).ToJsonString(),
            "howto" => Ample.Docs.AssistantReference.HowTo(name.Trim()).ToJsonString(),
            "search" => Ample.Docs.AssistantReference.Search(spec, ampleRoot, name.Trim()).ToJsonString(),
            _ => throw new ArgumentException("The topics are diagnostic, impact, units, parameter, howto and search."),
        };
    }

    private string DiagnosticHelp(string wanted)
    {
        using JsonDocument file = JsonDocument.Parse(File.ReadAllText(Path.Combine(ampleRoot, "spec", "diagnostics.json")));
        JsonElement[] all = [.. file.RootElement.GetProperty("diagnostics").EnumerateArray()];
        JsonElement[] found = [.. all.Where(d => string.Equals(Text(d, "code"), wanted, StringComparison.OrdinalIgnoreCase))];
        if (found.Length == 0) found = [.. all.Where(d => Text(d, "title").Contains(wanted, StringComparison.OrdinalIgnoreCase)).Take(8)];
        if (found.Length == 0) return $"No code or title matches '{wanted}'.";
        return string.Join("\n\n", found.Select(d =>
            $"{Text(d, "code")} ({Text(d, "severity")}): {Text(d, "title")}\n{Text(d, "explanation")}"
            + (Text(d, "wrongExample") is { Length: > 0 } wrong ? "\nWrong: " + wrong : string.Empty)
            + (Text(d, "rightExample") is { Length: > 0 } right ? "\nRight: " + right : string.Empty)));

        static string Text(JsonElement d, string key) => d.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
    }

    private string Impact(string path, string block)
    {
        (_, string text) = Song(path);
        AmpleDocument doc = Parse(text);
        if (!doc.Blocks.Any(b => b.Name == block)) return $"There is no block '{block}'. Blocks: {string.Join(", ", doc.Blocks.Take(40).Select(b => b.Name))}.";
        ILookup<string, string> feeds = doc.Blocks.SelectMany(b => b.Froms.Select(f => (From: f.Block, To: b.Name))).ToLookup(c => c.From, c => c.To, StringComparer.Ordinal);
        ILookup<string, string> fedBy = doc.Blocks.SelectMany(b => b.Froms.Select(f => (From: f.Block, To: b.Name))).ToLookup(c => c.To, c => c.From, StringComparer.Ordinal);
        string[] down = Walk(feeds), up = Walk(fedBy);
        string? master = doc.Blocks.LastOrDefault(b => b.Type == "master")?.Name;
        return $"{block}\nFeeds directly: {List([.. feeds[block].Distinct()])}\nFurther down (all): {List(down)}\nFed by (all): {List(up)}\n"
            + (master is null ? "The song has no master block." : block == master || down.Contains(master) ? "It reaches the master." : "It does NOT reach the master.");

        // every block reachable from the start, each once (a loop in the song ends here)
        string[] Walk(ILookup<string, string> next)
        {
            HashSet<string> seen = new(StringComparer.Ordinal);
            Stack<string> todo = new([block]);
            while (todo.Count > 0)
            {
                foreach (string other in next[todo.Pop()])
                {
                    if (other != block && seen.Add(other)) todo.Push(other);
                }
            }

            return [.. seen.Order(StringComparer.Ordinal)];
        }

        static string List(string[] names) => names.Length == 0 ? "none" : string.Join(", ", names.Take(60));
    }
}
