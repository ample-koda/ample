namespace Ample.Language.Tests;

/// <summary>The checker accepts echo that transposes in scale steps (1step) and still reads semitones: the evaluators had it, the typed check refused the unit (AMP2051).</summary>
public sealed class EchoStepsCheckTests
{
    private static IReadOnlyList<Diagnostic> Check(string echo) => Parser.Parse(
        "composition \"e\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip a {\n  notes euclid(1, 4, pitch=60, step=1beat) |> " + echo + "\n  bars 1\n}\n", Corpus.Spec).Diagnostics;

    [Theory]
    [InlineData("echo(0.5beat, 2, transpose=1step, key=C, mode=major)")]
    [InlineData("echo(0.5beat, 2, transpose=-2steps, key=A, mode=minor)")]
    [InlineData("echo(0.5beat, 2, transpose=7)")]
    [InlineData("echo(0.5beat, 2, transpose=+7st)")]
    [InlineData("echo(0.5beat, 2, transpose=-1oct)")]
    [InlineData("echo(0.5beat, 2)")]
    public void A_transposition_in_semitones_or_in_scale_steps_has_no_error(string echo) =>
        Assert.DoesNotContain(Check(echo), d => d.Severity == Severity.Error);

    [Theory]
    [InlineData("echo(0.5beat, 2, transpose=1beat)")]
    [InlineData("echo(0.5beat, 2, transpose=1.5st)")]
    public void Another_unit_is_still_an_error(string echo) =>
        Assert.Contains(Check(echo), d => d.Severity == Severity.Error);
}
