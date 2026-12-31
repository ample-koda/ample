using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>The unit and range a value takes, as a template lists it for a parameter or a section option.</summary>
/// <param name="Unit">The unit (<c>ms</c>, <c>dB</c>, <c>%</c>), or null.</param>
/// <param name="Units">The units when it takes more than one kind (<c>"units"</c>, the first is what a plain number means), or null.</param>
/// <param name="Min">The lowest value, or null.</param>
/// <param name="Max">The highest value, or null.</param>
public sealed record ValueUnit(string? Unit, IReadOnlyList<string>? Units, double? Min, double? Max)
{
    /// <summary>The unit and range of a template parameter.</summary>
    /// <param name="p">The parameter.</param>
    /// <returns>The unit.</returns>
    public static ValueUnit Of(TemplateParameterSpec p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Unit, p.Units, p.Min, p.Max);
    }

    /// <summary>The unit and range of a section option.</summary>
    /// <param name="o">The option.</param>
    /// <returns>The unit.</returns>
    public static ValueUnit Of(SectionOption o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return new(o.Unit, o.Units, o.Min, o.Max);
    }
}

/// <summary>What the hover of a value knows about the place: the block, the song's clock, the instrument and the kit.</summary>
/// <param name="BlockType">The type of the block the line is in, or null.</param>
/// <param name="UnitOf">The unit and range of a parameter or section option by name, or null when it is not known.</param>
/// <param name="Version">The AMPLE version the block is read in (drum grids read a digit after x differently in ample 1).</param>
public sealed record ValueContext(string? BlockType, Func<string, ValueUnit?>? UnitOf, int Version = AmpleVersions.Current)
{
    /// <summary>Gets the name of the block, or null.</summary>
    public string? BlockName { get; init; }

    /// <summary>Gets the tempo of the song in bpm, or null.</summary>
    public double? Tempo { get; init; }

    /// <summary>Gets the beats of a bar.</summary>
    public double BeatsPerBar { get; init; } = 4;

    /// <summary>Gets the steps of a bar of a drum grid.</summary>
    public int StepsPerBar { get; init; } = 16;

    /// <summary>Gets the instrument that plays the block's notes (name and type), or null when none does (<see cref="ValueHover.InstrumentOf"/>).</summary>
    public (string Name, string Type)? Instrument { get; init; }

    /// <summary>Gets the kit of a drums block as written, or null.</summary>
    public string? Kit { get; init; }

    /// <summary>Gets the pattern the drums block plays (its voice lines evaluated, <see cref="DrumHelpers.Effective"/>), or null.</summary>
    public string? Pattern { get; init; }
}

/// <summary>One row of the details of a value: a label and its value.</summary>
/// <param name="Label">The label (Velocity, Start).</param>
/// <param name="Value">The value.</param>
public sealed record ValueRow(string Label, string Value);

/// <summary>What the Play button of a hover plays.</summary>
/// <param name="Kind"><c>note</c>, <c>lane</c> or <c>pattern</c>.</param>
/// <param name="Pitch">The pitch of a note.</param>
/// <param name="Velocity">The velocity of a note.</param>
/// <param name="Beats">The length of a note in beats, or of the lanes (one bar at least).</param>
/// <param name="Lanes">The lanes of a drum pattern to play (voice:grid@options, separated by spaces), empty for a note.</param>
public sealed record ValuePlay(string Kind, int Pitch, int Velocity, double Beats, string Lanes);

/// <summary>The hover of a value: the one-line text, and the title, rows and play target of the details.</summary>
/// <param name="Text">The one-line text (markdown: the value in code, a colon and what it means).</param>
/// <param name="Title">The title of the details.</param>
/// <param name="Rows">The rows of the details.</param>
/// <param name="Play">What Play plays, or null.</param>
public sealed record ValueDetail(string Text, string Title, IReadOnlyList<ValueRow> Rows, ValuePlay? Play);

/// <summary>A block type as a tooltip card: what <see cref="Queries.BlockCardAt"/> gives the editors next to the text of the hover.</summary>
/// <param name="Id">The type, as a song writes it.</param>
/// <param name="Title">The title.</param>
/// <param name="Version">The version of the type.</param>
/// <param name="Category">The category of the palette (Instruments, Effects, ...).</param>
/// <param name="Description">The description of the template.</param>
/// <param name="Inputs">The inputs: name as a song writes it, and type.</param>
/// <param name="Outputs">The outputs: name and type.</param>
/// <param name="Parameters">The parameters with their defaults: name and default.</param>
/// <param name="Set">The parameters the block writes itself: name and the value it writes (the last line of a name wins).</param>
public sealed record BlockCard(string Id, string Title, string Version, string Category, string Description, IReadOnlyList<string[]> Inputs,
    IReadOnlyList<string[]> Outputs, IReadOnlyList<string[]> Parameters, IReadOnlyList<string[]> Set);

/// <summary>
/// What a value means, for the hover of the editors (LSP, Studio, the web editor and Remix through the language server): a note of a notes line, a lane of a drum
/// pattern (also by its voice name or the word <c>pattern</c>), a point of <c>auto(...)</c>, a number given to a note operator and a plain number on a parameter.
/// Every part is read by the reader the build uses (<see cref="NotePipeline.ReadEntry"/>, <see cref="DrumGrid.ParseLenient"/>, <see cref="AutoPoints.TrySplit"/>,
/// <see cref="AutomationShapeHelp.Split"/>, the note catalogue). JavaScript twin: <c>web/lib/value-hover.mjs</c>; the shared table
/// <c>spec-tests/value-hover/cases.json</c> runs both.
/// </summary>
public static partial class ValueHover
{
    private static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    /// <summary>The hover text of the value at a place in a line, or null.</summary>
    /// <param name="raw">The line.</param>
    /// <param name="index">The 0-based index of the character under the pointer.</param>
    /// <param name="blockType">The type of the block the line is in, or null.</param>
    /// <param name="unitOf">The unit and range of a parameter or section option by name, or null when it is not known.</param>
    /// <param name="version">The AMPLE version the block is read in (drum grids read a digit after x differently in ample 1).</param>
    /// <returns>The text (markdown: the value in code, a colon and what it means), or null.</returns>
    public static string? At(string raw, int index, string? blockType, Func<string, ValueUnit?>? unitOf, int version = AmpleVersions.Current) =>
        Details(raw, index, new ValueContext(blockType, unitOf, version))?.Text;

    /// <summary>The hover of the value at a place in a line: the one-line text and the details, or null.</summary>
    /// <param name="raw">The line.</param>
    /// <param name="index">The 0-based index of the character under the pointer.</param>
    /// <param name="context">The block and the song at the place.</param>
    /// <returns>The hover, or null.</returns>
    public static ValueDetail? Details(string raw, int index, ValueContext context)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(context);
        if (index < 0 || index > raw.Length) return null;
        int comment = CommentStart(raw);
        if (comment >= 0 && index >= comment) return null;
        return Note(raw, index, context) ?? Pattern(raw, index, context) ?? DrumLane(raw, index, context) ?? VoiceLine(raw, index, context)
            ?? AutoPoint(raw, index, context.UnitOf) ?? Number(raw, index, context.UnitOf);
    }

    /// <summary>A number with its unit as the hover writes it: <c>5 bars</c>, <c>1 bar</c>, <c>12 semitones</c>, <c>100 %</c>.</summary>
    /// <param name="number">The number as written.</param>
    /// <param name="unit">The unit (st is written as semitones), or empty.</param>
    /// <returns>The text.</returns>
    public static string Quantity(string number, string? unit)
    {
        ArgumentNullException.ThrowIfNull(number);
        string word = UnitWord(unit);
        if (word.Length == 0) return number;
        bool one = number.TrimStart('+') == "1";
        return number + " " + (one && word is "bars" or "beats" or "semitones" ? word[..^1] : word);
    }

    /// <summary>
    /// The instrument that plays the notes of a block: the block itself when it is an instrument (category Instruments with an audio output), else the nearest one
    /// that reads it, directly or through note steps (category MIDI effects). The Studio plays a note through the same route (RollAudition.RouteOf).
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="block">The block.</param>
    /// <returns>The instrument's name and type, or null.</returns>
    public static (string Name, string Type)? InstrumentOf(AmpleDocument doc, SpecData spec, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(block);
        string? Category(string type) => spec.Templates.TryGetValue(type, out TemplateSpec? t) ? t.Category : null;
        bool Instrument(string type) => Category(type) == "Instruments" && spec.Templates[type].Outputs.Any(o => o.Type == "audio");
        if (Instrument(block.Type)) return (block.Name, block.Type);
        HashSet<string> seen = new(StringComparer.Ordinal) { block.Name };
        List<string> wave = [block.Name];
        while (wave.Count > 0)
        {
            List<string> next = [];
            foreach (string from in wave)
            {
                foreach (BlockNode reader in doc.Blocks.Where(b => b.Froms.Any(f => f.Block == from)))
                {
                    if (Instrument(reader.Type)) return (reader.Name, reader.Type);
                    if (Category(reader.Type) == "MIDI effects" && seen.Add(reader.Name)) next.Add(reader.Name);
                }
            }

            wave = next;
        }

        return null;
    }

    private static string UnitWord(string? unit) => unit switch { null or "" => string.Empty, "st" => "semitones", _ => unit };

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    // where a # comment starts (outside a string, not right after a letter or digit), or -1
    private static int CommentStart(string raw)
    {
        bool inString = false;
        for (int k = 0; k < raw.Length; k++)
        {
            if (Quotes.EscapeFrom4(raw, ref k, inString)) continue;
            if (raw[k] == '"') inString = !inString;
            else if (!inString && raw[k] == '#' && !(k > 0 && char.IsLetterOrDigit(raw[k - 1]))) return k;
        }

        return -1;
    }

    // the word around the index between the given separators; the character just before the index counts too (a pointer right after a short word)
    private static (string Word, int Start)? WordAround(string raw, int index, Func<char, bool> separator)
    {
        int at = index < raw.Length && !separator(raw[index]) ? index : index > 0 && !separator(raw[index - 1]) ? index - 1 : -1;
        if (at < 0) return null;
        int start = at, end = at;
        while (start > 0 && !separator(raw[start - 1])) start--;
        while (end < raw.Length && !separator(raw[end])) end++;
        return (raw[start..end], start);
    }

    private static ValueDetail? Note(string raw, int index, ValueContext c)
    {
        if (WordAround(raw, index, ch => char.IsWhiteSpace(ch) || ch is '"' or '{' or '}') is not ({ } word, int start)) return null;
        int marks = word.IndexOf(';', StringComparison.Ordinal);
        if (marks >= 0 && index - start > marks) return null;   // a mark (;pan=20) has a hover of its own
        if (NotePipeline.ReadEntry(word) is not { } e) return null;
        int pitch = int.Parse(e.Pitch, NumberStyles.None, CultureInfo.InvariantCulture);
        bool midi = pitch is >= 0 and <= 127;
        string name = midi ? $"{Names[pitch % 12]}{(pitch / 12) - 1} ({e.Pitch})" : e.Pitch;
        string beats = e.Length == "1" ? "1 beat" : e.Length + " beats";
        List<string> parts = [name, "vel " + e.Velocity, $"{beats} at bar {e.Bar}, beat {e.Beat}"];
        string length = beats;
        double count = double.TryParse(e.Length, NumberStyles.Float, CultureInfo.InvariantCulture, out double b) ? b : 1;
        if (c.Tempo is > 0 and { } tempo) length += $" · {Num(Math.Round(count * 60000 / tempo))} ms at {Num(tempo)} bpm";
        List<ValueRow> rows = [new("Velocity", e.Velocity + " of 127"), new("Start", $"bar {e.Bar}, beat {e.Beat}"), new("Length", length)];
        string[] tail = e.Tail.Split(':', StringSplitOptions.RemoveEmptyEntries);
        string[] fields = ["channel", "bank", "program", "tie"];
        for (int k = 0; k < tail.Length && k < fields.Length; k++)
        {
            parts.Add(fields[k] + " " + tail[k]);
            rows.Add(new(char.ToUpperInvariant(fields[k][0]) + fields[k][1..], tail[k]));
        }

        if (c.BlockName is { } block)
        {
            string on = c.Instrument is not ({ } iname, { } itype) ? $"{block} → tone (no instrument, fallback)" : iname == block ? $"{block} ({itype})" : $"{block} → {iname} ({itype})";
            rows.Add(new("Plays on", on));
        }

        string title = midi ? $"{Names[pitch % 12]}{(pitch / 12) - 1} · MIDI {e.Pitch}" : e.Pitch;
        int velocity = int.TryParse(e.Velocity, NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? Math.Clamp(v, 1, 127) : 100;
        ValuePlay? play = midi ? new ValuePlay("note", pitch, velocity, count, string.Empty) : null;
        return new ValueDetail($"`{(marks >= 0 ? word[..marks] : word)}`: {string.Join(" · ", parts)}", title, rows, play);
    }

    // the options after @ in a lane of a drum grid, as the kits read them (Renderers, SamplerRenderers, drum-kit-play.mjs): the short text and the row
    private static (string Text, ValueRow Row) LaneOption(string option)
    {
        if (option == "m") return ("muted", new("Muted", "yes"));
        string v = option.Length > 1 ? option[1..] : string.Empty;
        bool number = v.Length > 0 && Decibels.Hundredths(v, int.MinValue) != int.MinValue;
        double n = number ? Decibels.Hundredths(v, 0) / 100.0 : 0;
        return (option.Length > 0 ? option[0] : ' ') switch
        {
            'l' when number => ($"level {v} dB", new("Level", v + " dB")),
            'p' when number => ($"pan {v}", new("Pan", v + (n < 0 ? " (left)" : n > 0 ? " (right)" : " (centre)"))),
            's' when number => ($"swing {v} %", new("Swing", v + " %")),
            't' when number => ("tune " + Quantity(v, "st"), new("Tune", Quantity(v, "st"))),
            _ => ($"{option}: not an option (m, l, p, s, t)", new(option, "not an option (m, l, p, s, t)")),
        };
    }

    // one lane: voice, its hits and options; the short text, the rows and the number of steps
    private sealed record Lane(string Text, string Voice, string Hits, IReadOnlyList<(string Text, ValueRow Row)> Options, int Steps);

    private static Lane? ReadLane(string lane, ValueContext c)
    {
        int colon = lane.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0) return null;
        string rest = lane[(colon + 1)..];
        int at = rest.IndexOf('@', StringComparison.Ordinal);
        IReadOnlyList<DrumStep> steps = DrumGrid.ParseLenient(at >= 0 ? rest[..at] : rest, c.Version);
        List<string> hits = [];
        for (int k = 0; k < steps.Count; k++)
        {
            if (!steps[k].IsRest) hits.Add(Num(((double)k * c.BeatsPerBar / Math.Max(1, c.StepsPerBar)) + 1));
        }

        string text = hits.Count switch { 0 => "no hits", 1 => "beat " + hits[0], _ => "beats " + string.Join(", ", hits.Take(16)) + (hits.Count > 16 ? $" … ({hits.Count} hits)" : string.Empty) };
        List<(string, ValueRow)> options = at < 0 ? [] : [.. rest[(at + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(LaneOption)];
        return new Lane(lane, lane[..colon].ToLowerInvariant(), text, options, steps.Count);
    }

    private static string StepsText(int steps, ValueContext c) =>
        $"{steps} × 1/{c.StepsPerBar} · {Quantity(Num((double)steps / Math.Max(1, c.StepsPerBar)), "bars")}";

    private static double LanesBeats(int steps, ValueContext c) => Math.Max(c.BeatsPerBar, Math.Ceiling((double)steps / Math.Max(1, c.StepsPerBar)) * c.BeatsPerBar);

    private static string KitText(ValueContext c) => (c.Kit ?? "ample-circuit").Trim().Trim('"');

    private static ValueDetail LaneDetail(Lane lane, ValueContext c)
    {
        List<ValueRow> rows = [new("Hits", lane.Hits), .. lane.Options.Select(o => o.Row), new("Steps", StepsText(lane.Steps, c)), new("Sound", $"{KitText(c)} · {lane.Voice}")];
        string shortText = $"`{lane.Text}`: {string.Join(" · ", [lane.Voice, lane.Hits, .. lane.Options.Select(o => o.Text)])}";
        return new ValueDetail(shortText, lane.Voice, rows, new ValuePlay("lane", 60, 100, LanesBeats(lane.Steps, c), lane.Text));
    }

    private static bool IsDrums(ValueContext c) => c.BlockType is "drums" or "drum-voice";

    private static bool IsPatternLine(string raw) => raw.TrimStart().StartsWith("pattern ", StringComparison.Ordinal);

    private static ValueDetail? DrumLane(string raw, int index, ValueContext c)
    {
        if (!IsDrums(c) || !IsPatternLine(raw)) return null;
        if (WordAround(raw, index, ch => char.IsWhiteSpace(ch) || ch is '"' or '|' or ';') is not ({ } word, _)) return null;
        return ReadLane(word, c) is { } lane ? LaneDetail(lane, c) : null;
    }

    // the lanes of a pattern text: a named pattern is its grid
    private static List<Lane> Lanes(string pattern, ValueContext c)
    {
        string text = pattern.Trim().Trim('"').Trim();
        if (DrumHelpers.Named.TryGetValue(text, out string? named)) text = named;
        return [.. text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => ReadLane(w, c)).OfType<Lane>()];
    }

    // the word pattern: every lane, the length and the kit
    private static ValueDetail? Pattern(string raw, int index, ValueContext c)
    {
        if (!IsDrums(c) || !IsPatternLine(raw)) return null;
        int start = raw.Length - raw.TrimStart().Length;
        if (index < start || index > start + "pattern".Length) return null;
        string written = raw.TrimStart()["pattern".Length..];
        int comment = CommentStart(written);
        List<Lane> lanes = Lanes(c.Pattern ?? (comment >= 0 ? written[..comment] : written), c);
        if (lanes.Count == 0) return null;
        int steps = lanes.Max(l => l.Steps);
        List<ValueRow> rows = [.. lanes.Select(l => new ValueRow(l.Voice, string.Join(" · ", [l.Hits, .. l.Options.Select(o => o.Text)]))), new("Length", StepsText(steps, c)), new("Kit", KitText(c))];
        string voices = lanes.Count == 1 ? "1 voice" : $"{lanes.Count} voices";
        string lanesText = string.Join(' ', lanes.Select(l => l.Text));
        return new ValueDetail($"`pattern`: {voices} · {StepsText(steps, c)}", $"pattern · {voices}", rows, new ValuePlay("pattern", 60, 100, LanesBeats(steps, c), lanesText));
    }

    [GeneratedRegex(@"^\s*([A-Za-z][\w-]*)\s*=", RegexOptions.None, 1000)]
    private static partial Regex VoiceLineHead();

    // the voice name of a voice line (hat = grid("x.x.")): that lane of the pattern the block plays
    private static ValueDetail? VoiceLine(string raw, int index, ValueContext c)
    {
        if (!IsDrums(c) || c.Pattern is null || VoiceLineHead().Match(raw) is not { Success: true } m) return null;
        Group name = m.Groups[1];
        if (index < name.Index || index > name.Index + name.Length) return null;
        string voice = name.Value.ToLowerInvariant();
        return Lanes(c.Pattern, c).FirstOrDefault(l => l.Voice == voice) is { } lane ? LaneDetail(lane, c) : null;
    }

    [GeneratedRegex(@";([a-z]+)curve=$", RegexOptions.None, 1000)]
    private static partial Regex CurveMark();

    [GeneratedRegex(@"^([-+]?\d+(?:\.\d+)?)\s*([A-Za-z%]*)$", RegexOptions.None, 1000)]
    private static partial Regex NumberAndUnit();

    private static ValueDetail? AutoPoint(string raw, int index, Func<string, ValueUnit?>? unitOf)
    {
        int open = raw.LastIndexOf("auto(", Math.Min(index, raw.Length - 1), StringComparison.Ordinal);
        if (open < 0) return null;
        int close = raw.IndexOf(')', open);
        if (close < 0 || index > close || index < open + 5) return null;
        if (!AutoPoints.TrySplit(raw[open..(close + 1)], false, out List<(string Position, string Value)> points)) return null;
        int offset = open + 5, which = -1;
        for (int k = 0; k < points.Count; k++)
        {
            int length = points[k].Position.Length + 1 + points[k].Value.Length;
            if (index >= offset && index <= offset + length) { which = k; break; }
            offset += length + 1;
        }

        if (which < 0) return null;
        Match curve = CurveMark().Match(raw[..open]);
        string? valueUnit = curve.Success ? (curve.Groups[1].Value == "pitch" ? "cents" : "%") : FirstWordUnit(raw, unitOf);
        string Position(string p)
        {
            string t = p.Trim();
            if (t.EndsWith('s')) return t[..^1].Trim() + " s";
            return (curve.Success ? "beat " : "bar ") + t;
        }

        AutomationShapeHelp.Split(points[which].Value, out string value, out string shape);
        Match m = NumberAndUnit().Match(value);
        string? unit = m.Success ? (m.Groups[2].Value.Length > 0 ? m.Groups[2].Value : valueUnit) : null;
        string shown = m.Success ? Quantity(m.Groups[1].Value, unit) : value;
        bool last = which + 1 >= points.Count;
        string way = shape.Length > 0 && !last ? $", {shape} to {Position(points[which + 1].Position)}" : string.Empty;
        string where = curve.Success ? " from the note start" : string.Empty;
        string title = $"{Position(points[which].Position)}{where} → {shown}";
        List<ValueRow> rows = [new("Next", last ? "last point" : (shape.Length > 0 ? shape + " to " : "to ") + Position(points[which + 1].Position))];
        if (UnitWord(unit).Length > 0) rows.Add(new("Unit", UnitWord(unit)));
        return new ValueDetail($"`{(points[which].Position + ":" + points[which].Value).Trim()}`: {title}{way}", title, rows, null);
    }

    // the unit a plain number means: the declared one, the first of several, or the name of a parameter named after its unit (transpose semitones)
    private static string? DefaultUnit(string name, ValueUnit u) =>
        u.Unit ?? (u.Units is { Count: > 0 } units ? units[0] : null) ?? (name is "semitones" or "beats" or "bars" or "cents" ? name : null);

    private static string? FirstWordUnit(string raw, Func<string, ValueUnit?>? unitOf)
    {
        string first = raw.TrimStart().Split(' ', 2)[0];
        return unitOf?.Invoke(first) is { } u ? DefaultUnit(first, u) : null;
    }

    [GeneratedRegex(@"[A-Za-z_][\w-]*\s*$", RegexOptions.None, 1000)]
    private static partial Regex NameBefore();

    private static ValueDetail? Number(string raw, int index, Func<string, ValueUnit?>? unitOf)
    {
        static bool Part(char c) => char.IsLetterOrDigit(c) || c is '.' or '_';
        if (WordAround(raw, index, c => !Part(c)) is not ({ } word, int start)) return null;
        if (!char.IsDigit(word[0]) || !NumberAndUnit().IsMatch(word) || NumberAndUnit().Match(word).Groups[2].Value.Length > 0) return null;
        string number = start > 0 && raw[start - 1] is '-' or '+' ? raw[start - 1] + word : word;
        int begin = start - (number.Length - word.Length), end = start + word.Length;
        return CallArgument(raw, begin, end, number) ?? Parameter(raw, begin, number, unitOf);
    }

    // a number that is a whole argument of a note operator: transpose(12), echo(0.75beat, 3, transpose=12)
    private static ValueDetail? CallArgument(string raw, int begin, int end, string number)
    {
        if (Queries.CallAt(raw[..begin]) is not { } call || !NoteCatalog.Signatures.TryGetValue(call.Name, out NoteSignature? sig)) return null;
        string lead = raw[call.ArgStart..begin];
        if (call.Named is not null) lead = lead[(lead.IndexOf('=', StringComparison.Ordinal) + 1)..];
        if (lead.Trim().Length > 0 || !Regex.IsMatch(raw[end..], @"^\s*[,)]", RegexOptions.None, TimeSpan.FromSeconds(1))) return null;
        NoteParam? p = call.Named is { } named ? sig.Params.FirstOrDefault(x => x.Name == named) : call.Index < sig.Params.Count ? sig.Params[call.Index] : null;
        if (p is null) return null;
        NoteCatalog.Types.TryGetValue(p.Type, out NoteTypeInfo? type);
        string? bare = type?.Bare ?? type?.Of.Select(o => NoteCatalog.Types.TryGetValue(o, out NoteTypeInfo? t) ? t.Bare : null).FirstOrDefault(b => b is not null);
        long? min = p.Min ?? type?.Min, max = p.Max ?? type?.Max;
        string? range = min is not null && max is not null ? $"{min} to {max}" : min is not null ? $"at least {min}" : null;
        List<ValueRow> rows = range is null ? [] : [new("Range", range)];
        if (bare is not null)
        {
            rows.Add(new("Unit", UnitWord(bare)));
            return new ValueDetail($"`{number}`: {Quantity(number, bare)}", Quantity(number, bare), rows, null);
        }

        return new ValueDetail($"`{number}`: {p.Name}{(range is null ? string.Empty : " · " + range)}", $"{p.Name} {number}", rows, null);
    }

    // a plain number on a parameter or a section option: the unit it is read in and the range
    private static ValueDetail? Parameter(string raw, int begin, string number, Func<string, ValueUnit?>? unitOf)
    {
        if (unitOf is null) return null;
        Match before = NameBefore().Match(raw[..begin]);
        string first = raw.TrimStart().Split(' ', 2)[0];
        string? name = before.Success && unitOf(before.Value.Trim()) is not null ? before.Value.Trim() : unitOf(first) is not null ? first : null;
        if (name is null || unitOf(name) is not { } u) return null;
        string? unit = DefaultUnit(name, u);
        if (unit is null && u.Min is null) return null;
        string title = Quantity(number, unit), text = title;
        List<ValueRow> rows = [];
        if (u.Units is { Count: > 1 } units)
        {
            text += $" ({string.Join(" or ", units)})";
            rows.Add(new("Unit", string.Join(" or ", units.Select(UnitWord))));
        }
        else if (unit is not null)
        {
            rows.Add(new("Unit", UnitWord(unit)));
        }

        if (u is { Min: { } min, Max: { } max })
        {
            string range = string.Create(CultureInfo.InvariantCulture, $"{min} to {max}") + (unit is null ? string.Empty : " " + UnitWord(unit));
            text += " · " + range;
            rows.Insert(0, new("Range", range));
        }

        return new ValueDetail($"`{number}`: {text}", title, rows, null);
    }
}
