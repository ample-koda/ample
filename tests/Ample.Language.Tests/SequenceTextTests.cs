using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>An edit of a sequence writes the lines it changes and leaves every other line as the person wrote it.</summary>
public sealed class SequenceTextTests
{
    /// <summary>Every shared case of an edit, on the same sequence with blank lines between its lines: they all stay, and the lines in between are the ones of the case.</summary>
    [Fact]
    public void Every_edit_keeps_the_blank_lines_of_the_sequence()
    {
        SongEditContext context = new(Corpus.Spec, t => Parser.Parse(t, Corpus.Spec), () => new ParseOptions());
        int checkedCases = 0;
        foreach (SongEditVector v in SongEditVector.All().Where(v => v.File == "sequence.json" && v.Op.GetProperty("type").GetString() != "seq.tidy" && v.Expected is not null))
        {
            string airy = Airy(v.Text);
            if (Blank(airy) == Blank(v.Text)) continue;
            SongEditResult plain = SongEdits.Run(v.Text, v.Op, context), spaced = SongEdits.Run(airy, v.Op, context);
            Assert.True(spaced.Ok, v.Name + ": " + spaced.Error);
            Assert.Equal(Written(plain.Text!), Written(spaced.Text!));
            Assert.True(Blank(airy) == Blank(spaced.Text!), $"{v.Name}: {Blank(airy)} blank lines became {Blank(spaced.Text!)}");
            checkedCases++;
        }

        Assert.True(checkedCases > 80, $"only {checkedCases} cases");
    }

    /// <summary>A line that is not part of the edit keeps its spaces, its tabs and its place, whatever the order the file is written in.</summary>
    [Fact]
    public void An_edit_of_one_step_changes_one_line()
    {
        const string text = "\n# mine\n\nsequencer 1\nplaylist\n  section  Intro at=1   for=2\n  clip a   at=1 for=1\npattern a\n\tkick   x...x...x...x...\n\nchannel   kick drum  sample=\"a b.wav\"";
        SongEditResult made = SequenceEdits.ToggleStep(text, "a", "kick", 0, 1);
        Assert.Equal(text.Replace("kick   x...", "kick   xx..", StringComparison.Ordinal), made.Text);
    }

    private static string[] Written(string text) => [.. text.Split('\n').Where(l => l.Trim().Length > 0)];

    private static int Blank(string text) => text.Split('\n').Count(l => l.Trim().Length == 0);

    // a blank line above every line that no comment stands on
    private static string Airy(string text)
    {
        List<string> lines = [];
        foreach (string line in text.Split('\n'))
        {
            if (lines.Count > 0 && !lines[^1].TrimStart().StartsWith('#')) lines.Add(string.Empty);
            lines.Add(line);
        }

        return string.Join('\n', lines);
    }
}
