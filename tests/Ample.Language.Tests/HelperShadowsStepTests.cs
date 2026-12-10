namespace Ample.Language.Tests;

/// <summary>
/// A helper of the song wins over a built-in note step with its name, in every ample version, and the song is warned (AMP2112). A step added later
/// (voicing, #2085) must not take over a helper that was there first: watch-it-think called its own voicing(0) and broke on main.
/// </summary>
public sealed class HelperShadowsStepTests
{
    private const string Theme = "1:0:1:60:100 1:1:1:62:100";

    public static TheoryData<string> StepNames => [.. NotePipeline.BuiltinStepNames.Order(StringComparer.Ordinal)];

    // the helper reads no step, so it cannot call itself; it gives the theme back, which no built-in step gives for (2) with nothing piped in
    private static string HelperNamed(string name) => $"helper {name}(Int n) -> Notes {{\n  return theme.notes\n}}";

    private static PipeResult Run(string expr, string helper)
    {
        List<PipeIssue> bad = [];
        PipeValue theme = new() { Events = NotePipeline.ReadNotes(Theme, bad), Span = 2 * NotePipeline.Beat };
        List<HelperIssue> issues = [];
        NotePipeline.Context context = new()
        {
            Tempo = "120",
            MasterSeed = 7,
            Helpers = NotePipeline.HelperTable.Build([(helper, 0)], issues),
            Source = name => name == "theme" ? new NotePipeline.SourceInfo(theme, "test:theme", null) : new NotePipeline.SourceInfo(null, null, "none"),
        };
        Assert.All(issues, i => Assert.True(i.Issue.Id is "helper-shadows-step" or "helper-naming", i.Issue.Id + ": " + i.Issue.Message));
        return NotePipeline.Evaluate(expr, context);
    }

    private static string Errors(IEnumerable<PipeIssue> errors) => string.Join(" | ", errors.Select(e => e.Id + ": " + e.Message));

    [Theory]
    [MemberData(nameof(StepNames))]
    public void A_helper_with_the_name_of_a_built_in_step_is_the_one_that_runs(string name)
    {
        PipeResult alone = Run($"{name}(2)", HelperNamed(name));
        Assert.True(alone.Errors.Count == 0, Errors(alone.Errors));
        Assert.Equal(Theme, alone.Notes);
        // also as the argument of a step (the outer step is another one than the helper)
        string outer = name.Equals("concat", StringComparison.OrdinalIgnoreCase) ? "merge" : "concat";
        PipeResult inside = Run($"theme.notes |> {outer}({name}(2))", HelperNamed(name));
        Assert.True(inside.Errors.Count == 0, Errors(inside.Errors));
        Assert.Equal(4, inside.Notes!.Split(' ').Length);
    }

    [Theory]
    [MemberData(nameof(StepNames))]
    public void A_song_with_such_a_helper_builds_in_ample_1_and_2_and_is_warned(string name)
    {
        foreach (int version in new[] { 1, 2 })
        {
            string song = $"composition \"x\" {{ ample {version}  tempo 120  master-seed 1 }}\n\n" + HelperNamed(name)
                + $"\n\nmidi-clip theme at 1 for 1 {{\n  notes \"{Theme}\"\n}}\n\nmidi-clip up at 2 for 1 {{\n  notes {name}(2)\n}}\n";
            AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
            Diagnostic[] errors = [.. doc.Diagnostics.Where(d => d.Severity == Severity.Error)];
            Assert.True(errors.Length == 0, $"ample {version}: " + string.Join(" | ", errors.Select(d => d.Code + " " + d.Message)));
            Diagnostic warned = Assert.Single(doc.Diagnostics, d => d.Code == "AMP2112");
            Assert.Equal(Severity.Warning, warned.Severity);
            Assert.Contains($"built-in step {name.ToLowerInvariant()}", warned.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_helper_with_another_name_is_not_warned()
    {
        AmpleDocument doc = Parser.Parse("composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\n" + HelperNamed("padVoicing")
            + $"\n\nmidi-clip theme at 1 for 1 {{\n  notes \"{Theme}\"\n}}\n\nmidi-clip up at 2 for 1 {{\n  notes padVoicing(2)\n}}\n", Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2112");
    }

    [Fact]
    public void Migrating_leaves_a_call_of_a_helper_named_like_a_step_alone()
    {
        // KeepStepRestrike writes ties=restrike into the strum steps of an ample 1 pipeline; a helper called strum is not that step
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n\n" + HelperNamed("strum")
            + "\n\nmidi-clip theme at 1 for 1 {\n  notes \"1:0:2:60:100;tie=1\"\n}\n\nmidi-clip up at 2 for 1 {\n  notes strum(2)\n}\n";
        string migrated = AmpleMigration.Plan(song, Corpus.Spec).Text;
        Assert.Contains("notes strum(2)\n", migrated, StringComparison.Ordinal);
        Assert.DoesNotContain("ties=restrike", migrated, StringComparison.Ordinal);
    }
}
