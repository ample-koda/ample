namespace Ample.Language.Tests;

/// <summary>
/// A plain number where more than one kind of unit is possible (owner, 2026-12-08): <c>fade start 5</c> (bars or seconds), <c>import-audio offset 1.5</c>
/// (seconds or beats), <c>delay echo left 375</c> (milliseconds or a note value), and a position of <c>fadein(5, 2)</c>. It keeps its meaning, in ample 1 and
/// ample 2, and gets the warning AMP2116 with a fix that writes the unit it is read in. The template lists the units (<c>"units"</c>), the default first.
/// </summary>
public sealed class UnitUnstatedTests
{
    private static string Song(int version, string body) => $"composition \"u\" {{ ample {version}  tempo 120  master-seed 1 }}\n\n{body}";

    private static IReadOnlyList<Diagnostic> Check(string text)
    {
        using (SyntaxGate.Use(SyntaxGate.Implemented))
        {
            return Parser.Parse(text, Corpus.Spec).Diagnostics;
        }
    }

    private static string Apply(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        string line = lines[fix.Line - 1];
        lines[fix.Line - 1] = line[..(fix.Col - 1)] + fix.Text + line[(fix.EndCol - 1)..];
        return string.Join('\n', lines);
    }

    public static TheoryData<string, string, string> Cases() => new()
    {
        { "fade f at 1 for 8 {\n  start 5\n}\n", "start 5 has no unit: write start 5 bars (bars or s).", "  start 5 bars\n" },
        { "fade f at 1 for 8 {\n  length 1\n}\n", "length 1 has no unit: write length 1 bar (bars or s).", "  length 1 bar\n" },
        { "crossfade x at 1 for 8 {\n  length 0.5\n}\n", "length 0.5 has no unit: write length 0.5 bars (bars or s).", "  length 0.5 bars\n" },
        { "import-audio a at 1 for 1 {\n  file a.wav\n  offset -0.25\n}\n", "offset -0.25 has no unit: write offset -0.25 s (s or beats).", "  offset -0.25 s\n" },
        { "import-audio a at 1 for 1 {\n  file a.wav\n  loop on\n  crossfade 0.1\n}\n", "crossfade 0.1 has no unit: write crossfade 0.1 s (s or beats or bars).", "  crossfade 0.1 s\n" },
        { "trim t {\n  fadein 150\n}\n", "fadein 150 has no unit: write fadein 150 ms (ms or s or %).", "  fadein 150 ms\n" },
        { "volume v {\n  gain fadein(5, 2)\n}\n", "gain fadein(5, 2): a fade position without a unit is bars: write gain fadein(5 bars, 2 bars).", "  gain fadein(5 bars, 2 bars)\n" },
        {
            "volume v {\n  gain fadeout(12s, 1, exp)\n}\n",
            "gain fadeout(12s, 1, exp): a fade position without a unit is bars: write gain fadeout(12s, 1 bar, exp).",
            "  gain fadeout(12s, 1 bar, exp)\n"
        },
        { "delay d {\n  echo {\n    left 375\n  }\n}\n", "left 375 has no unit: write left 375 ms (ms or s or bars).", "    left 375 ms\n" },
        { "chorus c {\n  lfo {\n    rate 0.5\n  }\n}\n", "rate 0.5 has no unit: write rate 0.5 Hz (Hz or bars).", "    rate 0.5 Hz\n" },
        {
            "rewind r at 1 for 16 {\n  events \"at 15.5 scratch 500ms back 1; at 2bars back -3\"\n}\n",
            "events: a time without a unit is bars: write at 15.5bars scratch 500ms back 1bar; at 2bars back -3bars.",
            "  events \"at 15.5bars scratch 500ms back 1bar; at 2bars back -3bars\"\n"
        },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_plain_number_where_two_units_are_possible_is_a_warning_whose_fix_writes_the_unit(string body, string message, string fixedLine)
    {
        foreach (int version in new[] { 1, 2 })
        {
            string text = Song(version, body);
            Diagnostic d = Assert.Single(Check(text), x => x.Code == "AMP2116");
            Assert.Equal(Severity.Warning, d.Severity);
            Assert.Equal(message, d.Message);
            Assert.NotNull(d.Fix);
            string fixedText = Apply(text, d.Fix!);
            Assert.Contains(fixedLine, fixedText, StringComparison.Ordinal);
            Assert.DoesNotContain(Check(fixedText), x => x.Code is "AMP2116" or "AMP2113" or "AMP2099" or "AMP2114" or "AMP2115");
        }
    }

    [Theory]
    [InlineData("fade f at 1 for 8 {\n  start 5 bars\n  length 12s\n}\n")]
    [InlineData("fade f at 1 for 8 {\n  start 1 bar\n  length 1.5 s\n}\n")]
    [InlineData("import-audio a at 1 for 1 {\n  file a.wav\n  offset 2 beats\n}\n")]
    [InlineData("delay d {\n  echo {\n    left 1/8d\n    right 375 ms\n  }\n}\n")]
    [InlineData("volume v {\n  gain fadein(5 bars, 2s)\n}\n")]
    [InlineData("volume v {\n  gain -6\n}\n")]
    [InlineData("pan p {\n  pan 20\n}\n")]
    [InlineData("delay d {\n  time 250\n}\n")]
    public void A_unit_or_a_parameter_with_one_unit_is_no_warning(string body)
    {
        Assert.DoesNotContain(Check(Song(2, body)), d => d.Code == "AMP2116");
        Assert.DoesNotContain(Check(Song(1, body)), d => d.Code == "AMP2116");
    }

    [Fact]
    public void Units_are_taken_in_the_singular_and_in_any_case_and_the_first_one_is_the_declared_unit()
    {
        Assert.True(UnitValues.Takes(["s", "beats"], "beat"));
        Assert.True(UnitValues.Takes(["s", "beats"], "Beats"));
        Assert.False(UnitValues.Takes(["s", "beats"], "bars"));
        Assert.False(UnitValues.Takes(["ms"], "m"));
        Assert.Equal("1 bar", UnitValues.WithUnit("1", "bars"));
        Assert.Equal("1.0 bar", UnitValues.WithUnit("1.0", "bars"));
        Assert.Equal("2 beats", UnitValues.WithUnit("2", "beats"));
        Assert.Null(UnitValues.FadeUnstated("fadein(5 bars, 2s)"));
        Assert.Equal("fadein(5 bars, 2 bars, equal)", UnitValues.FadeUnstated("fadein(5,2,equal)"));
        foreach (TemplateSpec t in Corpus.Spec.Templates.Values)
        {
            foreach (TemplateParameterSpec p in t.ParameterSpecs.Values.Where(p => p.Units is not null))
            {
                Assert.True(p.Units!.Count > 1, $"{t.Id} {p.Name}: units lists more than one");
                Assert.True(p.Unit is null || p.Unit == p.Units[0], $"{t.Id} {p.Name}: unit is the first of units");
            }
        }
    }
}
