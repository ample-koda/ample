using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Serendipity;

/// <summary>Reading the settings file: a value that does not read costs that value only, and what was in a damaged file is kept beside it.</summary>
public sealed partial class StudioSettings
{
    private const int ReadTries = 5, MaxBadValues = 200, MaxKept = 20;

    /// <summary>Gets what was wrong with the file, for the person; null when it was read as it is.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Problem { get; private set; }

    // the file holds settings that were not read and that no copy keeps: a save would lose them
    private bool keepFile;

    /// <summary>
    /// Reads the settings. Never throws. A missing file gives the defaults. A value of a wrong type falls back to its default and the rest is kept; a file that is no JSON at
    /// all gives the defaults. In both cases the file as it was is kept as <c>.bad</c> (<c>.bad2</c> and so on for the next one). A file that another program holds gives the
    /// defaults, and <see cref="Save"/> then leaves it alone.
    /// </summary>
    /// <param name="path">The settings file.</param>
    /// <returns>The settings.</returns>
    public static StudioSettings Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path))
        {
            StudioSettings first = new() { FirstStart = true };
            first.Documents.ReopenLast = false;   // a new person chooses a project; a file without the value stays as it always was
            first.Seen(path, string.Empty);
            return first;
        }

        if (TextOf(path) is not { } text)
        {
            return new StudioSettings
            {
                keepFile = true,
                Problem = "The settings could not be read: another program uses the file. Changes are not kept until the Studio starts again.",
            };
        }

        List<string> bad = [];
        StudioSettings read = Parsed(text, bad) ?? new StudioSettings();
        read.Clean();
        read.later = LaterOf(text);
        read.Seen(path, text);
        if (bad.Count == 0) return read;
        string? kept = KeepBad(path, text);
        read.keepFile = kept is null;
        string what = bad[0].Length == 0 ? "The settings file is damaged: the usual settings are used."
            : bad.Count == 1 ? $"The setting {bad[0]} could not be read and has its usual value."
            : $"{bad.Count} settings could not be read and have their usual value: {string.Join(", ", bad.Take(3))}{(bad.Count > 3 ? "…" : string.Empty)}.";
        read.Problem = kept is null ? what + " No copy of the file could be made: changes are not kept." : $"{what} The old file is kept as {Path.GetFileName(kept)}.";
        return read;
    }

    // the text of the file, or null when it cannot be read; another program may hold it for a moment
    private static string? TextOf(string path)
    {
        for (int i = 1; ; i++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (i == ReadTries) return null;
                Thread.Sleep(40);
            }
        }
    }

    // takes a value that does not read out of the text and tries again; an empty name in the list: nothing could be used
    private static StudioSettings? Parsed(string text, List<string> bad)
    {
        try
        {
            JsonObject? root = null;
            while (bad.Count <= MaxBadValues)
            {
                try
                {
                    StudioSettings? read = root is null ? JsonSerializer.Deserialize<StudioSettings>(text, Json) : root.Deserialize<StudioSettings>(Json);
                    if (read is not null) return read;
                    break;
                }
                catch (JsonException ex)
                {
                    root ??= JsonNode.Parse(text, new JsonNodeOptions { PropertyNameCaseInsensitive = true }) as JsonObject;
                    if (root is null || TakeOut(root, ex.Path) is not { } name) break;
                    bad.Add(name);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            // no JSON at all, or a name that is there twice
        }

        bad.Clear();
        bad.Add(string.Empty);
        return null;
    }

    // removes the value at a path such as $.Editor.FontSize or $.LlamaPlaces['a b'][0]; gives its name, or null when it is not there
    private static string? TakeOut(JsonObject root, string? path)
    {
        List<string> steps = Steps(path);
        if (steps.Count == 0) return null;
        JsonNode? at = root;
        foreach (string step in steps.Take(steps.Count - 1)) at = Child(at, step);
        string last = steps[^1];
        bool gone = at switch
        {
            JsonObject o => o.Remove(last),
            JsonArray a when int.TryParse(last, out int i) && i >= 0 && i < a.Count => Remove(a, i),
            _ => false,
        };
        if (gone) return string.Join('.', steps);
        return root.Remove(steps[0]) ? steps[0] : null;   // the group it is in goes
    }

    private static bool Remove(JsonArray list, int index)
    {
        list.RemoveAt(index);
        return true;
    }

    private static JsonNode? Child(JsonNode? of, string step) => of switch
    {
        JsonObject o => o[step],
        JsonArray a when int.TryParse(step, out int i) && i >= 0 && i < a.Count => a[i],
        _ => null,
    };

    private static List<string> Steps(string? path)
    {
        List<string> steps = [];
        int at = path?.StartsWith('$') == true ? 1 : 0;
        while (path is not null && at < path.Length)
        {
            bool quoted = path.AsSpan(at).StartsWith("['", StringComparison.Ordinal), index = !quoted && path[at] == '[';
            int from = at + (quoted ? 2 : path[at] is '.' or '[' ? 1 : 0);
            int to = quoted ? path.IndexOf("']", from, StringComparison.Ordinal) : index ? path.IndexOf(']', from) : path.IndexOfAny(['.', '['], from);
            if (to < 0) to = path.Length;
            steps.Add(path[from..to]);
            at = to + (quoted ? 2 : index ? 1 : 0);
        }

        return steps;
    }

    // keeps the text of a damaged file beside it, once, and never over the one of an earlier time; null when that did not work
    private static string? KeepBad(string path, string text)
    {
        try
        {
            for (int i = 1; i <= MaxKept; i++)
            {
                string to = path + ".bad" + (i == 1 ? string.Empty : i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (File.Exists(to))
                {
                    if (File.ReadAllText(to) == text) return to;
                    if (i < MaxKept) continue;
                }

                SafeFile.Replace(to, text);
                return to;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // said in Problem
        }

        return null;
    }
}
