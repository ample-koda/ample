using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>A piece of a line of an answer.</summary>
/// <param name="Text">The text, without its marks.</param>
/// <param name="Bold">Whether it is bold.</param>
/// <param name="Italic">Whether it is italic.</param>
/// <param name="Code">Whether it is code.</param>
public sealed record MarkdownPart(string Text, bool Bold = false, bool Italic = false, bool Code = false);

/// <summary>A paragraph, a heading, an item of a list or a block of code of an answer.</summary>
/// <param name="Kind">p, h, item or code.</param>
/// <param name="Parts">The pieces.</param>
/// <param name="Mark">What stands before an item ("•", "1."), or empty.</param>
/// <param name="Level">How deep an item is, from 0.</param>
public sealed record MarkdownBlock(string Kind, IReadOnlyList<MarkdownPart> Parts, string Mark = "", int Level = 0);

/// <summary>
/// The Markdown of an answer of a model, read into blocks and drawn: bold, italic, code, headings, lists, code blocks and tables (as code). A mark that is
/// not closed stays the character it is, and a name with underscores stays whole. A link is its words: nothing in an answer can be opened.
/// </summary>
public static partial class Markdown
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas");
    private static readonly Brush CodeBack = StaticFrozen.Of(new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)));

    /// <summary>Reads an answer into blocks. A line break in a paragraph is kept.</summary>
    /// <param name="text">The answer.</param>
    public static IReadOnlyList<MarkdownBlock> Read(string? text)
    {
        List<MarkdownBlock> blocks = [];
        List<string> open = [];
        void Close()
        {
            if (open.Count > 0) blocks.Add(new MarkdownBlock("p", Inline(string.Join('\n', open))));
            open.Clear();
        }

        string[] lines = (text ?? string.Empty).ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i], bare = line.Trim();
            if (bare.StartsWith("```", StringComparison.Ordinal) || Row(bare))
            {
                Close();
                bool fence = !Row(bare);
                List<string> code = [];
                if (fence) for (i++; i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal); i++) code.Add(lines[i]);
                else for (; i < lines.Length && Row(lines[i].Trim()); i++) code.Add(lines[i].Trim());
                if (!fence) i--;
                blocks.Add(new MarkdownBlock("code", [new MarkdownPart(string.Join('\n', code), Code: true)]));
            }
            else if (bare.Length == 0)
            {
                Close();
            }
            else if (SafeRegex.Match(Heading(), bare) is { Success: true } head)
            {
                Close();
                blocks.Add(new MarkdownBlock("h", Inline(head.Groups[1].Value)));
            }
            else if (SafeRegex.Match(Item(), line) is { Success: true } item)
            {
                Close();
                string mark = item.Groups[2].Value;
                int level = Math.Min(3, item.Groups[1].Value.Replace("\t", "  ", StringComparison.Ordinal).Length / 2);
                blocks.Add(new MarkdownBlock("item", Inline(item.Groups[3].Value), char.IsAsciiDigit(mark[0]) ? mark : "•", level));
            }
            else
            {
                open.Add(bare);
            }
        }

        Close();
        return blocks;
    }

    private static bool Row(string bare) => bare.Length > 2 && bare[0] == '|' && bare[^1] == '|';

    private static List<MarkdownPart> Inline(string text)
    {
        List<MarkdownPart> parts = [];
        int from = 0;
        foreach (Match m in SafeRegex.Matches(Marks(), KodaWork.Linked(text)))
        {
            string all = KodaWork.Linked(text);
            if (m.Index > from) parts.Add(new MarkdownPart(all[from..m.Index]));
            parts.Add(m.Groups["code"].Success ? new MarkdownPart(m.Groups["code"].Value, Code: true)
                : m.Groups["bold"].Success ? new MarkdownPart(m.Groups["bold"].Value.Trim('`'), Bold: true, Code: m.Groups["bold"].Value is ['`', .., '`'])
                : new MarkdownPart(m.Groups["italic"].Value, Italic: true));
            from = m.Index + m.Length;
        }

        string whole = KodaWork.Linked(text);
        if (from < whole.Length) parts.Add(new MarkdownPart(whole[from..]));
        return parts;
    }

    /// <summary>An answer as a document (the bubble of Koda, where it can be selected).</summary>
    /// <param name="text">The answer.</param>
    public static FlowDocument Document(string text)
    {
        FlowDocument document = new() { PagePadding = default, TextAlignment = TextAlignment.Left };
        foreach (MarkdownBlock block in Read(text))
        {
            Paragraph line = new() { Margin = Gap(block, document.Blocks.Count == 0) };
            if (block.Kind == "h") line.FontWeight = FontWeights.SemiBold;
            Fill(line.Inlines, block);
            if (block.Kind != "item")
            {
                document.Blocks.Add(line);
                continue;
            }

            bool counted = int.TryParse(block.Mark.TrimEnd('.', ')'), out int number);
            document.Blocks.Add(new List(new ListItem(line))
            {
                MarkerStyle = counted ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                StartIndex = counted ? Math.Max(1, number) : 1,
                MarkerOffset = 5,
                Padding = new Thickness(18, 0, 0, 0),
                Margin = line.Margin,
            });
            line.Margin = default;
        }

        return document;
    }

    private static Thickness Gap(MarkdownBlock block, bool first) => new(block.Level * 14, first ? 0 : block.Kind == "item" ? 3 : 7, 0, 0);

    private static void Fill(InlineCollection inlines, MarkdownBlock block)
    {
        foreach (MarkdownPart part in block.Parts)
        {
            string[] lines = part.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) inlines.Add(new LineBreak());
                Run run = new(lines[i]);
                if (part.Bold) run.FontWeight = FontWeights.SemiBold;
                if (part.Italic) run.FontStyle = FontStyles.Italic;
                if (part.Code) (run.FontFamily, run.Background) = (Mono, CodeBack);
                inlines.Add(run);
            }
        }
    }

    [GeneratedRegex(@"^#{1,6}\s+(.+?)\s*#*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(\s*)([-*+\u2022]|\d{1,3}[.)])\s+(.+)$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Item();

    [GeneratedRegex(@"`(?<code>[^`\n]+)`|\*\*(?<bold>[^*\n]+)\*\*|(?<![\w*])\*(?<italic>[^\s*][^*\n]*(?<!\s))\*(?![\w*])", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Marks();
}

/// <summary>A text of Koda that can be selected and copied, drawn from its Markdown.</summary>
internal sealed class MarkdownBox : RichTextBox
{
    private string text = string.Empty;

    /// <summary>Gets or sets the text, as it was written.</summary>
    public string Text
    {
        get => text;
        set
        {
            if (text == (value ?? string.Empty)) return;
            text = value ?? string.Empty;
            // the document stays and gets other blocks: what a screen reader took hold of belongs to the document
            Document.Blocks.Clear();
            Document.TextAlignment = TextAlignment.Left;
            Document.Blocks.AddRange(Markdown.Document(text).Blocks.ToList());
            Document.PagePadding = default;   // the box gives its document 5 on both sides
        }
    }

    /// <inheritdoc/>
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Document.PagePadding = default;   // and again when it is shown for the first time
    }
}
