namespace Ample.Language.Tests;

/// <summary>A value of lfo(...) and env(...) takes dB or no unit: AMP2292 in the check, the same rule the build reads (CurveUnits).</summary>
public sealed class CurveUnitsTests
{
    private static string Song(string gain) =>
        $"composition \"r\" {{ ample 4  tempo 120  master-seed 1 }}\n\nmidi-clip chords at 1 for 2 {{\n  chords Am\n}}\n\nbass b at 1 for 2 {{\n  from chords.notes -> notes\n  gain {gain}\n}}\n";

    public static TheoryData<string, string?> Rows => new()
    {
        { "-6", null }, { "-6 dB", null }, { "-6dB", null }, { "-0.5", null }, { "0", null },
        { "50%", "%" }, { "50 %", "%" }, { "440Hz", "Hz" }, { "440 Hz", "Hz" }, { "120ms", "ms" }, { "120 ms", "ms" },
        { "3st", "st" }, { "3 st", "st" }, { "1s", "s" }, { "2oct", "oct" }, { "-6db", "db" }, { "-6 DB", "DB" }, { "abc", null },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void Every_unit_word_is_read_by_one_rule(string value, string? unit)
    {
        Assert.Equal(unit, CurveUnits.Foreign(value));
        foreach (string curve in new[] { $"lfo(4, {value}, 0)", $"lfo(4, -12, {value})", $"env(1, 2, 4, 2, {value}, 0)", $"env(1, 2, 4, 2, -40, {value})" })
        {
            IEnumerable<Diagnostic> found = Parser.Parse(Song(curve), Corpus.Spec).Diagnostics.Where(d => d.Code == "AMP2292");
            Assert.Equal(unit is null ? 0 : 1, found.Count());
            if (unit is not null) Assert.Equal(Severity.Error, found.Single().Severity);
        }
    }

    [Fact]
    public void Bars_and_other_curves_and_off_blocks_are_left_alone()
    {
        Assert.DoesNotContain(Parser.Parse(Song("auto(1:-60, 5:0)"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2292");
        Assert.DoesNotContain(Parser.Parse(Song("lfo(4, -12, 0)"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2292");
        Assert.DoesNotContain(Parser.Parse(Song("lfo(4, 50%, 0)").Replace("gain", "enabled off\n  gain", StringComparison.Ordinal), Corpus.Spec).Diagnostics, d => d.Code == "AMP2292");
        Assert.Equal(2, Parser.Parse(Song("lfo(4, 50%, 3 ms)"), Corpus.Spec).Diagnostics.Count(d => d.Code == "AMP2292"));
    }
}
