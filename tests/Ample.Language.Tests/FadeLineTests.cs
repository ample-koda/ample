namespace Ample.Language.Tests;

/// <summary>
/// A fade with its settings on one line was read as direction "in start 0s length 1.5s": not "in", so a fade out with the default start and length
/// (song findings, 2026-12-06). The rule is one function for every template (<see cref="OneSettingRule"/>); the table test runs it over all of them.
/// </summary>
public sealed class FadeLineTests
{
    private const string Head = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n";

    private static IReadOnlyList<Diagnostic> Check(string block) => Parser.Parse(Head + block + "\n", Corpus.Spec).Diagnostics;

    private static string Apply(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        string line = lines[fix.Line - 1];
        int start = new string(line.Take(fix.Col - 1).ToArray()).Length;
        int end = new string(line.Take(fix.EndCol - 1).ToArray()).Length;
        lines[fix.Line - 1] = line[..start] + fix.Text + line[end..];
        return string.Join('\n', lines);
    }

    [Fact]
    public void Settings_on_one_line_are_an_error_with_a_fix_that_gives_one_setting_per_line()
    {
        string song = Head + "fade f {\n  direction in start 0s length 1.5s\n}\n";
        Diagnostic d = Assert.Single(Parser.Parse(song, Corpus.Spec).Diagnostics, x => x.Code == "AMP2104");
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("one setting", d.Hint);
        Assert.NotNull(d.Fix);
        string fixedSong = Apply(song, d.Fix!);
        Assert.Equal(Head + "fade f {\n  direction in\n  start 0s\n  length 1.5s\n}\n", fixedSong);
        Assert.DoesNotContain(Parser.Parse(fixedSong, Corpus.Spec).Diagnostics, x => x.Code is "AMP2104" or "AMP2110");
    }

    [Fact]
    public void One_setting_per_line_is_clean() =>
        Assert.DoesNotContain(Check("fade f {\n  direction in\n  start 0s\n  length 1.5s\n  shape equal\n}"), d => d.Code is "AMP2104" or "AMP2110");

    [Fact]
    public void A_misspelled_shape_is_an_error() =>
        Assert.Contains(Check("fade f {\n  shape squre\n}"), d => d.Code == "AMP2104");

    [Fact]
    public void A_template_that_does_not_check_its_choices_gets_the_same_rule_and_fix()
    {
        string song = Head + "delay d {\n  time 250 mix 40\n}\n";
        Diagnostic d = Assert.Single(Parser.Parse(song, Corpus.Spec).Diagnostics, x => x.Code == "AMP2110");
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(Head + "delay d {\n  time 250\n  mix 40\n}\n", Apply(song, d.Fix!));
    }

    [Theory]
    [InlineData("gate g {\n  threshold auto(1:-40 hold , 2:-20)\n}")]
    [InlineData("gate g {\n  threshold auto(1:-40, 2:-20 hold )\n}")]
    [InlineData("follow f {\n  threshold auto(1:20 hold , 3:40)\n}")]
    public void A_curve_whose_shape_word_is_also_a_setting_is_one_setting(string block) =>
        Assert.DoesNotContain(Check(block), d => d.Code is "AMP2104" or "AMP2110");

    [Fact]
    public void Every_checked_parameter_of_every_template_refuses_a_second_setting_and_free_text_does_not()
    {
        List<string> missed = [], wrongly = [];
        int checkedCount = 0, exempt = 0;
        foreach (TemplateSpec t in Corpus.Spec.Templates.Values.Where(t => t.ParameterSpecs.Count > 1))
        {
            foreach (TemplateParameterSpec p in t.ParameterSpecs.Values)
            {
                string other = t.Parameters.Keys.First(k => k != p.Name);
                string value = OneSettingRule.Applies(t.Id, p) ? (p.Options is { Count: > 0 } o ? o[0] : "1") : "free";
                string song = Head + $"{t.Id} probe {{\n  {p.Name} {value} {other} 2\n}}\n";
                bool flagged = Parser.Parse(song, Corpus.Spec).Diagnostics.Any(d => d.Line == 4 && d.Code is "AMP2104" or "AMP2110");
                if (OneSettingRule.Applies(t.Id, p))
                {
                    checkedCount++;
                    if (!flagged) missed.Add($"{t.Id}.{p.Name}");
                }
                else
                {
                    exempt++;
                    if (flagged) wrongly.Add($"{t.Id}.{p.Name}");
                }
            }
        }

        Assert.Empty(missed);
        Assert.Empty(wrongly);
        Assert.True(checkedCount > 300 && exempt > 50, $"{checkedCount} checked, {exempt} exempt");
    }

    [Fact]
    public void The_single_value_text_parameters_exist()
    {
        foreach (string name in OneSettingRule.SingleValueText)
        {
            string[] parts = name.Split('.');
            Assert.True(Corpus.Spec.Templates[parts[0]].ParameterSpecs.ContainsKey(parts[1]), name);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void No_song_of_the_tree_has_a_second_setting_on_a_line()
    {
        List<string> hits = [];
        foreach (string f in Directory.EnumerateFiles(Corpus.Root, "*.amplet", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(Corpus.Root, f).Replace("\\", "/");
            if (rel.Contains("/bin/") || rel.Contains("/obj/") || rel.Contains("node_modules")) continue;
            IEnumerable<Diagnostic> found = Parser.Parse(File.ReadAllText(f), Corpus.Spec).Diagnostics;
            hits.AddRange(found.Where(d => d.Code is "AMP2110" || d is { Code: "AMP2104", Hint: { } h } && h.Contains("one setting", StringComparison.Ordinal))
                .Select(d => rel + ":" + d.Line));
        }

        Assert.Empty(hits);
    }
}
