namespace Ample.Language.Tests;

/// <summary>NT18 part 2: what a pipeline makes and which step made every note, as the piano rolls show it.</summary>
public sealed class NoteWhyTests
{
    private const string Song = "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n\n"
        + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100 1:2:1:62:100\"\n}\n\n"
        + "midi-clip b at 1 for 1 {\n  notes a.notes\n    |> echo(0.5beat, 2)\n}\n";

    [Fact]
    public void A_pipeline_gives_its_notes_and_the_step_of_every_note()
    {
        (string Text, IReadOnlyList<string> Steps) made = NoteBake.Made(Song, Corpus.Spec, "b", new ParseOptions())!.Value;
        int count = made.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        Assert.Equal(count, made.Steps.Count);
        Assert.Contains(made.Steps, s => s.StartsWith("echo#", StringComparison.Ordinal));
        Assert.Contains(made.Steps, s => s.Length == 0);   // the source notes: no step says anything
        Assert.Null(NoteBake.Made(Song, Corpus.Spec, "a", new ParseOptions()));   // plain notes are no pipeline
    }

    [Fact]
    public void The_hover_tip_names_the_note_and_its_step()
    {
        string[] steps = [string.Empty, "echo#1"];
        Assert.Equal("E3 · made by echo#1", NoteBake.WhyTip(steps, 1, "E3"));
        Assert.Equal("C3 · from the source (no step changed it)", NoteBake.WhyTip(steps, 0, "C3"));
        Assert.Null(NoteBake.WhyTip(null, 0, "C3"));
        Assert.Null(NoteBake.WhyTip(steps, 2, "C3"));
    }

    [Fact]
    public void The_status_names_the_step_of_one_selected_note()
    {
        string[] steps = [string.Empty, "echo#2"];
        Assert.Equal("This note was made by echo#2.", NoteBake.WhyText(steps, [1]));
        Assert.Equal("This note comes from the source: no step changed it.", NoteBake.WhyText(steps, [0]));
        Assert.StartsWith("What the pipeline makes", NoteBake.WhyText(steps, [0, 1]), StringComparison.Ordinal);
        Assert.StartsWith("What the pipeline makes", NoteBake.WhyText(steps, [5]), StringComparison.Ordinal);
    }
}
