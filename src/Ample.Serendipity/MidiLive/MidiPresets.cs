using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>What a pad of a preset plays: a drum by its name, or a note for the General MIDI kit.</summary>
/// <param name="Note">The note the pad sends.</param>
/// <param name="Drum">The voice, or null.</param>
/// <param name="Pitch">The note of the drum when there is no voice.</param>
public sealed record PresetPad(int Note, string? Drum, int? Pitch);

/// <summary>The pads of a kit in a file.</summary>
/// <param name="Name">The name.</param>
/// <param name="Layout">The id of the layout it was made on.</param>
/// <param name="Pads">The pads.</param>
/// <param name="Skipped">How many entries of the file were not valid.</param>
public sealed record PadPreset(string Name, string Layout, IReadOnlyList<PresetPad> Pads, int Skipped = 0);

/// <summary>A mapping of a preset. The target is a parameter of a block, or a command.</summary>
/// <param name="Control">"channel:controller", or "n:channel:note".</param>
/// <param name="Block">The block, or null for a command.</param>
/// <param name="Name">The parameter, or null for a command.</param>
/// <param name="Command">The command, or null for a parameter.</param>
public sealed record PresetMapping(string Control, string? Block, string? Name, string? Command)
{
    /// <summary>Gets what the values mean.</summary>
    public KnobEncoding Encoding { get; init; } = KnobEncoding.Absolute;

    /// <summary>Gets what an absolute knob does that stands elsewhere.</summary>
    public KnobTakeover Takeover { get; init; } = KnobTakeover.Pickup;

    /// <summary>Gets the low end, 0 to 1.</summary>
    public double Min { get; init; }

    /// <summary>Gets the high end, 0 to 1.</summary>
    public double Max { get; init; } = 1;

    /// <summary>Gets whether it turns the other way.</summary>
    public bool Invert { get; init; }

    /// <summary>Gets whether a button works only while it is held.</summary>
    public bool Momentary { get; init; }

    /// <summary>Gets whether a controller is a button whose every press changes its parameter; a pad and an action do that by themselves.</summary>
    public bool Toggle { get; init; }

    /// <summary>Gets the knob of the chosen block it turns, 1 to 8, or null.</summary>
    public int? Chosen { get; init; }

    /// <summary>Gets the volume of the Studio it turns (<see cref="StudioLevel.Key"/>), or null.</summary>
    public string? Level { get; init; }
}

/// <summary>Mappings in a file.</summary>
/// <param name="Name">The name.</param>
/// <param name="Device">The device it was made for: a name to compare and to show, never a port to open.</param>
/// <param name="Mappings">The mappings.</param>
/// <param name="Skipped">How many entries of the file were not valid.</param>
public sealed record MappingPreset(string Name, string Device, IReadOnlyList<PresetMapping> Mappings, int Skipped = 0);

/// <summary>
/// The files of pads and mappings (the design contract of M25, section 9). A file is data from outside: every list and text has a limit, what is not valid is left out
/// and counted, and nothing in it opens a port, starts a program or names a file.
/// </summary>
public static partial class MidiPresets
{
    /// <summary>The most bytes of a file.</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>The most characters of a name.</summary>
    public const int MaxName = 80;

    /// <summary>The most mappings.</summary>
    public const int MaxMappings = 512;

    /// <summary>The most pads.</summary>
    public const int MaxPads = 128;

    private const string PadFormat = "ample-pads", MappingFormat = "ample-midi-mappings";
    private const int Version = 1;
    private const int MaxTarget = 200;

    private static readonly JsonSerializerOptions Written = new() { WriteIndented = true };

    /// <summary>Reads a file of pads.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The preset, or null with the reason.</returns>
    public static (PadPreset? Preset, string? Error) ReadPads(string text)
    {
        (PadPreset? pads, _, string? error) = Read(text);
        return (pads, pads is null ? Reason(error, "This is no pad preset of AMPLE.") : null);
    }

    /// <summary>Reads a file of mappings.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The preset, or null with the reason.</returns>
    public static (MappingPreset? Preset, string? Error) ReadMappings(string text)
    {
        (_, MappingPreset? mappings, string? error) = Read(text);
        return (mappings, mappings is null ? Reason(error, "This is no mapping preset of AMPLE.") : null);
    }

    /// <summary>Reads a preset of either kind. A control or a pad that is there twice counts once, the last.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The pads or the mappings, or an error: "too large", "no preset" or "newer version".</returns>
    internal static (PadPreset? Pads, MappingPreset? Mappings, string? Error) Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes) return (null, null, "too large");
        try
        {
            JsonObject? root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = 6 }) as JsonObject;
            string format = Word(root, "format");
            bool pads = format == PadFormat;
            if (root is null || (!pads && format != MappingFormat) || root[pads ? "pads" : "mappings"] is not JsonArray list) return (null, null, "no preset");
            if (Whole(root, "version") != Version) return (null, null, "newer version");
            if (pads)
            {
                IReadOnlyList<PresetPad> made = Kept(list, PadOf, pad => pad.Note, MaxPads);
                return (new PadPreset(Name(root, "name"), Name(root, "layout"), made, list.Count - made.Count), null, null);
            }

            IReadOnlyList<PresetMapping> mapped = Kept(list, MappingOf, mapping => mapping.Control, MaxMappings);
            return (null, new MappingPreset(Name(root, "name"), Name(root, "device"), mapped, list.Count - mapped.Count), null);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return (null, null, "no preset");   // no JSON, or a name that is in it twice
        }
    }

    /// <summary>Writes pads.</summary>
    /// <param name="preset">The pads.</param>
    /// <returns>The text of the file.</returns>
    public static string Write(PadPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        JsonArray pads = [];
        foreach (PresetPad pad in preset.Pads.Take(MaxPads))
        {
            JsonObject item = new() { ["note"] = pad.Note };
            if (pad.Drum is { } drum) item["drum"] = drum;
            else item["pitch"] = pad.Pitch;
            pads.Add((JsonNode)item);
        }

        JsonObject root = Root(PadFormat, preset.Name);
        (root["layout"], root["pads"]) = (Cut(preset.Layout), pads);
        return root.ToJsonString(Written);
    }

    /// <summary>Writes mappings; what is the default is left out.</summary>
    /// <param name="preset">The mappings.</param>
    /// <returns>The text of the file.</returns>
    public static string Write(MappingPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        JsonArray list = [];
        foreach (PresetMapping m in preset.Mappings.Take(MaxMappings))
        {
            JsonObject item = new() { ["control"] = m.Control };
            if (m.Command is { } command) item["command"] = command;
            else if (m.Chosen is { } knob) item["chosen"] = knob;
            else if (m.Level is { } level) item["level"] = level;
            else (item["block"], item["name"]) = (m.Block, m.Name);
            if (m.Encoding != KnobEncoding.Absolute) item["encoding"] = KnobEncodings.Word(m.Encoding);
            if (m.Takeover != KnobTakeover.Pickup) item["takeover"] = KnobEncodings.Word(m.Takeover);
            if (m.Min != 0) item["min"] = m.Min;
            if (m.Max != 1) item["max"] = m.Max;
            if (m.Invert) item["invert"] = true;
            if (m.Momentary || m.Toggle) item["press"] = m.Momentary ? "momentary" : "toggle";
            list.Add((JsonNode)item);
        }

        JsonObject root = Root(MappingFormat, preset.Name);
        (root["device"], root["mappings"]) = (Cut(preset.Device), list);
        return root.ToJsonString(Written);
    }

    /// <summary>The pads of a kit as they are chosen now.</summary>
    /// <param name="name">The name of the preset.</param>
    /// <param name="layout">The id of the layout.</param>
    /// <param name="kit">The block, or null for the General MIDI kit.</param>
    /// <param name="given">The pads that play another drum than their own note.</param>
    /// <param name="keys">The keys of a drum-voice block, or null when its voices are not known.</param>
    /// <returns>The preset.</returns>
    public static PadPreset OfKit(string name, string layout, BlockNode? kit, IReadOnlyDictionary<int, int> given, Ample.Audio.Live.DrumKeys? keys = null)
    {
        ArgumentNullException.ThrowIfNull(given);
        bool voices = KitPads.HasVoices(kit);
        PresetPad Of(int note, int drum) => voices ? new PresetPad(note, KitPads.NameOf(kit, drum, keys), null) : new PresetPad(note, null, drum);
        return new PadPreset(name, layout, [.. given.OrderBy(p => p.Key).Select(p => Of(p.Key, p.Value))]);
    }

    /// <summary>The pads of a preset on a kit: a drum is found by its name, so a preset fits another kit.</summary>
    /// <param name="preset">The preset.</param>
    /// <param name="kit">The block, or null for the General MIDI kit.</param>
    /// <param name="keys">The keys of a drum-voice block, or null when its voices are not known.</param>
    /// <returns>The drum of each pad, and how many pads the kit has no drum for.</returns>
    public static (IReadOnlyDictionary<int, int> Pads, int Missing) OnKit(PadPreset preset, BlockNode? kit, Ample.Audio.Live.DrumKeys? keys = null)
    {
        ArgumentNullException.ThrowIfNull(preset);
        IReadOnlyList<KitVoice> voices = KitPads.Of(kit, keys);
        Dictionary<int, int> pads = [];
        foreach (PresetPad pad in Fitting(preset.Pads, voices.Select(v => v.Name).ToHashSet(StringComparer.Ordinal)))
        {
            pads[pad.Note] = pad.Drum is { } drum ? voices.First(v => v.Name == drum).Pitch : pad.Pitch ?? pad.Note;
        }

        return (pads, preset.Pads.Count - pads.Count);
    }

    /// <summary>The pads a kit has a drum for: a voice it has, or a drum of General MIDI by its note.</summary>
    /// <param name="pads">The pads of a preset.</param>
    /// <param name="voices">The voices of the kit.</param>
    /// <returns>The pads that fit.</returns>
    internal static IEnumerable<PresetPad> Fitting(IReadOnlyList<PresetPad> pads, IReadOnlySet<string> voices) =>
        pads.Where(p => p.Drum is not { } drum || voices.Contains(drum));

    /// <summary>What is said after a file was read.</summary>
    /// <param name="used">How many entries are used.</param>
    /// <param name="skipped">How many were not valid.</param>
    /// <param name="what">What they are ("pads", "mappings").</param>
    /// <returns>The sentence.</returns>
    public static string Said(int used, int skipped, string what) =>
        skipped == 0 ? $"Loaded {used} {(used == 1 ? what.TrimEnd('s') : what)}." : $"Loaded {used} of {used + skipped} {what}; {skipped} {(skipped == 1 ? "was" : "were")} not valid.";

    private static JsonObject Root(string format, string name) => new() { ["format"] = format, ["version"] = Version, ["name"] = Cut(name) };

    private static string Reason(string? error, string wrong) => error switch
    {
        "too large" => "The preset is larger than 64 KB.",
        "newer version" => "This preset was made by a newer AMPLE.",
        _ => wrong,
    };

    private static IReadOnlyList<T> Kept<T, TKey>(JsonArray list, Func<JsonObject?, T?> make, Func<T, TKey> keyOf, int most)
        where T : class
        where TKey : notnull
    {
        List<T> kept = [];
        Dictionary<TKey, int> places = [];
        foreach (JsonNode? item in list)
        {
            if (make(item as JsonObject) is not { } made) continue;
            TKey key = keyOf(made);
            if (places.TryGetValue(key, out int at))
            {
                kept[at] = made;
            }
            else if (kept.Count < most)
            {
                places[key] = kept.Count;
                kept.Add(made);
            }
        }

        return kept;
    }

    private static PresetPad? PadOf(JsonObject? o)
    {
        try
        {
            string drum = Word(o, "drum");
            int? note = Whole(o, "note"), pitch = Whole(o, "pitch");
            if (note is not (>= 0 and <= 127)) return null;
            if (Voice().IsMatch(drum)) return new PresetPad(note.Value, drum, null);
            return pitch is >= 0 and <= 127 ? new PresetPad(note.Value, null, pitch) : null;
        }
        catch (ArgumentException)
        {
            return null;   // a name twice in one entry: it is read when it is asked for
        }
    }

    private static PresetMapping? MappingOf(JsonObject? o)
    {
        try
        {
            string control = Word(o, "control"), block = Word(o, "block"), name = Word(o, "name");
            if (o is null || !IsControl(control)) return null;
            string? command = LearnTarget.For(Word(o, "command"))?.Command;
            bool parameter = block.Length is > 0 and <= MaxTarget && name.Length is > 0 and <= MaxTarget;
            int? chosen = command is null && !parameter && Whole(o, "chosen") is { } number ? LearnTarget.OfChosen(number)?.Chosen : null;
            string? level = command is null && !parameter && chosen is null ? LearnTarget.OfLevel(Word(o, "level"))?.Level : null;
            if (command is null && !parameter && chosen is null && level is null) return null;
            // a field that is there and says nothing that is known makes the mapping invalid: it would do something else than the file meant
            KnobEncoding? encoding = o.ContainsKey("encoding") ? KnobEncodings.Read(Word(o, "encoding")) : KnobEncoding.Absolute;
            KnobTakeover? takeover = o.ContainsKey("takeover") ? KnobEncodings.ReadTakeover(Word(o, "takeover")) : KnobTakeover.Pickup;
            double? min = o.ContainsKey("min") ? Part(o, "min") : 0, max = o.ContainsKey("max") ? Part(o, "max") : 1;
            if (encoding is null || takeover is null || min is null || max is null || min >= max) return null;
            if (o.ContainsKey("press") && Word(o, "press") is not ("toggle" or "momentary")) return null;
            PresetMapping made = parameter && command is null ? new PresetMapping(control, block, name, null) : new PresetMapping(control, null, null, command) { Chosen = chosen, Level = level };
            return made with
            {
                Encoding = encoding.Value,
                Takeover = takeover.Value,
                Min = min.Value,
                Max = max.Value,
                Invert = o["invert"] is JsonValue v && v.TryGetValue(out bool on) && on,
                Momentary = Word(o, "press") == "momentary",
                Toggle = Word(o, "press") == "toggle" && command is null && !control.StartsWith("n:", StringComparison.Ordinal),
            };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool IsControl(string text)
    {
        string[] parts = text.Split(':');
        if (parts.Length == 3 && parts[0] == "n") parts = parts[1..];
        return parts.Length == 2 && Number(parts[0]) is >= 1 and <= 16 && Number(parts[1]) is >= 0 and <= 127 && parts.All(n => n.Length == 1 || n[0] != '0');
    }

    private static int? Number(string text) => text.Length <= 3 && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;

    private static string Word(JsonObject? of, string key) => of?[key] is JsonValue v && v.TryGetValue(out string? text) ? text : string.Empty;

    private static int? Whole(JsonObject? of, string key) => of?[key] is JsonValue v && v.TryGetValue(out int n) ? n : null;

    private static double? Part(JsonObject of, string key) => of[key] is JsonValue v && v.TryGetValue(out double n) && n is >= 0 and <= 1 ? n : null;

    private static string Name(JsonObject root, string key) => Cut(Word(root, key));

    // a name is shown in a line: no line breaks or other control characters
    private static string Cut(string text)
    {
        string plain = string.Concat(text.Where(c => !char.IsControl(c)));
        return plain.Length <= MaxName ? plain : plain[..MaxName];
    }

    // the name of a voice as a song writes it
    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,39}\z", RegexOptions.CultureInvariant, 200)]
    private static partial Regex Voice();
}
