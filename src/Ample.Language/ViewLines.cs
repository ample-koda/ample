using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A group of the view block: its id, its blocks, its other fields (title, x, y, expanded, ...) as JSON values and the names of its lines.</summary>
/// <param name="id">The id.</param>
public sealed class ViewGroup(string id)
{
    /// <summary>Gets or sets the id.</summary>
    public string Id { get; set; } = id;

    /// <summary>Gets the blocks in the group, in the order they are written.</summary>
    public List<string> Members { get; } = [];

    /// <summary>Gets the fields other than id, members and labels, in the order they were read (title, x, y, expanded, exposedIns, ...).</summary>
    public OrderedDictionary<string, JsonNode?> Fields { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the names of the lines of the group (<c>label "kick:0" "Beat"</c>), or null when it has none.</summary>
    public OrderedDictionary<string, JsonNode?>? Labels { get; set; }

    /// <summary>Gets the title, or null when the group has none (or one that is not text).</summary>
    public string? Title => Fields.TryGetValue("title", out JsonNode? t) && t is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    /// <summary>Gets a field that is a number, or null.</summary>
    /// <param name="key">The field.</param>
    /// <returns>The number.</returns>
    public double? Number(string key) => Fields.TryGetValue(key, out JsonNode? n) && n is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? ViewLines.ToDouble(v) : null;

    /// <summary>Gets whether a field is <c>true</c>.</summary>
    /// <param name="key">The field.</param>
    /// <returns>True when it is.</returns>
    public bool Flag(string key) => Fields.TryGetValue(key, out JsonNode? n) && n is JsonValue v && v.GetValueKind() == JsonValueKind.True;

    /// <summary>A copy that shares nothing with this group.</summary>
    /// <returns>The copy.</returns>
    public ViewGroup Clone()
    {
        ViewGroup copy = new(Id);
        copy.Members.AddRange(Members);
        foreach ((string key, JsonNode? value) in Fields) copy.Fields[key] = value?.DeepClone();
        if (Labels is not null)
        {
            copy.Labels = new(StringComparer.Ordinal);
            foreach ((string key, JsonNode? value) in Labels) copy.Labels[key] = value?.DeepClone();
        }

        return copy;
    }

    /// <summary>Reads a group from a JSON object as the web keeps it (<c>{ id, title, members, x, y, ... }</c>); null when it has no text id or no members list.</summary>
    /// <param name="group">The object.</param>
    /// <returns>The group.</returns>
    public static ViewGroup? FromJson(JsonObject? group)
    {
        if (group?["id"] is not JsonValue id || id.GetValueKind() != JsonValueKind.String || group["members"] is not JsonArray members) return null;
        ViewGroup made = new(id.GetValue<string>());
        made.Members.AddRange(members.Select(ViewLines.JsString));
        foreach ((string key, JsonNode? value) in ViewLines.JsOrder(group))
        {
            if (key is "id" or "members") continue;
            if (key == "labels")
            {
                if (value is JsonObject labels)
                {
                    made.Labels = new(StringComparer.Ordinal);
                    foreach ((string k, JsonNode? v) in ViewLines.JsOrder(labels)) made.Labels[k] = v?.DeepClone();
                }

                continue;
            }

            made.Fields[key] = value?.DeepClone();
        }

        return made;
    }

    /// <summary>The group as the web keeps it: <c>{ id, members, ...fields, labels }</c>.</summary>
    /// <returns>The object.</returns>
    public JsonObject ToJson()
    {
        JsonObject o = new() { ["id"] = Id, ["members"] = new JsonArray([.. Members.Select(m => (JsonNode?)JsonValue.Create(m))]) };
        foreach ((string key, JsonNode? value) in Fields) o[key] = value?.DeepClone();
        if (Labels is not null)
        {
            JsonObject labels = [];
            foreach ((string key, JsonNode? value) in Labels) labels[key] = value?.DeepClone();
            o["labels"] = labels;
        }

        return o;
    }
}

/// <summary>A section of the song in the view block: <c>section "Drop" at 33 for 32</c>.</summary>
/// <param name="Name">The name.</param>
/// <param name="At">The first bar.</param>
/// <param name="Length">The number of bars.</param>
public sealed record ViewSection(string Name, double At, double Length);

/// <summary>What the view block of a song holds (and the older comment lines): groups, sizes, pins, sections, line names, the order of the lines and the lines that are not understood.</summary>
public sealed class ViewData
{
    /// <summary>Gets or sets whether the song has a view (a block, or the older comment lines).</summary>
    public bool Found { get; set; }

    /// <summary>Gets the groups by id.</summary>
    public OrderedDictionary<string, ViewGroup> Groups { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the sizes of blocks by name.</summary>
    public OrderedDictionary<string, double> Sizes { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the pinned blocks.</summary>
    public List<string> Pins { get; } = [];

    /// <summary>Gets the sections.</summary>
    public List<ViewSection> Sections { get; } = [];

    /// <summary>Gets the names of the lines of blocks (the Playlist).</summary>
    public OrderedDictionary<string, string> LineNames { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the order of the lines (the Playlist).</summary>
    public List<string> Order { get; set; } = [];

    /// <summary>Gets the colours of the voices of drums blocks, by block and voice (<c>color beat kick lightcoral</c>).</summary>
    public OrderedDictionary<string, OrderedDictionary<string, string>> Colors { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the names of the free tracks of the Playlist, by number (<c>track 2 "Ideas"</c>).</summary>
    public OrderedDictionary<string, string> Tracks { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the clips and blocks that lie on a free track (<c>on 2 bass 5</c>).</summary>
    public List<ViewPlace> Places { get; } = [];

    /// <summary>Gets the markers: the names of bars on the ruler of the Playlist (<c>marker "Drop" at 33</c>).</summary>
    public List<SongMarker> Markers { get; } = [];

    /// <summary>Gets the lines of the block that are not understood (kept as they are).</summary>
    public List<string> Unread { get; } = [];

    /// <summary>Gets the groups in the order a write gives them.</summary>
    public IReadOnlyList<ViewGroup> GroupList => [.. ViewLines.JsOrder(Groups).Select(p => p.Value)];

    /// <summary>The view as web/lib/view-lines.mjs parseView gives it (the shared corpus spec-tests/view-lines compares the two).</summary>
    /// <returns>The object.</returns>
    public JsonObject ToJson()
    {
        JsonObject groups = [], sizes = [], lineNames = [];
        foreach ((string id, ViewGroup g) in ViewLines.JsOrder(Groups)) groups[id] = g.ToJson();
        foreach ((string block, double scale) in ViewLines.JsOrder(Sizes)) sizes[block] = scale;
        foreach ((string block, string name) in ViewLines.JsOrder(LineNames)) lineNames[block] = name;
        JsonObject view = new()
        {
            ["found"] = Found,
            ["groups"] = groups,
            ["sizes"] = sizes,
            ["pins"] = new JsonArray([.. Pins.Select(p => (JsonNode?)JsonValue.Create(p))]),
            ["sections"] = new JsonArray([.. Sections.Select(s => (JsonNode?)new JsonObject { ["name"] = s.Name, ["at"] = s.At, ["length"] = s.Length })]),
            ["lineNames"] = lineNames,
            ["order"] = new JsonArray([.. Order.Select(o => (JsonNode?)JsonValue.Create(o))]),
            ["unread"] = new JsonArray([.. Unread.Select(u => (JsonNode?)JsonValue.Create(u))]),
        };
        // only when there are any, as the web
        if (Colors.Count > 0)
        {
            JsonObject colors = [];
            foreach ((string block, OrderedDictionary<string, string> voices) in ViewLines.JsOrder(Colors))
            {
                JsonObject own = [];
                foreach ((string voice, string colour) in ViewLines.JsOrder(voices)) own[voice] = colour;
                colors[block] = own;
            }

            view["colors"] = colors;
        }

        if (Tracks.Count > 0)
        {
            JsonObject tracks = [];
            foreach ((string track, string name) in ViewLines.JsOrder(Tracks)) tracks[track] = name;
            view["tracks"] = tracks;
        }

        if (Places.Count > 0)
        {
            view["places"] = new JsonArray([.. Places.Select(p => (JsonNode?)(p.At is { } at
                ? new JsonObject { ["track"] = p.Track, ["block"] = p.Block, ["at"] = at }
                : new JsonObject { ["track"] = p.Track, ["block"] = p.Block }))]);
        }

        if (Markers.Count > 0) view["markers"] = new JsonArray([.. Markers.Select(m => (JsonNode?)new JsonObject { ["name"] = m.Name, ["at"] = m.At })]);

        return view;
    }
}

/// <summary>
/// The view block of a song read exactly as web/lib/view-lines.mjs does it (parseView, withoutViewText); every change of it is an edit of <see cref="ViewEdits"/>.
/// The shared corpus spec-tests/view-lines/cases.json is read by both (tests/Ample.Language.Tests/ViewLinesTests.cs and
/// web/lib/test/view-lines.test.mjs). Numbers, quoted texts, whitespace and the order of keys follow JavaScript (JSON.stringify, Number, String.prototype.trim).
/// Known difference: an <c>id</c>, <c>members</c> or <c>labels</c> line written as a field inside a group is skipped here.
/// </summary>
public static partial class ViewLines
{
    internal const string LegacyGroup = "# view group ";
    internal const string LegacySize = "# view size ";
    internal const string LegacyPin = "# view pin ";
    private const string JsSpace = "\u0009\u000a\u000b\u000c\u000d\u0020\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000\ufeff";

    private sealed class LineException : Exception
    {
    }

    /// <summary>Reads the view of a song text (the block, and the older comment lines).</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The view.</returns>
    public static ViewData Parse(string? text)
    {
        ViewData data = new();
        bool inView = false;
        ViewGroup? group = null;
        foreach (string line in (text ?? string.Empty).Split('\n'))
        {
            string row = JsTrim(line.EndsWith('\r') ? line[..^1] : line);
            if (!inView && row == "view {")
            {
                inView = true;
                continue;
            }

            if (inView)
            {
                try
                {
                    if (row == "}")
                    {
                        if (group is not null)
                        {
                            data.Groups[group.Id] = group;
                            data.Found = true;
                            group = null;
                        }
                        else
                        {
                            inView = false;
                            data.Found = true;
                        }
                    }
                    else if (row.Length == 0)
                    {
                        // blank
                    }
                    else if (row.StartsWith('#'))
                    {
                        if (group is null) data.Unread.Add(row);
                    }
                    else if (group is not null)
                    {
                        GroupLine(group, row);
                    }
                    else
                    {
                        TopLine(data, row, ref group);
                    }
                }
                catch (Exception ex) when (ex is LineException or JsonException or InvalidOperationException or ArgumentException or FormatException)
                {
                    // a line that was edited by hand
                }
            }
            else if (row.StartsWith(LegacyGroup, StringComparison.Ordinal))
            {
                try
                {
                    if (ParseJson(row[LegacyGroup.Length..]) is JsonObject o && ViewGroup.FromJson(o) is { } g)
                    {
                        data.Groups[g.Id] = g;
                        data.Found = true;
                    }
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException)
                {
                    // a line that was edited by hand
                }
            }
            else if (row.StartsWith(LegacyPin, StringComparison.Ordinal))
            {
                string name = JsTrim(row[LegacyPin.Length..]);
                if (name.Length > 0)
                {
                    data.Pins.Add(name);
                    data.Found = true;
                }
            }
            else if (row.StartsWith(LegacySize, StringComparison.Ordinal))
            {
                string rest = row[LegacySize.Length..];
                int cut = rest.LastIndexOf(' ');
                double scale = JsToNumber(rest[(cut + 1)..]);
                if (cut > 0 && double.IsFinite(scale) && scale > 0)
                {
                    data.Sizes[rest[..cut]] = scale;
                    data.Found = true;
                }
            }
        }

        return data;
    }

    private static void GroupLine(ViewGroup group, string row)
    {
        List<string> w = Words(row);
        string key = w[0];
        string rest = RestAfter(row, 1);
        if (key == "member")
        {
            group.Members.Add(Unword(w.Count > 1 ? w[1] : throw new LineException()));
        }
        else if (key == "label")
        {
            group.Labels ??= new(StringComparer.Ordinal);   // made before the rest is read, as `(group.labels ??= {})[...]` does
            List<string> label = Words(rest);
            string name = Unword(label.Count > 0 ? label[0] : throw new LineException());
            group.Labels[name] = ParseJson(RestAfter(rest, 1));
        }
        else if (Key().IsMatch(key) && key is not ("id" or "members" or "labels"))
        {
            group.Fields[key] = ParseJson(rest);
        }
    }

    private static void TopLine(ViewData data, string row, ref ViewGroup? group)
    {
        List<string> w = Words(row);
        string At(int i) => i < w.Count ? w[i] : string.Empty;
        if (At(0) == "group" && At(2) == "{")
        {
            group = new ViewGroup(Unword(w[1]));
        }
        else if (At(0) == "pin" && w.Count > 1)
        {
            data.Pins.Add(Unword(w[1]));
            data.Found = true;
        }
        else if (At(0) == "size" && w.Count == 3)
        {
            double scale = JsToNumber(w[2]);
            if (double.IsFinite(scale) && scale > 0)
            {
                data.Sizes[Unword(w[1])] = scale;
                data.Found = true;
            }
        }
        else if (At(0) == "section" && w.Count == 6 && w[2] == "at" && w[4] == "for" && IsInteger(JsToNumber(w[3])) && IsInteger(JsToNumber(w[5])))
        {
            data.Sections.Add(new ViewSection(Unword(w[1]), JsToNumber(w[3]), JsToNumber(w[5])));
            data.Found = true;
        }
        else if (At(0) == "marker" && w.Count == 4 && w[2] == "at" && SongMarkers.BarOf(w[3]) is { } bar)
        {
            data.Markers.Add(new SongMarker(Unword(w[1]), bar));
            data.Found = true;
        }
        else if (At(0) == "line" && w.Count == 3)
        {
            data.LineNames[Unword(w[1])] = Unword(w[2]);
            data.Found = true;
        }
        else if (At(0) == "order" && w.Count >= 2)
        {
            data.Order = [.. w.Skip(1).Select(Unword)];
            data.Found = true;
        }
        else if (At(0) == "color" && w.Count == 4)
        {
            string block = Unword(w[1]), voice = Unword(w[2]), colour = Unword(w[3]);
            if (!data.Colors.TryGetValue(block, out OrderedDictionary<string, string>? voices)) data.Colors[block] = voices = new(StringComparer.Ordinal);
            voices[voice] = colour;
            data.Found = true;
        }
        else if (At(0) == "track" && w.Count == 3 && ViewTracks.TrackNumber(w[1]) is { } track)
        {
            data.Tracks[track.ToString(CultureInfo.InvariantCulture)] = Unword(w[2]);
            data.Found = true;
        }
        else if (At(0) == "on" && ViewTracks.PlaceOf(w) is { } place)
        {
            data.Places.Add(place with { Block = Unword(place.Block) });
            data.Found = true;
        }
        else
        {
            data.Unread.Add(row);
        }
    }

    /// <summary>The song text without its view: two texts that are equal here differ only in what the editors remember, never in what the song sounds like.</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The text without the view block and the older comment lines, without trailing whitespace.</returns>
    public static string WithoutViewText(string? text) => JsTrimEnd(string.Join('\n', WithoutView(text)));

    // the lines of one group inside the block: title, one member per line, the other fields as `name json`, the labels as `label <key> <text>`
    internal static List<string> GroupLines(ViewGroup g)
    {
        List<string> lines = [$"  group {Word(g.Id)} {{"];
        if (g.Title is { } title) lines.Add($"    title {JsString(title)}");
        lines.AddRange(g.Members.Select(m => $"    member {Word(m)}"));
        foreach ((string key, JsonNode? value) in g.Fields)
        {
            if (key is "id" or "title" or "members" or "labels" || !Key().IsMatch(key)) continue;
            lines.Add($"    {key} {JsJson(value)}");
        }

        foreach ((string key, JsonNode? value) in JsOrder(g.Labels ?? new OrderedDictionary<string, JsonNode?>())) lines.Add($"    label {JsString(key)} {JsJson(value)}");
        lines.Add("  }");
        return lines;
    }

    private static List<string> WithoutView(string? text)
    {
        List<string> kept = [];
        int depth = 0;
        foreach (string line in (text ?? string.Empty).Split('\n'))
        {
            string row = JsTrim(line);
            if (depth > 0)
            {
                depth += row.StartsWith('#') ? 0 : row.EndsWith('{') ? 1 : row == "}" ? -1 : 0;
                continue;
            }

            if (row == "view {")
            {
                depth = 1;
                continue;
            }

            if (!row.StartsWith("# view ", StringComparison.Ordinal) && !row.StartsWith("# view:", StringComparison.Ordinal)) kept.Add(line);
        }

        return kept;
    }

    /// <summary>A name as it is written in the view block: bare when it is plain, otherwise as a JSON text.</summary>
    /// <param name="name">A block name, group id or text.</param>
    /// <returns>The word.</returns>
    public static string Word(string name) => BareWord().IsMatch(name ?? string.Empty) ? name! : JsString(name ?? string.Empty);

    /// <summary>A text as JSON.stringify writes it (only quotes, backslashes, control characters and lone surrogates are escaped).</summary>
    /// <param name="s">The text.</param>
    /// <returns>The quoted text.</returns>
    public static string JsString(string s)
    {
        StringBuilder b = new(s.Length + 2);
        b.Append('"');
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            switch (c)
            {
                case '"': b.Append("\\\""); break;
                case '\\': b.Append("\\\\"); break;
                case '\b': b.Append("\\b"); break;
                case '\f': b.Append("\\f"); break;
                case '\n': b.Append("\\n"); break;
                case '\r': b.Append("\\r"); break;
                case '\t': b.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                    {
                        b.Append(c).Append(s[++i]);
                    }
                    else if (char.IsSurrogate(c))
                    {
                        b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        b.Append(c);
                    }

                    break;
            }
        }

        return b.Append('"').ToString();
    }

    // String(value) of a member of an older JSON group line
    internal static string JsString(JsonNode? node) => node switch
    {
        null => "null",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => NumberText(ToDouble(v)),
        JsonValue v => v.GetValueKind() == JsonValueKind.True ? "true" : v.GetValueKind() == JsonValueKind.False ? "false" : "null",
        JsonArray a => string.Join(',', a.Select(x => x is null ? string.Empty : JsString(x))),
        _ => "[object Object]",
    };

    /// <summary>A JSON value as JSON.stringify writes it (compact, keys in the order JavaScript keeps them).</summary>
    /// <param name="node">The value.</param>
    /// <returns>The JSON text.</returns>
    public static string JsJson(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return "null";
            case JsonObject o:
                return "{" + string.Join(',', JsOrder(o).Select(p => JsString(p.Key) + ":" + JsJson(p.Value))) + "}";
            case JsonArray a:
                return "[" + string.Join(',', a.Select(JsJson)) + "]";
            case JsonValue v:
                return v.GetValueKind() switch
                {
                    JsonValueKind.String => JsString(v.GetValue<string>()),
                    JsonValueKind.Number => ToDouble(v) is var d && double.IsFinite(d) ? NumberText(d) : "null",
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => "null",
                };
            default:
                return "null";
        }
    }

    /// <summary>Reads a JSON number of the view block as a double (as JavaScript holds every number).</summary>
    /// <param name="v">The value.</param>
    /// <returns>The number.</returns>
    public static double ToDouble(JsonValue v) =>
        double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : double.NaN;

    /// <summary>A number as JavaScript writes it (<c>`${n}`</c>): no ".0", an exponent only below 1e-6 and from 1e21.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The text.</returns>
    public static string NumberText(double value)
    {
        if (double.IsNaN(value)) return "NaN";
        if (double.IsPositiveInfinity(value)) return "Infinity";
        if (double.IsNegativeInfinity(value)) return "-Infinity";
        if (value == 0) return "0";
        string sign = value < 0 ? "-" : string.Empty;
        string r = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);
        string digits;
        int n;   // the value is 0.digits x 10^n
        int e = r.IndexOfAny(['E', 'e']);
        string mantissa = e >= 0 ? r[..e] : r;
        int exponent = e >= 0 ? int.Parse(r[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) : 0;
        int dot = mantissa.IndexOf('.', StringComparison.Ordinal);
        string whole = dot >= 0 ? mantissa[..dot] : mantissa, part = dot >= 0 ? mantissa[(dot + 1)..] : string.Empty;
        digits = whole + part;
        n = whole.Length + exponent;
        int lead = 0;
        while (lead < digits.Length - 1 && digits[lead] == '0') lead++;
        digits = digits[lead..];
        n -= lead;
        digits = digits.TrimEnd('0');
        if (digits.Length == 0) return "0";
        int k = digits.Length;
        if (k <= n && n <= 21) return sign + digits + new string('0', n - k);
        if (0 < n && n <= 21) return sign + digits[..n] + "." + digits[n..];
        if (-6 < n && n <= 0) return sign + "0." + new string('0', -n) + digits;
        int x = n - 1;
        string exp = (x < 0 ? "-" : "+") + Math.Abs(x).ToString(CultureInfo.InvariantCulture);
        return sign + (k == 1 ? digits : digits[..1] + "." + digits[1..]) + "e" + exp;
    }

    /// <summary>A text read as JavaScript's Number() reads it (an empty text is 0; hex, octal and binary literals; anything else NaN).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The number.</returns>
    public static double JsToNumber(string text)
    {
        string t = JsTrim(text ?? string.Empty);
        if (t.Length == 0) return 0;
        if (t is "Infinity" or "+Infinity") return double.PositiveInfinity;
        if (t == "-Infinity") return double.NegativeInfinity;
        if (t.Length > 2 && t[0] == '0' && (t[1] | 0x20) is 'x' or 'o' or 'b')
        {
            int radix = (t[1] | 0x20) switch { 'x' => 16, 'o' => 8, _ => 2 };
            double v = 0;
            foreach (char c in t[2..])
            {
                int d = c is >= '0' and <= '9' ? c - '0' : (c | 0x20) is >= 'a' and <= 'f' ? (c | 0x20) - 'a' + 10 : 99;
                if (d >= radix) return double.NaN;
                v = (v * radix) + d;
            }

            return v;
        }

        return DecimalLiteral().IsMatch(t) && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : double.NaN;
    }

    private static bool IsInteger(double d) => double.IsFinite(d) && Math.Floor(d) == d;

    /// <summary>A text without the whitespace and line ends JavaScript's trim() removes.</summary>
    /// <param name="s">The text.</param>
    /// <returns>The trimmed text.</returns>
    public static string JsTrim(string s) => (s ?? string.Empty).Trim(JsSpace.ToCharArray());

    private static string JsTrimEnd(string s) => s.TrimEnd(JsSpace.ToCharArray());

    /// <summary>The entries of an object in the order JavaScript gives them: keys that are array indexes first (by number), then the others as they were added.</summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="entries">The entries in the order they were added.</param>
    /// <returns>The entries in JavaScript's order.</returns>
    public static IEnumerable<KeyValuePair<string, T>> JsOrder<T>(IEnumerable<KeyValuePair<string, T>> entries)
    {
        List<KeyValuePair<string, T>> all = [.. entries];
        return all.Where(p => IndexKey(p.Key) is not null).OrderBy(p => IndexKey(p.Key)).Concat(all.Where(p => IndexKey(p.Key) is null));
    }

    private static uint? IndexKey(string key) =>
        key.Length is > 0 and <= 10
        && (key == "0" || (key[0] != '0' && key.All(char.IsAsciiDigit)))
        && uint.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out uint i)
        && i < uint.MaxValue
            ? i
            : null;

    /// <summary>The words of a line of the view block, a quoted one without its quotes and escapes; null when a quoted word cannot be read.</summary>
    /// <param name="row">The line, without the spaces around it.</param>
    /// <returns>The words, or null.</returns>
    internal static List<string>? LineWords(string? row)
    {
        try
        {
            return [.. Words(row ?? string.Empty).Select(Unword)];
        }
        catch (Exception ex) when (ex is JsonException or LineException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static List<string> Words(string row) => [.. Token().Matches(row).Select(m => m.Value)];

    private static string Unword(string w) => w.StartsWith('"') ? JsonSerializer.Deserialize<string>(w) ?? throw new LineException() : w;

    private static string RestAfter(string row, int n)
    {
        string rest = JsTrim(row);
        for (int i = 0; i < n; i++)
        {
            List<string> words = Words(rest);
            if (words.Count == 0) throw new LineException();
            rest = JsTrim(rest[words[0].Length..]);
        }

        return rest;
    }

    private static JsonNode? ParseJson(string text)
    {
        JsonNode? node = JsonNode.Parse(text);
        _ = node?.ToJsonString();   // a duplicate key shows only when the object is read
        return node;
    }

    // a quoted text (an escape takes any character but a line break) or a run of characters that are not JavaScript whitespace
    [GeneratedRegex(
        "\"(?:[^\"\\\\]|\\\\[^\\n\\r\\u2028\\u2029])*\"|[^\\t\\n\\v\\f\\r \\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000\\ufeff]+",
        RegexOptions.None,
        matchTimeoutMilliseconds: 2000)]
    private static partial Regex Token();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]*$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    internal static partial Regex Key();

    [GeneratedRegex("^[A-Za-z0-9_.-]+$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex BareWord();

    [GeneratedRegex("^[+-]?(?:[0-9]+\\.?[0-9]*|\\.[0-9]+)(?:[eE][+-]?[0-9]+)?$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex DecimalLiteral();
}
