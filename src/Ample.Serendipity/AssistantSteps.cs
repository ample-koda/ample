using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Ample.Serendipity;

/// <summary>What a step of the assistant asked and what came back, as text for the panel (pure). Secrets are taken out and a long text is cut.</summary>
internal static class AssistantSteps
{
    /// <summary>The kind of the line that ends a step.</summary>
    public const string Result = "result";

    // what is looked at for secrets, before the text is cut to what is kept
    private const int MostRead = 40_000;

    /// <summary>The arguments of a tool, one under the other.</summary>
    /// <param name="arguments">The arguments.</param>
    public static string Asked(JsonObject? arguments)
    {
        StringBuilder all = new();
        foreach ((string key, JsonNode? value) in arguments ?? [])
        {
            string text = value is JsonValue one ? one.ToString() : value?.ToJsonString() ?? string.Empty;
            if (key == "thinking" || text.Length == 0) continue;
            if (all.Length > 0) all.Append('\n');
            all.Append(key).Append(text.Contains('\n', StringComparison.Ordinal) ? ":\n" : ": ").Append(text);
            if (all.Length > MostRead) break;
        }

        return Clean(all.ToString());
    }

    /// <summary>The answer of a tool: its text parts, or what it gave as it is.</summary>
    /// <param name="result">A text, a list of parts, or an object with the parts in <c>content</c>.</param>
    public static string Answer(JsonNode? result)
    {
        JsonNode? parts = result is JsonObject whole && whole.ContainsKey("content") ? whole["content"] : result;
        string text = parts switch
        {
            JsonArray list => string.Join("\n", list.Select(p => p is JsonObject part && part["text"] is JsonValue said ? said.ToString()
                : p is JsonObject other && other["type"] is JsonValue kind ? "[" + kind + "]" : p?.ToString() ?? string.Empty)),
            JsonObject o => o["message"] is JsonValue message ? message.ToString() : o.ToJsonString(),
            _ => parts?.ToString() ?? string.Empty,
        };
        return Clean(text);
    }

    /// <summary>How a step ended: "done" or "failed", with the time it took.</summary>
    /// <param name="failed">Whether it failed.</param>
    /// <param name="milliseconds">The time, or 0 when it is not known.</param>
    public static string Ended(bool failed, double milliseconds) => (failed ? "failed" : "done") + (milliseconds < 1 ? string.Empty
        : milliseconds < 1000 ? $" · {milliseconds.ToString("0", CultureInfo.InvariantCulture)} ms"
        : $" · {(milliseconds / 1000).ToString("0.0", CultureInfo.InvariantCulture)} s");

    /// <summary>The name of a step without the word that it runs: a tool, or the command without the shell around it.</summary>
    /// <param name="line">The line.</param>
    public static string Name(AssistantLine line)
    {
        const string Runs = "running: ", Running = ": running", Command = " -Command ";
        string text = line.Text;
        if (line.Kind != "command") return text.EndsWith(Running, StringComparison.Ordinal) ? text[..^Running.Length] : text;
        if (text.StartsWith(Runs, StringComparison.Ordinal)) text = text[Runs.Length..];
        int at = text.IndexOf(Command, StringComparison.Ordinal);
        string inner = at < 0 ? text : text[(at + Command.Length)..].Trim();
        return inner is ['"', .., '"'] or ['\'', .., '\''] ? inner[1..^1] : inner;
    }

    /// <summary>What a model said it was thinking, from an item of Codex: its summary in one text, or empty.</summary>
    /// <param name="summary">The list of parts.</param>
    public static string Thought(JsonNode? summary) => Clean(string.Join("\n\n", (summary as JsonArray ?? [])
        .Select(p => p is JsonObject part ? part["text"]?.ToString() : p?.ToString()).Where(t => !string.IsNullOrWhiteSpace(t))));

    /// <summary>A text without secrets and not longer than what is kept.</summary>
    /// <param name="text">The text.</param>
    public static string Clean(string text)
    {
        string safe = SecretText.Redact(text.Length > MostRead ? text[..MostRead] : text).Trim();
        const string More = "\n…";
        return safe.Length > AssistantSessionStore.MaxText ? safe[..(AssistantSessionStore.MaxText - More.Length)] + More : safe;
    }
}
