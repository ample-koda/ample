using System.Globalization;

namespace Ample.Language.Tests;

/// <summary>
/// The one rule of the values the Studio controls write (<see cref="OptionValues"/>), as a table over every option of every template: the limits are valid, a
/// value below or above is invalid and its nearest valid value is the limit, whatever a control writes over the range is valid (and on the step, and whole
/// where it must be), every choice is valid and a word that is not one is invalid. The check of the song agrees for the flat parameters.
/// </summary>
public sealed class OptionValuesTests
{
    private const string Head = "composition \"t\" { ample 2  tempo 120  master-seed 1 }\n";

    // the line of the parameter in the songs of the cross-check as diagnostics count lines (from 1): the song line, the block line, then it
    private const int ParameterLine = 3;

    // the codes the check gives for a value the controls must never write
    private static readonly string[] Refused = ["AMP2021", "AMP2100", "AMP2104", "AMP2113", "AMP2114"];

    /// <summary>Every option of every template with its limits: name (type.parameter or type:section.option) and limits.</summary>
    public static IEnumerable<(string Name, OptionLimits Limits)> AllOptions()
    {
        foreach (TemplateSpec t in Corpus.Spec.Templates.Values.OrderBy(t => t.Id, StringComparer.Ordinal))
        {
            foreach (TemplateParameterSpec p in t.ParameterSpecs.Values.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                yield return (t.Id + "." + p.Name, OptionLimits.Of(t.Id, p));
            }

            foreach ((string path, SectionOption o) in SectionOptions(t.Sections, t.Id + ":"))
            {
                yield return (path + "." + o.Name, OptionLimits.Of(o));
            }
        }
    }

    private static IEnumerable<(string Path, SectionOption Option)> SectionOptions(IReadOnlyList<SectionSpec> specs, string prefix)
    {
        foreach (SectionSpec s in specs)
        {
            foreach (SectionOption o in s.Options ?? []) yield return (prefix + s.Kind, o);
            foreach ((string, SectionOption) inner in SectionOptions(s.Sections, prefix + s.Kind + ".")) yield return inner;
        }
    }

    private static string Text(double v) => v.ToString("0.##########", CultureInfo.InvariantCulture);

    private static string WithUnit(string number, OptionLimits l) => l.WrittenUnit is { } unit ? number + " " + unit : number;

    [Fact]
    public void The_table_covers_numbers_and_choices()
    {
        List<(string Name, OptionLimits Limits)> all = [.. AllOptions()];
        Assert.True(all.Count(o => o.Limits.Kind == "number" && (o.Limits.Min is not null || o.Limits.Max is not null)) > 300);
        Assert.True(all.Count(o => o.Limits.Choices is { Count: > 0 }) > 100);
    }

    [Fact]
    public void Limits_are_valid_and_values_past_them_are_invalid_and_come_back_to_the_limit()
    {
        List<string> wrong = [];
        foreach ((string name, OptionLimits l) in AllOptions().Where(o => o.Limits.Kind == "number"))
        {
            if (l.Min is double lo)
            {
                if (OptionValues.Judge(l, WithUnit(Text(lo), l)).State != OptionValueState.Valid) wrong.Add($"{name}: min {lo} not valid");
                double below = lo - Math.Max(1, Math.Abs(lo));
                if (OptionValues.Judge(l, WithUnit(Text(below), l)).State != OptionValueState.Invalid) wrong.Add($"{name}: {below} below min is not invalid");
                if (OptionValues.Nearest(l, below) != lo) wrong.Add($"{name}: nearest of {below} is {OptionValues.Nearest(l, below)}, not {lo}");
            }

            if (l.Max is double hi)
            {
                if (OptionValues.Judge(l, WithUnit(Text(hi), l)).State != OptionValueState.Valid) wrong.Add($"{name}: max {hi} not valid");
                double above = hi + Math.Max(1, Math.Abs(hi));
                if (OptionValues.Judge(l, WithUnit(Text(above), l)).State != OptionValueState.Invalid) wrong.Add($"{name}: {above} above max is not invalid");
                if (OptionValues.Nearest(l, above) != hi) wrong.Add($"{name}: nearest of {above} is {OptionValues.Nearest(l, above)}, not {hi}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(40)));
    }

    [Fact]
    public void Whatever_a_control_writes_over_the_range_is_valid_on_the_step_and_whole_where_it_must_be()
    {
        List<string> wrong = [];
        foreach ((string name, OptionLimits l) in AllOptions().Where(o => o.Limits.Kind == "number" && (o.Limits.Min is not null || o.Limits.Max is not null)))
        {
            double lo = l.Min ?? (l.Max!.Value - 1000), hi = l.Max ?? (l.Min!.Value + 1000);
            for (int i = -2; i <= 42; i++)
            {
                double wanted = lo + ((hi - lo) * i / 40.0) + ((hi - lo) / 997);   // off the round numbers, and past both ends
                foreach (int decimals in new[] { 0, 1, 2 })
                {
                    string text = OptionValues.NearestText(l, wanted, decimals);
                    double v = double.Parse(text, CultureInfo.InvariantCulture);
                    foreach (string written in new[] { text, WithUnit(text, l), l.WrittenUnit == "%" ? text + "%" : WithUnit(text, l) })
                    {
                        if (OptionValues.Judge(l, written).State != OptionValueState.Valid) wrong.Add($"{name}: {wanted} at {decimals} decimals writes \"{written}\"");
                    }

                    bool limit = v == l.Min || v == l.Max;
                    if (l.Step is double step && !limit && Math.Abs((v / step) - Math.Round(v / step)) > 1e-6) wrong.Add($"{name}: {v} is off the step {step}");
                    if (l.Whole && v != Math.Floor(v)) wrong.Add($"{name}: {v} is not whole");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Distinct().Take(40)));
    }

    [Fact]
    public void Every_choice_is_valid_and_a_word_that_is_not_one_is_invalid()
    {
        List<string> wrong = [];
        foreach ((string name, OptionLimits l) in AllOptions().Where(o => o.Limits.Choices is { Count: > 0 }))
        {
            foreach (string choice in l.Choices!)
            {
                if (OptionValues.Judge(l, choice).State != OptionValueState.Valid) wrong.Add($"{name}: {choice}");
            }

            OptionJudgement bad = OptionValues.Judge(l, "zz-not-a-choice");
            if (bad.State != OptionValueState.Invalid || bad.Problem != "not a choice") wrong.Add($"{name}: zz-not-a-choice is {bad.State}");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(40)));
    }

    [Fact]
    public void The_check_takes_the_nearest_value_of_every_flat_number_and_refuses_the_value_past_the_limit()
    {
        List<string> wrong = [];
        foreach (TemplateSpec t in Corpus.Spec.Templates.Values.OrderBy(t => t.Id, StringComparer.Ordinal))
        {
            foreach (TemplateParameterSpec p in t.ParameterSpecs.Values.Where(p => p.Kind == "number" && p.Min is not null && p.Max is not null))
            {
                OptionLimits l = OptionLimits.Of(t.Id, p);
                double below = p.Min!.Value - Math.Max(1, Math.Abs(p.Min.Value));
                string valid = WithUnit(OptionValues.NearestText(l, below), l);
                string Song(string value) => Head + $"{t.Id} b {{\n  {p.Name} {value}\n}}\n";
                string[] codes = [.. Parser.Parse(Song(valid), Corpus.Spec).Diagnostics.Where(d => d.Line == ParameterLine && Refused.Contains(d.Code)).Select(d => d.Code)];
                if (codes.Length > 0) wrong.Add($"{t.Id}.{p.Name} {valid}: {string.Join(", ", codes)}");
                bool outside = Parser.Parse(Song(WithUnit(Text(below), l)), Corpus.Spec).Diagnostics.Any(d => d.Line == ParameterLine && d.Code == "AMP2021");
                if (!outside) wrong.Add($"{t.Id}.{p.Name} {Text(below)}: no AMP2021");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(40)));
    }

    [Theory]
    [InlineData("vocoder", "attack", 0, 0, "0.1")]   // the slider at its left end wrote "attack 0 ms" (AMP2021)
    [InlineData("delay-llama", "vibrato_rate", 0.5, 0, "0.5")]   // 0.5 rounded to 0 decimals was 0 (AMP2021)
    [InlineData("miauw", "attack", 0.3, 0, "0.3")]   // a range of 0.001 to 1 gets two decimals, not only 0 and 1
    [InlineData("ringmod", "ratio", 1.234, 2, "1.23")]   // on the step 0.01
    [InlineData("gm", "program", 12.6, 2, "13")]   // whole numbers; written without its label "GM program" (AMP2110)
    public void The_cases_that_wrote_invalid_values_now_write_valid_ones(string type, string name, double wanted, int decimals, string expected)
    {
        OptionLimits l = OptionLimits.Of(type, Corpus.Spec.Templates[type].ParameterSpecs[name]);
        Assert.Equal(expected, OptionValues.NearestText(l, wanted, decimals));
    }

    [Theory]
    [InlineData("filter", "cutoff", 30000, "20000")]   // typed into the knob box: was written as is, the build refused it (AMP5351)
    [InlineData("lfo", "rate", 0.0004, "0.001")]   // the knob at its left end wrote "rate 0 Hz" (AMP5351)
    [InlineData("lfo", "rate", 0.003, "0.001")]   // rounding to two decimals would give 0
    public void Synth_section_options_come_back_into_their_range(string section, string option, double wanted, string expected)
    {
        SectionSpec spec = Corpus.Spec.Templates["synth"].Sections.Single(s => s.Kind == section);
        OptionLimits l = OptionLimits.Of(spec.Options!.Single(o => o.Name == option));
        Assert.Equal(expected, OptionValues.NearestText(l, wanted, 2));
    }

    [Theory]
    [InlineData("", OptionValueState.Empty, null)]
    [InlineData("300 Hz", OptionValueState.Valid, null)]
    [InlineData("1 kHz", OptionValueState.Valid, null)]
    [InlineData("30000 Hz", OptionValueState.Invalid, "20 to 20000 Hz")]
    [InlineData("12 kHz", OptionValueState.Valid, null)]
    [InlineData("25 kHz", OptionValueState.Invalid, "20 to 20000 Hz")]
    [InlineData("abc", OptionValueState.Invalid, "not a number")]
    [InlineData("300 dB", OptionValueState.Invalid, "the unit dB is not taken")]
    [InlineData("auto(1:300, 2:900)", OptionValueState.Expression, null)]
    [InlineData("env1.out", OptionValueState.Expression, null)]
    public void A_value_is_judged_as_the_check_reads_it(string text, OptionValueState state, string? problem)
    {
        OptionLimits l = new("number", 20, 20000, Unit: "Hz");
        OptionJudgement j = OptionValues.Judge(l, text);
        Assert.Equal((state, problem), (j.State, j.Problem));
    }

    [Fact]
    public void A_fraction_on_a_whole_number_is_invalid_and_the_range_reads_as_text()
    {
        Assert.Null(OptionLimits.Of("gm", Corpus.Spec.Templates["gm"].ParameterSpecs["program"]).WrittenUnit);
        Assert.Null(OptionLimits.Of("gm", Corpus.Spec.Templates["gm"].ParameterSpecs["bank"]).WrittenUnit);
        Assert.Equal("/s", OptionLimits.Of("granular", Corpus.Spec.Templates["granular"].ParameterSpecs["density"]).WrittenUnit);
        OptionLimits whole = OptionLimits.Of("gm", Corpus.Spec.Templates["gm"].ParameterSpecs["program"]);
        Assert.Equal("not a whole number", OptionValues.Judge(whole, "12.5").Problem);
        Assert.Equal("0 or more s", OptionValues.RangeText(new OptionLimits("number", 0, Unit: "s")));
        Assert.Equal("20 to 20000 Hz", OptionValues.RangeText(new OptionLimits("number", 20, 20000, Unit: "Hz")));
    }

    [Theory]
    [InlineData("0 /s", true)]   // the unit /s was skipped: no range check ran (plan/findings.md, 2026-12-10)
    [InlineData("1000 /s", true)]
    [InlineData("40 /s", false)]
    [InlineData("400 /s", false)]
    [InlineData("500/16", false)]   // a note value is not read as the number 500
    public void The_range_check_reads_a_unit_with_a_slash(string value, bool refused)
    {
        string song = Head + $"granular g {{\n  density {value}\n}}\n";
        bool outside = Parser.Parse(song, Corpus.Spec).Diagnostics.Any(d => d.Line == ParameterLine && d.Code == "AMP2021");
        Assert.Equal(refused, outside);
    }

    // a start and an end (the cutoff of a drum voice, #3294) is a value no single control stands for: not faded as invalid, and not judged as one number
    [Theory]
    [InlineData("2200Hz..190Hz", OptionValueState.Expression)]
    [InlineData("2200Hz..", OptionValueState.Invalid)]
    [InlineData("2200Hz..190ms", OptionValueState.Invalid)]
    [InlineData("2200 Hz", OptionValueState.Valid)]
    public void A_range_is_judged_where_the_option_takes_one(string text, OptionValueState state)
    {
        SectionOption cutoff = Corpus.Spec.Templates["drum-voice"].Sections.First(s => s.Kind == "voice").Options!.First(o => o.Name == "cutoff");
        Assert.Equal(state, OptionValues.Judge(OptionLimits.Of(cutoff), text).State);
    }
}
