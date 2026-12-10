namespace Ample.Language.Tests;

/// <summary>The chord steps (inversion, drop, voicing; plan/note-tools/NT19-chords.md) pass the whole check of a song, not only the evaluators.</summary>
public sealed class ChordStepsCheckTests
{
    private static IReadOnlyList<Diagnostic> Check(string step) => Parser.Parse(
        "composition \"c\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip a {\n  notes chords(\"C F G7\") |> " + step + "\n  bars 3\n}\n", Corpus.Spec).Diagnostics;

    [Theory]
    [InlineData("inversion(1)")]
    [InlineData("inversion(-2)")]
    [InlineData("drop(2)")]
    [InlineData("drop(2, 4)")]
    [InlineData("voicing(close)")]
    [InlineData("voicing(open)")]
    public void A_chord_step_has_no_error(string step) =>
        Assert.DoesNotContain(Check(step), d => d.Severity == Severity.Error);

    [Theory]
    [InlineData("inversion(13)")]
    [InlineData("inversion(1.5)")]
    [InlineData("drop(1)")]
    [InlineData("drop(2, 3, 4)")]
    [InlineData("voicing(wide)")]
    public void A_bad_argument_is_an_error(string step) =>
        Assert.Contains(Check(step), d => d.Severity == Severity.Error);
}
