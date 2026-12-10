using System.IO;
using System.Windows;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>R3 leftovers: the ghosts of a draft, where they go, the inline summary and the choice bubble of a question with numbered options.</summary>
public sealed class KodaDraftTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private const string Now = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n\nsynth lead {\n  notes 1:0:1:60:96\n}\n";

    private const string Proposed = Now + "\nreverb space {\n  from lead.audio -> audio\n}\n\nsynth pad {\n  notes 1:0:1:64:96\n}\n";

    [Fact]
    public void The_ghosts_are_the_blocks_the_draft_adds_with_what_they_read()
    {
        IReadOnlyList<KodaGhost> ghosts = KodaDraft.AddedBlocks(Parse(Now), Parse(Proposed));
        Assert.Equal(["space", "pad"], ghosts.Select(g => g.Name));
        Assert.Equal(["lead"], ghosts[0].From);
        Assert.Empty(KodaDraft.AddedBlocks(Parse(Now), Parse(Now)));
    }

    [Fact]
    public void A_ghost_hangs_next_to_the_block_it_reads_and_the_others_go_to_the_right()
    {
        Dictionary<string, Rect> cards = new(StringComparer.Ordinal) { ["lead"] = new Rect(100, 50, 160, 60), ["far"] = new Rect(600, 40, 160, 60) };
        KodaGhost[] ghosts = [new("reverb", "a", ["lead"]), new("delay", "b", ["lead"]), new("synth", "c", [])];
        IReadOnlyList<KodaGhostSpot> spots = KodaDraft.Spots(ghosts, cards, 160);
        Assert.Equal((320.0, 50.0, "lead"), (spots[0].X, spots[0].Y, spots[0].Anchor));
        Assert.Equal((320.0, 130.0), (spots[1].X, spots[1].Y));   // stacked under the first
        Assert.Equal((820.0, 40.0, (string?)null), (spots[2].X, spots[2].Y, spots[2].Anchor));
    }

    [Theory]
    [InlineData("Which feel do you want?\n1. Slower\n2. Louder\n3. Darker", "Which feel do you want?", 3)]
    [InlineData("Do you want:\n1) a pad?\n2) a lead", "", 0)]                    // the question has no question mark before the options
    [InlineData("Shall I?\n1. Yes", "", 0)]                                      // one option is no choice
    [InlineData("Which one?\n1. A\n3. C", "", 0)]                                // the numbers must follow each other
    [InlineData("Which one?\n1. **Bold**\n2. Plain\n\nThat is all.", "Which one?", 2)]
    [InlineData("It is a bass.", "", 0)]
    public void A_question_with_numbered_options_is_a_choice(string answer, string question, int options)
    {
        (string Question, IReadOnlyList<string> Options)? found = KodaDraft.Choices(answer);
        Assert.Equal(options, found?.Options.Count ?? 0);
        if (options > 0) Assert.Equal(question, found!.Value.Question);
        if (answer.Contains("**Bold**", StringComparison.Ordinal)) Assert.Equal("Bold", found!.Value.Options[0]);
    }

    [Fact]
    public void The_inline_bar_counts_the_lines_and_the_new_blocks()
    {
        Assert.Equal("Koda suggests 8 lines changed, 2 new blocks.", KodaDraft.InlineSummary(Now, Proposed, 2));
        Assert.Equal("Koda suggests 1 line changed.", KodaDraft.InlineSummary("a\nb", "a\nc", 0));
    }

    [Fact]
    public void A_proposed_change_carries_its_whole_text_for_the_draft()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-kodadraft-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "project"));
            File.WriteAllText(Path.Combine(root, "project", "song.amplet"), Now);
            AssistantWorkspace space = AssistantWorkspace.Create(Path.Combine(root, "project"), Path.Combine(root, "work"));
            File.WriteAllText(Path.Combine(space.CopyRoot, "song.amplet"), Proposed);
            Assert.Equal(Proposed, Assert.Single(space.Changes()).Text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
