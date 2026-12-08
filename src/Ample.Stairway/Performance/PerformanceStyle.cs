using System.IO;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ample.Stairway.Performance;

/// <summary>The icons a pad can show (a glyph each; the person picks one, a role has a default).</summary>
public static class PerformanceStyleIcons
{
    /// <summary>The icon names and the glyph each one draws.</summary>
    public static IReadOnlyDictionary<string, string> Glyphs { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["none"] = string.Empty,
        ["drum"] = "●",
        ["wave"] = "∿",
        ["note"] = "♪",
        ["cloud"] = "☁",
        ["burst"] = "✸",
        ["star"] = "★",
        ["bolt"] = "⚡",
        ["heart"] = "♥",
        ["moon"] = "☾",
        ["sun"] = "☀",
        ["loop"] = "↻",
        ["arrow"] = "↗",
        ["half"] = "◐",
        ["skull"] = "☠",
        ["flower"] = "✿",
    };

    /// <summary>The glyph of an icon name (empty for none or an unknown name).</summary>
    /// <param name="icon">The name.</param>
    /// <returns>The glyph.</returns>
    public static string GlyphOf(string? icon) => icon is not null && Glyphs.TryGetValue(icon, out string? glyph) ? glyph : string.Empty;
}

/// <summary>How one pad looks apart from its colour of role: a tint, an icon, a project image and a caption (PF7). All optional.</summary>
/// <param name="Tint">A colour as <c>#RRGGBB</c>, or null for the colour of the role.</param>
/// <param name="Icon">An icon name of <see cref="PerformanceStyleIcons"/>, or null for the icon of the role.</param>
/// <param name="Image">A project path of a picture, or null. Only ever opened through <c>ProjectPath.Resolve</c>, size capped, as a thumbnail.</param>
/// <param name="Caption">A shorter text for the pad than its label, or null.</param>
public sealed record PadStyle(string? Tint = null, string? Icon = null, string? Image = null, string? Caption = null)
{
    /// <summary>Gets whether the style says nothing (it is not kept).</summary>
    public bool IsEmpty => Tint is null && Icon is null && Image is null && Caption is null;
}

/// <summary>
/// The native look of a set (PF7): the style of each pad and the tint of each lane, kept apart from the set in its own key of the ui-state
/// (<see cref="PerformanceStore.StyleKey"/>), because the web copies a lane and a clip field by field and would drop what it does not know (owner default: the web ignores it).
/// </summary>
public sealed partial record PerformanceStyle
{
    /// <summary>The most pads that have a style.</summary>
    public const int MaxPads = 512;

    /// <summary>The most characters of a caption.</summary>
    public const int MaxCaption = 24;

    /// <summary>The most characters of an image path.</summary>
    public const int MaxImagePath = 240;

    /// <summary>The empty style.</summary>
    public static PerformanceStyle Empty { get; } = new();

    /// <summary>Gets the style of the pads by lane and clip (<see cref="Key"/>).</summary>
    public IReadOnlyDictionary<string, PadStyle> Pads { get; init; } = new Dictionary<string, PadStyle>(StringComparer.Ordinal);

    /// <summary>Gets the tint of a lane (<c>#RRGGBB</c>) by lane name.</summary>
    public IReadOnlyDictionary<string, string> Lanes { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The key of a pad.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip id.</param>
    /// <returns>The key.</returns>
    public static string Key(string lane, string clip) => lane + "\t" + clip;

    /// <summary>Whether a text is a colour as <c>#RRGGBB</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True for a colour.</returns>
    public static bool IsTint(string? text) => text is not null && TintShape().IsMatch(text);

    /// <summary>Whether a path is one this style may hold (a relative project path of reasonable length; whether it leads out of the project is decided where it is opened).</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for a path.</returns>
    public static bool IsImagePath(string? path) =>
        path is { Length: > 0 and <= MaxImagePath } && !path.Contains('\0', StringComparison.Ordinal) && !Path.IsPathRooted(path) && !path.StartsWith('\\') && !path.StartsWith('/')
        && !path.Split('/', '\\').Contains("..", StringComparer.Ordinal);   // a climb out of the project is refused here too; ProjectPath.Resolve decides again where it is opened

    /// <summary>The style of a pad (empty when it has none).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip id.</param>
    /// <returns>The style.</returns>
    public PadStyle Of(string lane, string clip) => Pads.GetValueOrDefault(Key(lane, clip)) ?? new PadStyle();

    /// <summary>Sets the style of a pad; a style that says nothing takes the entry away. A tint, icon, image or caption that is not valid is left out.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip id.</param>
    /// <param name="style">The style.</param>
    /// <returns>The new style.</returns>
    public PerformanceStyle WithPad(string lane, string clip, PadStyle style)
    {
        PadStyle clean = Clean(style);
        Dictionary<string, PadStyle> next = new(Pads, StringComparer.Ordinal);
        if (clean.IsEmpty) next.Remove(Key(lane, clip));
        else if (next.ContainsKey(Key(lane, clip)) || next.Count < MaxPads) next[Key(lane, clip)] = clean;
        return this with { Pads = next };
    }

    /// <summary>Sets the tint of a lane (null or an invalid colour takes it away).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="tint">The colour.</param>
    /// <returns>The new style.</returns>
    public PerformanceStyle WithLane(string lane, string? tint)
    {
        Dictionary<string, string> next = new(Lanes, StringComparer.Ordinal);
        if (IsTint(tint)) next[lane] = tint!.ToUpperInvariant();
        else next.Remove(lane);
        return this with { Lanes = next };
    }

    /// <summary>The style after a lane or a clip is gone from the set (what the set no longer has is dropped).</summary>
    /// <param name="layout">The set.</param>
    /// <returns>The new style.</returns>
    public PerformanceStyle Pruned(PerformanceLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        HashSet<string> keys = [.. layout.Lanes.SelectMany(l => l.Clips.Select(c => Key(l.Name, c.Id)))];
        return this with
        {
            Pads = Pads.Where(p => keys.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
            Lanes = Lanes.Where(l => layout.Lane(l.Key) is not null).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal),
        };
    }

    /// <summary>The style after a pad moved to another lane (its style goes with it).</summary>
    /// <param name="fromLane">The lane it was on.</param>
    /// <param name="toLane">The lane it is on now.</param>
    /// <param name="clip">The clip id.</param>
    /// <returns>The new style.</returns>
    public PerformanceStyle Moved(string fromLane, string toLane, string clip)
    {
        if (fromLane == toLane || !Pads.TryGetValue(Key(fromLane, clip), out PadStyle? style)) return this;
        Dictionary<string, PadStyle> next = new(Pads, StringComparer.Ordinal);
        next.Remove(Key(fromLane, clip));
        next[Key(toLane, clip)] = style;
        return this with { Pads = next };
    }

    /// <summary>Reads the stored style; anything wrong gives the empty style, a bad entry is left out, never an error.</summary>
    /// <param name="node">The value of the key, or null.</param>
    /// <returns>The style.</returns>
    public static PerformanceStyle Parse(JsonNode? node)
    {
        PerformanceStyle style = Empty;
        if (node is not JsonObject data) return style;
        if (data["pads"] is JsonObject pads)
        {
            foreach ((string key, JsonNode? value) in pads)
            {
                if (value is not JsonObject o || !key.Contains('\t', StringComparison.Ordinal) || style.Pads.Count >= MaxPads) continue;
                string[] parts = key.Split('\t', 2);
                style = style.WithPad(parts[0], parts[1], new PadStyle(Text(o["tint"]), Text(o["icon"]), Text(o["image"]), Text(o["caption"])));
            }
        }

        if (data["lanes"] is JsonObject lanes)
        {
            foreach ((string lane, JsonNode? value) in lanes) style = style.WithLane(lane, Text(value));
        }

        return style;
    }

    /// <summary>The style as it is stored.</summary>
    /// <returns>The object.</returns>
    public JsonObject ToJson()
    {
        JsonObject pads = new();
        foreach ((string key, PadStyle p) in Pads.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            JsonObject o = new();
            if (p.Tint is not null) o["tint"] = p.Tint;
            if (p.Icon is not null) o["icon"] = p.Icon;
            if (p.Image is not null) o["image"] = p.Image;
            if (p.Caption is not null) o["caption"] = p.Caption;
            pads[key] = o;
        }

        JsonObject lanes = new();
        foreach ((string lane, string tint) in Lanes.OrderBy(k => k.Key, StringComparer.Ordinal)) lanes[lane] = tint;
        return new JsonObject { ["version"] = 1, ["pads"] = pads, ["lanes"] = lanes };
    }

    private static PadStyle Clean(PadStyle style)
    {
        string? tint = IsTint(style.Tint) ? style.Tint!.ToUpperInvariant() : null;
        string? icon = style.Icon is not null && PerformanceStyleIcons.Glyphs.ContainsKey(style.Icon) ? style.Icon : null;
        string? image = IsImagePath(style.Image) ? style.Image : null;
        string caption = PerformanceLayout.Clean(style.Caption);
        return new PadStyle(tint, icon, image, caption.Length == 0 ? null : caption.Length > MaxCaption ? caption[..MaxCaption] : caption);
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue(out string? text) ? text : null;

    /// <summary>The colour of a tint as red, green and blue.</summary>
    /// <param name="tint">The colour, <c>#RRGGBB</c>.</param>
    /// <returns>The channels, or null when it is not a colour.</returns>
    public static (byte R, byte G, byte B)? Rgb(string? tint) => IsTint(tint)
        ? ((byte)int.Parse(tint![1..3], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            (byte)int.Parse(tint[3..5], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            (byte)int.Parse(tint[5..7], NumberStyles.HexNumber, CultureInfo.InvariantCulture))
        : null;

    [GeneratedRegex(@"^#[0-9A-Fa-f]{6}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex TintShape();
}
