using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>
/// Every rule of the song edits on a song whose blocks stand on one line, asked without the door (<see cref="SongEdits.Run"/> spreads the song first): a caller that asks a
/// family by name gets the same as on the song over several lines. The cases are the shared ones of spec-tests/song-edits.
/// </summary>
public sealed class OneLineRulesTests
{
    // these fill names in a text and do not look at lines: a filled value can make a line that is no block on one line any more (a quote in it), so the door and the rule
    // differ in layout only. Their text is compared without spaces, line ends and semicolons.
    private static readonly string[] TextOnly = ["template.fill"];

    private static readonly SongEditContext Context = new(Corpus.Spec, t => Parser.Parse(t, Corpus.Spec), () => new ParseOptions());

    /// <summary>The song with every block on one line that can stand so and comes back the same when it is spread; null when no block can.</summary>
    internal static string? OnOneLine(string text)
    {
        if (text.Contains('\r', StringComparison.Ordinal)) return null;
        string[] lines = text.Split('\n');
        List<string> made = [];
        bool any = false;
        IReadOnlyList<BlockNode> blocks = [.. Parser.Parse(text, Corpus.Spec).Blocks.OrderBy(b => b.Line)];
        int at = 0;
        foreach (BlockNode block in blocks)
        {
            if (block.Line < at || block.CloseLine <= block.Line + 1 || block.CloseLine >= lines.Length) continue;
            string head = lines[block.Line];
            string[] inner = lines[(block.Line + 1)..block.CloseLine];
            bool plain = head.EndsWith('{') && lines[block.CloseLine].Trim() == "}" && inner.All(l => l.Trim().Length > 0 && !l.Contains('#', StringComparison.Ordinal));
            string joined = head + " " + string.Join("; ", inner.Select(l => l.Trim())) + " }";
            if (!plain || SpreadText.Of(joined, Corpus.Spec)?.Text != string.Join('\n', lines[block.Line..(block.CloseLine + 1)])) continue;
            made.AddRange(lines[at..block.Line]);
            made.Add(joined);
            at = block.CloseLine + 1;
            any = true;
        }

        if (!any) return null;
        made.AddRange(lines[at..]);
        string one = string.Join('\n', made);
        return SpreadText.Of(one, Corpus.Spec)?.Text == text ? one : null;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_rule_gives_on_a_song_on_one_line_what_it_gives_on_the_song_over_several_lines()
    {
        Dictionary<string, List<string>> wrong = [];
        int tried = 0;
        foreach (SongEditVector v in SongEditVector.All())
        {
            if (OnOneLine(v.Text) is not { } one) continue;
            tried++;
            SongEditResult want = SongEdits.Run(v.Text, v.Op, Context), got = SongEdits.RunAsWritten(one, v.Op, Context);
            // an empty line more or less inside a block is no difference: the rules lay a copied block out themselves
            string? Spread(string? t) => t is null ? null : string.Join('\n', (SpreadText.Of(t, Corpus.Spec)?.Text ?? t).Split('\n').Where(l => l.Trim().Length > 0));
            static string Say(SongSelection? s) => s is null ? "stays" : $"{s.Kind} {string.Join(',', s.Names)} {s.Index}";
            string type = v.Op.GetProperty("type").GetString()!;
            static string? Bare(string? t) => t is null ? null : string.Concat(t.Where(c => !char.IsWhiteSpace(c) && c is not (';' or '{' or '}')));
            string? problem = got.Error != want.Error ? $"error {got.Error ?? "none"}, wanted {want.Error ?? "none"}"
                : (TextOnly.Contains(type) ? Bare(got.Text) != Bare(want.Text) : Spread(got.Text) != Spread(want.Text)) ? $"text\n{got.Text}\nwanted\n{want.Text}"
                : Say(got.Selection) != Say(want.Selection) ? $"selection {Say(got.Selection)}, wanted {Say(want.Selection)}" : null;
            if (problem is null) continue;
            if (!wrong.TryGetValue(type, out List<string>? list)) wrong[type] = list = [];
            list.Add($"{v.File}: {v.Name}: {problem}");
        }

        Assert.True(tried > 500, $"{tried} cases have a block that can stand on one line");
        Assert.True(wrong.Count == 0, string.Join("\n\n", wrong.OrderBy(w => w.Key).Select(w => $"{w.Key} ({w.Value.Count}):\n{w.Value[0]}")));
    }

    // the rules that rewrite a cable are tried where it matters: on a song with a block on one line that holds two cables
    [Theory]
    [InlineData("line.move-effect")]
    [InlineData("line.remove")]
    [InlineData("line.route")]
    [InlineData("line.send")]
    [InlineData("route.input")]
    [InlineData("route.track")]
    [Trait("Speed", "Slow")]
    public void A_rule_that_rewrites_a_cable_has_a_case_with_two_cables_on_one_line(string rule)
    {
        static bool Two(string? song) => song is not null && song.Split('\n').Any(l => l.Contains('{') && l.Contains('}') && l.Split("from ").Length > 2);
        Assert.Contains(SongEditVector.All(), v => v.Op.GetProperty("type").GetString() == rule && Two(OnOneLine(v.Text)));
    }
}
