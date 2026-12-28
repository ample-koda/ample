using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What Koda says by itself about the things it was pointed at (a port of <c>explainLocally</c> of the web for a field, a group, a part, a block type, a template).</summary>
public static partial class KodaExplain
{
    /// <summary>The block whose lines hold a character of the song (null when it is outside every block): the place itself, never the first text that looks like it.</summary>
    /// <param name="song">The parsed song.</param>
    /// <param name="offset">The character, counted in the text the song was parsed from.</param>
    public static BlockNode? BlockAt(AmpleDocument song, int offset)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (offset < 0 || offset > song.Text.Length) return null;
        return BlockAtLine(song, song.Text.AsSpan(0, offset).Count('\n'));
    }

    /// <summary>The block that holds a line of the song (counted from 0): the innermost one that starts at or before it and closes at or after it.</summary>
    /// <param name="song">The parsed song.</param>
    /// <param name="line">The line, counted from 0.</param>
    public static BlockNode? BlockAtLine(AmpleDocument song, int line)
    {
        ArgumentNullException.ThrowIfNull(song);
        return song.Blocks.Where(b => !b.Skipped && b.Line <= line && (b.CloseLine >= line || b.Line == line)).OrderByDescending(b => b.Line).FirstOrDefault();
    }

    private static KodaLocalAnswer? OfItems(KodaSubject subject, AmpleDocument? song, SpecData? spec)
    {
        if (subject.Items.Count == 1) return OfItem(subject.Items[0], song, spec);
        List<KodaLocalAnswer> known = [.. subject.Items.Select(i => OfItem(i, song, spec)).OfType<KodaLocalAnswer>()];
        if (known.Count == 0) return null;
        return new KodaLocalAnswer(
            $"{subject.Items.Count} things together",
            "How they work together needs a real answer: ask me below. This is what the documentation says about each.",
            string.Join("\n", known.Select(k => $"{k.Title}: {k.Text}")));
    }

    private static KodaLocalAnswer? OfItem(KodaItem item, AmpleDocument? song, SpecData? spec)
    {
        switch (item.Kind)
        {
            case "block":
                return song?.Blocks.FirstOrDefault(b => b.Name == item.Block && !b.Skipped) is { } node ? Block(node, song, spec) : null;
            case "field":
                return FieldAnswer(item, song, spec);
            case "code":
                if (song is null || item.From < 0 || BlockAt(song, item.From) is not { } around) return null;
                TemplateSpec? t = Template(spec, around.Type);
                string what = string.IsNullOrWhiteSpace(t?.Description) ? SomeBlock(around.Type) : t!.Description;
                return new KodaLocalAnswer($"This is in {around.Name}", $"{what} The selection is part of the block {around.Name}.", string.Empty);
            case "type":
                TemplateSpec? type = Template(spec, item.Type);
                string more = type is null ? string.Empty : string.Join("\n", type.ParameterSpecs.Values
                    .Where(p => !string.IsNullOrWhiteSpace(p.Documentation)).Take(8).Select(p => $"{p.Name}: {p.Documentation}"));
                return new KodaLocalAnswer(
                    $"{(type?.Title is { Length: > 0 } title ? title : item.Type)} (block type)",
                    string.IsNullOrWhiteSpace(type?.Description) ? SomeBlock(item.Type) : type!.Description,
                    more);
            case "template":
                return new KodaLocalAnswer(item.Name, item.Hint.Length > 0 ? item.Hint : "A template that can be added to the song.", string.Empty);
            case "group":
                return new KodaLocalAnswer(Upper(item.Name), item.Says.Replace("The user is looking at", "This is", StringComparison.Ordinal), string.Empty);
            case "part" or "arrangement" or "revision" or "branch" or "port" or "bar":
                return PartAnswer(item, song, spec);
            case "tab" when song is not null && item.Name.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase):
                return Local(new KodaSubject(item.Name["the tab ".Length..], string.Empty, string.Empty), song, spec);
            default:
                return null;   // a file: that needs a real answer
        }
    }

    // what it does, what it is now, and the block it is of: never only its name again
    private static KodaLocalAnswer? PartAnswer(KodaItem item, AmpleDocument? song, SpecData? spec)
    {
        KodaLocalAnswer? of = item.Block.Length > 0 && song?.Blocks.FirstOrDefault(b => b.Name == item.Block && !b.Skipped) is { } node ? Block(node, song, spec) : null;
        string now = item.Value switch
        {
            "" => string.Empty,
            "on" or "off" => $"It is {item.Value} now.",
            _ => $"Now: {Clip(item.Value, 240)}.",
        };
        string about = of is null ? string.Empty : $"{of.Title}: {of.Text}";
        string text = string.Join(" ", new[] { item.Hint, now }.Where(s => s.Length > 0));
        if (item.Hint.Length == 0 && of is null) return null;   // a value alone says nothing new
        return item.Hint.Length == 0 ? new KodaLocalAnswer(Upper(item.Name), string.Join("\n\n", new[] { about, now }.Where(s => s.Length > 0)), of!.More)
            : new KodaLocalAnswer(Upper(item.Name), text, string.Join("\n\n", new[] { about, of?.More ?? string.Empty }.Where(s => s.Length > 0)));
    }

    // the documentation of an option of a section ("filter1.cutoff", "voice.kick.level"): the sections of the template by kind, then the option
    private static SectionOption? OptionOf(TemplateSpec? t, string path)
    {
        IReadOnlyList<SectionSpec> at = t?.Sections ?? [];
        SectionSpec? found = null;
        string[] steps = path.Split('.');
        foreach (string step in steps[..^1])
        {
            if (at.FirstOrDefault(s => s.Kind == step.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')) is not { } next) continue;   // the name of a section
            (found, at) = (next, next.Sections);
        }

        return found?.Options?.FirstOrDefault(o => o.Name == steps[^1]);
    }

    private static KodaLocalAnswer FieldAnswer(KodaItem item, AmpleDocument? song, SpecData? spec)
    {
        BlockNode? node = song?.Blocks.FirstOrDefault(b => b.Name == item.Block && !b.Skipped);
        TemplateSpec? t = Template(spec, node?.Type ?? item.Type);
        TemplateParameterSpec? p = t is not null && t.ParameterSpecs.TryGetValue(item.Field, out TemplateParameterSpec? found) ? found : null;
        SectionOption? option = p is null ? OptionOf(t, item.Field) : null;
        string written = node?.Parameters.LastOrDefault(x => x.Name == item.Field)?.Value ?? string.Empty;
        string value = item.Value.Length > 0 ? item.Value : written;
        List<string> facts = [];
        if (value.Length > 0) facts.Add($"It is {Clip(value, 120)} now.");
        if (p is { Default.Length: > 0 } && p.Default != value) facts.Add($"The usual value is {p.Default}.");
        if (p?.Options is { Count: > 0 } options) facts.Add($"You can choose: {string.Join(", ", options)}.");
        if (p is { Min: { } min, Max: { } max })
        {
            facts.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"It goes from {min} to {max}{(p.Unit is { Length: > 0 } unit ? " " + unit : string.Empty)}."));
        }
        if (option is not null)
        {
            if (option.Default is { Length: > 0 } usual && usual != value) facts.Add($"The usual value is {usual}.");
            if (option.Choices is { Count: > 0 } choices) facts.Add($"You can choose: {string.Join(", ", choices)}.");
            if (option is { Min: { } least, Max: { } most })
            {
                facts.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"It goes from {least} to {most}{(option.Unit is { Length: > 0 } unit ? " " + unit : string.Empty)}."));
            }
        }

        string doc = !string.IsNullOrWhiteSpace(p?.Documentation) ? p!.Documentation! : option?.Doc ?? string.Empty;
        KodaLocalAnswer? of = node is null ? null : Block(node, song!, spec);
        if (doc.Length == 0) facts.Insert(0, "The documentation does not describe it.");
        return new KodaLocalAnswer(item.Field, string.Join("\n\n", new[] { doc, string.Join(" ", facts) }.Where(s => s.Length > 0)), of is null ? string.Empty : $"{of.Title}: {of.Text}");
    }

    private static string Upper(string text) => text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
}
