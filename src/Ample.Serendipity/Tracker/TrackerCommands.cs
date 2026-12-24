using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What a command is about: the grid and the things chosen in the side panels.</summary>
/// <param name="Grid">The grid.</param>
/// <param name="Sample">The chosen sample, from 1.</param>
/// <param name="Slot">The chosen plugin slot, from 1.</param>
/// <param name="Tuning">The chosen tuning, from 1.</param>
/// <param name="WholeRows">Whether a row command takes every channel.</param>
public sealed record TrackerCommandContext(TrackerGridModel Grid, int Sample = 1, int Slot = 1, int Tuning = 1, bool WholeRows = false);

/// <summary>Turns what a person fills in into one command for the text. A value that a field does not take is refused with a reason. The twin of
/// <c>web/lib/tracker-host/commands.mjs</c>.</summary>
public static class TrackerCommands
{
    /// <summary>Makes a command from a menu entry.</summary>
    /// <param name="op">The operation.</param>
    /// <param name="context">The grid and what is chosen.</param>
    /// <param name="values">The texts of the boxes by field; one that is not there has its start value.</param>
    /// <param name="problem">Why it is refused, or null.</param>
    /// <param name="before">What the boxes began with: an optional box that a person emptied takes the text away, one that was empty leaves it as it is.</param>
    /// <returns>The command, or null.</returns>
    public static TrackerEditCommand? Make(
        string op, TrackerCommandContext context, IReadOnlyDictionary<string, string> values, out string? problem, IReadOnlyDictionary<string, string>? before = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(values);
        TrackerCommandInfo? info = TrackerCommandTable.Find(op);
        problem = info is null ? $"There is no command {op}." : null;
        if (info is null) return null;
        JsonObject json = new() { ["op"] = op };
        foreach (TrackerField field in info.Fields)
        {
            if (field.Kind == "context")
            {
                json[field.Name] = FromContext(field.Name, context);
                continue;
            }

            JsonNode? value = Read(field, values.TryGetValue(field.Name, out string? text) ? text : field.Default, out problem);
            if (problem is not null) return null;
            if (value is null && !string.IsNullOrWhiteSpace(before?.GetValueOrDefault(field.Name))) value = Cleared(field);
            if (value is not null) json[field.Name] = value;
        }

        return Parsed(json, out problem);
    }

    // what an empty box takes away when it was filled: a number cannot be taken away, so there it leaves the value as it is
    private static JsonNode? Cleared(TrackerField field) => field.Type switch
    {
        "text" or "lines" or "color" => JsonValue.Create(""),
        "ints" or "numbers" => new JsonArray(),
        _ => null,
    };

    /// <summary>Makes the command that changes one value of a side panel.</summary>
    /// <param name="module">The module, for the values that are written together.</param>
    /// <param name="place">The kind of thing.</param>
    /// <param name="number">Its number.</param>
    /// <param name="name">The value.</param>
    /// <param name="text">What was typed.</param>
    /// <param name="problem">Why it is refused, or null.</param>
    /// <returns>The command, or null.</returns>
    public static TrackerEditCommand? SetValue(TrackerModule module, string place, int number, string name, string text, out string? problem)
    {
        TrackerPanelInfo panel = TrackerCommandTable.Panel(place);
        TrackerField field = panel.Fields.First(f => f.Name == name);
        JsonNode? value = Read(field, text, out problem);
        if (problem is not null) return null;
        JsonObject json = new() { ["op"] = panel.Op };
        if (panel.Key.Length > 0) json[panel.Key] = number;
        if (!panel.ByWord)
        {
            json[name] = value ?? JsonValue.Create("");
            return Parsed(json, out problem);
        }

        string word = value is null || text.Trim() == "unchanged" ? "" : field.Type switch
        {
            "bool" => text.Trim() == "true" ? "on" : "off",
            "choice" or "note" => text.Trim(),
            _ => value.ToString(),
        };
        if (name.StartsWith("vibrato-", StringComparison.Ordinal))
        {
            // the four numbers of a vibrato are one statement of the text
            Dictionary<string, string> now = new(TrackerPanelValues.Of(module, place, number), StringComparer.Ordinal) { [name] = word };
            word = $"speed {now["vibrato-speed"]} depth {now["vibrato-depth"]} sweep {now["vibrato-sweep"]} wave {now["vibrato-wave"]}";
            name = "vibrato";
        }

        json[panel.Key.Length > 0 ? "field" : "key"] = name;
        json["value"] = word;
        return Parsed(json, out problem);
    }

    /// <summary>Reads what stands in a box.</summary>
    /// <param name="field">The field.</param>
    /// <param name="text">The text of the box.</param>
    /// <param name="problem">Why it is no value of the field, or null.</param>
    /// <returns>The value as JSON; null when an optional field is empty.</returns>
    public static JsonNode? Read(TrackerField field, string text, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(field);
        text ??= "";
        string trimmed = text.Trim();
        problem = null;
        if (field.Optional && trimmed.Length == 0) return null;
        switch (field.Type)
        {
            case "int":
                if (long.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole) && InRange(field, whole)) return JsonValue.Create((int)whole);
                problem = $"{field.Title}: a whole number from {Shown(field.Min)} to {Shown(field.Max)}.";
                return null;
            case "number":
                if (Number(trimmed) is { } number && InRange(field, number)) return JsonValue.Create(number);
                problem = $"{field.Title}: a number from {Shown(field.Min)} to {Shown(field.Max)}.";
                return null;
            case "ints" or "numbers":
                JsonArray list = [];
                foreach (string part in trimmed.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
                {
                    double? one = Number(part);
                    if (one is not { } n || !InRange(field, n) || (field.Type == "ints" && n != Math.Floor(n)))
                    {
                        problem = $"{field.Title}: \"{part}\" is no {(field.Type == "ints" ? "whole number" : "number")} from {Shown(field.Min)} to {Shown(field.Max)}.";
                        return null;
                    }

                    list.Add(field.Type == "ints" ? JsonValue.Create((int)n) : JsonValue.Create(n));
                }

                return list;
            case "choice":
                if (Array.IndexOf(field.Words, trimmed) >= 0) return JsonValue.Create(trimmed);
                problem = $"{field.Title}: {string.Join(", ", field.Words)}.";
                return null;
            case "bool":
                if (trimmed is "true" or "false") return JsonValue.Create(trimmed == "true");
                problem = $"{field.Title}: on or off.";
                return null;
            case "note":
                if (CellCodec.NoteOf(trimmed) is >= 1 and <= 120) return JsonValue.Create(trimmed.ToUpperInvariant());
                problem = $"{field.Title}: a note from C-0 to B-9, such as C-5 or F#4.";
                return null;
            case "color":
                if (trimmed.Length == 0 || (trimmed.Length == 7 && trimmed[0] == '#' && trimmed.Skip(1).All(char.IsAsciiHexDigit))) return JsonValue.Create(trimmed.ToUpperInvariant());
                problem = $"{field.Title}: # and six hex digits, such as #3A8FD0.";
                return null;
            case "path":
                if (trimmed.Length > 0) return JsonValue.Create(trimmed);
                problem = $"{field.Title}: choose a file.";
                return null;
            default:
                if (field.Max is not { } longest || text.Length <= longest) return JsonValue.Create(field.Type == "lines" ? text : trimmed);
                problem = $"{field.Title}: at most {Shown(longest)} characters.";
                return null;
        }
    }

    /// <summary>The question before rows are taken away that hold something.</summary>
    /// <param name="module">The module.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="rows">Its new length.</param>
    /// <param name="where">Where rows go: end or start.</param>
    /// <returns>The question, or null when nothing is lost.</returns>
    public static string? ResizeQuestion(TrackerModule module, int pattern, int rows, string where = "end")
    {
        ArgumentNullException.ThrowIfNull(module);
        if (pattern < 0 || pattern >= module.Patterns.Length) return null;
        TrackerPattern p = module.Patterns[pattern];
        int gone = p.Rows - rows, lost = 0;
        if (gone <= 0) return null;
        int from = where == "start" ? 0 : rows;
        for (int i = from * p.Channels; i < (from + gone) * p.Channels; i++)
        {
            if (!p.Cells[i].IsEmpty) lost++;
        }

        return lost == 0 ? null : $"{(lost == 1 ? "1 cell" : TrackerCells.Number(lost) + " cells")} in the {TrackerCells.Number(gone)} rows that go away will be lost. Change the length?";
    }

    /// <summary>What nothing in the song uses, for the window of "Clean up".</summary>
    /// <param name="module">The module.</param>
    /// <returns>Patterns from 0, samples and instruments from 1, and how many orders stand behind the last end mark of a sequence.</returns>
    public static TrackerUnused Unused(TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        HashSet<int> patterns = [], instruments = [], samples = [];
        int after = 0;
        foreach (TrackerSequence sequence in module.Sequences)
        {
            int end = sequence.Orders.IndexOf(TrackerSequence.End);
            if (end >= 0) after += sequence.Orders.Length - end - 1;
            foreach (ushort order in end < 0 ? sequence.Orders : sequence.Orders[..end]) patterns.Add(order);
        }

        for (int i = 0; i < module.Patterns.Length; i++)
        {
            if (!patterns.Contains(i)) continue;
            foreach (TrackerCell cell in module.Patterns[i].Cells)
            {
                if (cell.Instrument != 0 && !TrackerNote.IsParameter(cell.Note)) instruments.Add(cell.Instrument);
            }
        }

        bool own = module.Instruments.Length > 0;
        foreach (int i in instruments)
        {
            if (!own) samples.Add(i);
            else if (i <= module.Instruments.Length) samples.UnionWith(module.Instruments[i - 1].Map.Select(key => (int)key.Sample));
        }

        return new TrackerUnused(
            [.. Enumerable.Range(0, module.Patterns.Length).Where(i => module.Patterns[i].Exists && !patterns.Contains(i))],
            [.. Enumerable.Range(1, module.Samples.Length).Where(i => !IsEmpty(module.Samples[i - 1]) && !samples.Contains(i))],
            own ? [.. Enumerable.Range(1, module.Instruments.Length).Where(i => !IsEmpty(module.Instruments[i - 1]) && !instruments.Contains(i))] : [], after);
    }

    /// <summary>The selection as a command writes it.</summary>
    /// <param name="s">The selection.</param>
    /// <returns>An object with the columns as words.</returns>
    public static JsonObject SelectionJson(TrackerSelection s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new JsonObject
        {
            ["pattern"] = s.Pattern,
            ["row1"] = s.Row1,
            ["channel1"] = s.Channel1,
            ["column1"] = Word(s.Column1),
            ["row2"] = s.Row2,
            ["channel2"] = s.Channel2,
            ["column2"] = Word(s.Column2),
        };
    }

    private static bool IsEmpty(TrackerSample s) => s.IsSilent && s.Name.Length == 0;

    private static bool IsEmpty(TrackerInstrument i) => i.Map.Length == 0 && i.Name.Length == 0;

    private static string Word(TrackerColumn column) => column.ToString().ToLowerInvariant();

    private static JsonNode FromContext(string name, TrackerCommandContext c) => name switch
    {
        "sel" => SelectionJson(c.Grid.Range()),
        "pattern" => c.Grid.Pattern,
        "row" => c.Grid.Row,
        "channel" => c.Grid.Channel,
        "order" => c.Grid.Order,
        "sequence" => c.Grid.Sequence,
        "instrument" => c.Grid.Instrument,
        "sample" => c.Sample,
        "slot" => c.Slot,
        "tuning" => c.Tuning,
        _ => c.WholeRows ? new JsonArray() : Channels(c.Grid.Range()),
    };

    private static JsonArray Channels(TrackerSelection s)
    {
        JsonArray list = [];
        for (int i = s.Channel1; i <= s.Channel2; i++) list.Add(JsonValue.Create(i));
        return list;
    }

    private static TrackerEditCommand? Parsed(JsonObject json, out string? problem)
    {
        try
        {
            problem = null;
            return TrackerEditCommand.FromJson(json.ToJsonString());
        }
        catch (JsonException wrong)
        {
            problem = wrong.Message;
            return null;
        }
    }

    private static bool InRange(TrackerField field, double n) => !double.IsNaN(n) && n >= (field.Min ?? int.MinValue) && n <= (field.Max ?? int.MaxValue);

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) ? n : null;

    private static string Shown(double? n) => (n ?? 0).ToString("0.####", CultureInfo.InvariantCulture);
}

/// <summary>What a song does not use.</summary>
/// <param name="Patterns">Patterns that no order names, from 0.</param>
/// <param name="Samples">Samples that no used instrument plays, from 1.</param>
/// <param name="Instruments">Instruments that no used cell names, from 1.</param>
/// <param name="Orders">Orders behind an end mark.</param>
public sealed record TrackerUnused(ImmutableArray<int> Patterns, ImmutableArray<int> Samples, ImmutableArray<int> Instruments, int Orders);
