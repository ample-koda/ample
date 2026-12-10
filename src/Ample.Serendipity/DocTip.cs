using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>One piece of a line of help: plain text, code or bold.</summary>
/// <param name="Text">The text.</param>
/// <param name="Code">Whether it is code.</param>
/// <param name="Bold">Whether it is bold.</param>
public sealed record DocPart(string Text, bool Code = false, bool Bold = false);

/// <summary>One block of help: a paragraph, a code block or a list.</summary>
/// <param name="Kind">"p", "code" or "list".</param>
/// <param name="Parts">The pieces of a paragraph.</param>
/// <param name="Text">The text of a code block.</param>
/// <param name="Items">The items of a list.</param>
public sealed record DocBlock(string Kind, IReadOnlyList<DocPart> Parts, string Text, IReadOnlyList<IReadOnlyList<DocPart>> Items);

/// <summary>The help of a hover as the web doc tip shows it (web/lib/doc-comments.mjs markdownBlocks and web/app/doc-tip.js): what kind of thing it is as a badge, then the blocks.</summary>
/// <param name="Badge">The kind (helper (pure), dynamic helper, constant, Built in, ...), or null.</param>
/// <param name="Blocks">The blocks.</param>
/// <param name="Title">A title above the help (the title of a block type), or null.</param>
/// <param name="Name">The name of the block the help is about, or null.</param>
/// <param name="Facts">Labelled rows under the help (inputs, outputs, parameters), or null.</param>
public sealed record DocTipContent(string? Badge, IReadOnlyList<DocBlock> Blocks, string? Title = null, string? Name = null, IReadOnlyList<DocFact>? Facts = null);

/// <summary>A labelled row of a tooltip: "Inputs" with its ports, "Parameters" with their defaults.</summary>
/// <param name="Label">The label.</param>
/// <param name="Items">The items, each shown as a small chip.</param>
public sealed record DocFact(string Label, IReadOnlyList<string> Items);

/// <summary>
/// Reads the markdown of a hover of the language library into blocks for the tooltip of the source editor (A10): code blocks, lists and paragraphs with code and bold pieces, and the
/// kind of the thing (helper, dynamic helper, constant, type alias, built-in, variable, parameter) taken out as a badge, as the web doc tip does. Pure: no WPF.
/// </summary>
public static partial class DocTip
{
    /// <summary>Reads markdown into blocks (the rules of the web: a fence starts a code block, "- " starts a list, an empty line ends a paragraph).</summary>
    /// <param name="markdown">The markdown.</param>
    /// <returns>The blocks.</returns>
    public static IReadOnlyList<DocBlock> Blocks(string markdown)
    {
        List<DocBlock> blocks = [];
        string[] lines = LineDiff.Lines(markdown ?? string.Empty);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                List<string> code = [];
                for (i++; i < lines.Length && !lines[i].StartsWith("```", StringComparison.Ordinal); i++) code.Add(lines[i]);
                blocks.Add(new DocBlock("code", [], string.Join('\n', code), []));
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                List<IReadOnlyList<DocPart>> items = [];
                for (; i < lines.Length && lines[i].StartsWith("- ", StringComparison.Ordinal); i++) items.Add(Inline(lines[i][2..]));
                i--;
                blocks.Add(new DocBlock("list", [], string.Empty, items));
                continue;
            }

            if (line.Trim().Length == 0) continue;
            List<string> paragraph = [line];
            while (i + 1 < lines.Length && lines[i + 1].Trim().Length > 0 && !lines[i + 1].StartsWith("```", StringComparison.Ordinal) && !lines[i + 1].StartsWith("- ", StringComparison.Ordinal))
            {
                paragraph.Add(lines[++i]);
            }

            blocks.Add(new DocBlock("p", Inline(string.Join('\n', paragraph)), string.Empty, []));
        }

        return blocks;
    }

    /// <summary>Reads markdown and takes the kind of the thing out as a badge: a paragraph that is only "helper (pure)", "dynamic helper: ...", "constant", "Built in." and the like.</summary>
    /// <param name="markdown">The markdown.</param>
    /// <returns>The badge and the blocks without it.</returns>
    public static DocTipContent Read(string markdown)
    {
        List<DocBlock> blocks = [.. Blocks(markdown)];
        int at = blocks.FindIndex(b => b.Kind == "p" && b.Parts.Count == 1 && SafeRegex.IsMatch(KindLine(), b.Parts[0].Text));
        if (at < 0) return new DocTipContent(null, blocks);
        string text = blocks[at].Parts[0].Text;
        int colon = text.IndexOf(": ", StringComparison.Ordinal);
        string badge = (colon > 0 ? text[..colon] : text).TrimEnd('.');
        if (colon > 0) blocks[at] = new DocBlock("p", [new DocPart(text[(colon + 2)..])], string.Empty, []);
        else blocks.RemoveAt(at);
        return new DocTipContent(badge, blocks);
    }

    /// <summary>
    /// Reads the help of a block type or a block (the one line the language library writes: "name: Title (id, version v). Description Inputs: a:t, ... Outputs: ...") into a
    /// tooltip with a title, the name, the kind and version as a badge, the description, and the inputs, outputs and parameters as rows; the doc comment of the block follows.
    /// </summary>
    /// <param name="markdown">The markdown of the hover.</param>
    /// <param name="templates">The block types of the song.</param>
    /// <returns>The tooltip, or null when the help is not about a block type.</returns>
    public static DocTipContent? ForBlockType(string markdown, IReadOnlyDictionary<string, Ample.Language.TemplateSpec> templates)
    {
        ArgumentNullException.ThrowIfNull(templates);
        Match m = SafeRegex.Match(BlockTypeLine(), markdown ?? string.Empty);
        if (!m.Success || !templates.TryGetValue(m.Groups["id"].Value, out Ample.Language.TemplateSpec? t) || t.Title != m.Groups["title"].Value) return null;
        string rest = markdown![m.Length..];
        int end = rest.IndexOf("\n\n", StringComparison.Ordinal);
        string after = end < 0 ? string.Empty : rest[(end + 2)..];
        List<DocBlock> blocks = [.. Blocks(t.Description)];
        blocks.AddRange(Blocks(after));
        List<DocFact> facts = [];
        if (t.Inputs.Count > 0) facts.Add(new DocFact("Inputs", Ports(t.Inputs)));
        if (t.Outputs.Count > 0) facts.Add(new DocFact("Outputs", Ports(t.Outputs)));
        if (t.Parameters.Count > 0)
        {
            List<string> parameters = [.. t.Parameters.Take(8).Select(p => p.Value.Length == 0 ? p.Key : p.Key + " " + p.Value)];
            if (t.Parameters.Count > 8) parameters.Add($"+{t.Parameters.Count - 8} more");
            facts.Add(new DocFact("Parameters", parameters));
        }

        string name = m.Groups["name"].Value;
        return new DocTipContent($"{t.Id} {t.Version}", blocks, t.Title, name.Length == 0 ? null : name, facts);

        static List<string> Ports(IReadOnlyList<Ample.Language.PortSpec> ports) =>
            [.. ports.Select(p => (Ample.Language.PortNames.Written(p), p.Type)).Distinct().Select(p => p.Item1 == p.Type ? p.Item1 : $"{p.Item1} ({p.Type})")];
    }

    private static List<DocPart> Inline(string text)
    {
        List<DocPart> parts = [];
        foreach (string piece in SafeRegex.Split(InlineSplit(), text).Where(p => p.Length > 0))
        {
            if (piece.Length >= 2 && piece[0] == '`' && piece[^1] == '`') parts.Add(new DocPart(piece[1..^1], Code: true));
            else if (piece.Length >= 4 && piece.StartsWith("**", StringComparison.Ordinal) && piece.EndsWith("**", StringComparison.Ordinal)) parts.Add(new DocPart(piece[2..^2], Bold: true));
            else parts.Add(new DocPart(piece));
        }

        return parts;
    }

    [GeneratedRegex(@"^(?:(?<name>[^\n:]+): )?(?<title>[^\n(]+?) \((?<id>[A-Za-z0-9_.\-]+), version (?<ver>[^)\n]+)\)\. ", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BlockTypeLine();

    [GeneratedRegex(@"(`[^`]+`|\*\*[^*]+\*\*)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex InlineSplit();

    [GeneratedRegex(@"^(helper \(pure\)|dynamic helper(: .*)?|constant|type alias|Built in\.|let|var|parameter|loop variable|property|input|output|component(?: · .*)?)$",
        RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex KindLine();
}
