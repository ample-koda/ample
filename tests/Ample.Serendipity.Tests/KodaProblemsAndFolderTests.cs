using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Z16: Koda counts the problems the Error List shows.</summary>
public sealed class KodaProblemsTests
{
    [Fact]
    public void The_problems_that_are_given_are_the_ones_counted()
    {
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        AmpleDocument song = Parser.Parse("composition \"s\" { ample 1  tempo 100 }\n", spec);
        string Answer(IReadOnlyList<Diagnostic>? problems)
        {
            KodaLocalAnswer answer = KodaExplain.Local(new KodaSubject("s.amplet", string.Empty, string.Empty), song, spec, problems)!;
            return answer.Text + answer.More;
        }

        Diagnostic extra = new("AMP9999", Severity.Error, 1, 1, 2, "x", string.Empty, null, null);
        Assert.NotEqual(Answer([]), Answer([extra, extra, extra]));
    }
}
