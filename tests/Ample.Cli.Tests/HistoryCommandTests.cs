namespace Ample.Cli.Tests;

public sealed class HistoryCommandTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-cli-hist-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static (int Code, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        int code = CliApplication.Run(args, output);
        return (code, output.ToString());
    }

    [Fact]
    public void A_session_like_the_design_works_end_to_end()
    {
        string p = Path.Combine(folder, "song");
        Assert.Equal(0, Run("new", p).Code);
        File.WriteAllText(Path.Combine(p, "song.amplet"), "v1");
        Assert.Equal(0, Run("checkpoint", "-m", "first", "--project", p).Code);
        Assert.Contains("Working on: garage", Run("history", "--project", p).Output, StringComparison.Ordinal);

        (int code, string text) = Run("fork", "idea", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains("Branch idea created", text, StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(p, "song.amplet"), "v2");
        (code, text) = Run("go", "studio", "--project", p);
        Assert.Equal(0, code);
        Assert.Equal("v1", File.ReadAllText(Path.Combine(p, "song.amplet")));

        (code, text) = Run("peek", "garage", "--file", "song.amplet", "--project", p);
        Assert.Equal("v2", text.Trim());

        (code, text) = Run("promote", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains("1 change(s)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("only on studio", text, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(p, "song.amplet"), "v3");
        text = Run("promote", "--project", p).Output;
        Assert.Contains("only on studio: changes that are not in a checkpoint yet", text, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(p, "song.amplet"), "v1");
        Assert.Contains("Promoted", Run("promote", "--yes", "--project", p).Output, StringComparison.Ordinal);

        Assert.Equal(0, Run("tag", "v1", "--reason", "release", "--project", p).Code);
        Assert.Equal(1, Run("tag", "v1", "--reason", "again", "--project", p).Code);

        (code, text) = Run("drop", "idea", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains("Dry run only", text, StringComparison.Ordinal);
        (code, text) = Run("drop", "idea", "--accept", "drop idea", "--reason", "not needed", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains("tombstone", text, StringComparison.Ordinal);
        Assert.Equal(1, Run("drop", "studio", "--project", p).Code);
        Assert.Contains("Dry run only", Run("cleanup", "--project", p).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_branch_is_merged_block_by_block()
    {
        string p = Path.Combine(folder, "merged"), song = Path.Combine(p, "song.amplet");
        Assert.Equal(0, Run("new", p).Code);
        void Checkpoint(int a, int b, string name)
        {
            File.WriteAllText(song, Song(a, b));
            Assert.Equal(0, Run("checkpoint", "-m", name, "--project", p).Code);
        }

        Checkpoint(1, 1, "start");
        Assert.Equal(0, Run("fork", "idea", "--project", p).Code);
        Checkpoint(2, 1, "mine");
        Assert.Equal(0, Run("go", "idea", "--project", p).Code);
        Checkpoint(3, 4, "theirs");
        Assert.Equal(0, Run("go", "garage", "--project", p).Code);

        (int code, string text) = Run("merge", "idea", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains("changed  b  (song.amplet)", text, StringComparison.Ordinal);
        Assert.Contains("a  (song.amplet): choose with --take or --keep", text, StringComparison.Ordinal);
        Assert.Equal(Song(2, 1), File.ReadAllText(song));
        (code, text) = Run("merge", "idea", "--yes", "--project", p);
        Assert.Equal(1, code);
        Assert.Contains("Nothing was merged: 1 to choose.", text, StringComparison.Ordinal);
        Assert.Equal(1, Run("merge", "idea", "--take", "b", "--yes", "--project", p).Code);   // only idea changed it
        Assert.Equal(Song(2, 1), File.ReadAllText(song));
        (code, text) = Run("merge", "idea", "--take", "a", "--yes", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains("Merged idea into garage", text, StringComparison.Ordinal);
        Assert.Equal(Song(3, 4), File.ReadAllText(song));
        Assert.Contains("garage has everything of idea already.", Run("merge", "idea", "--project", p).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_merge_reads_each_side_with_its_own_components_and_the_rules_of_the_project()
    {
        string p = Path.Combine(folder, "components-merged"), component = Path.Combine(p, "components", "up.amplec"), other = Path.Combine(p, "other.amplet");
        Assert.Equal(0, Run("new", p).Code);
        Directory.CreateDirectory(Path.GetDirectoryName(component)!);
        void Checkpoint(string name) => Assert.Equal(0, Run("checkpoint", "-m", name, "--project", p).Code);
        File.WriteAllText(component, Up);
        File.WriteAllText(other, Song(1, 1));
        Checkpoint("start");
        Assert.Equal(0, Run("fork", "idea", "--project", p).Code);
        File.WriteAllText(other, Song(1, 1).Replace("synth a", "import \"components/up.amplec\"\n\nsynth a", StringComparison.Ordinal));
        Checkpoint("garage uses the component");
        Assert.Equal(0, Run("go", "idea", "--project", p).Code);
        File.Delete(component);
        Checkpoint("idea has it no more");
        Assert.Equal(0, Run("go", "garage", "--project", p).Code);

        (int code, string text) = Run("merge", "idea", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains("removed  components/up.amplec", text, StringComparison.Ordinal);
        Assert.Contains("error    other.amplet: ", text, StringComparison.Ordinal);   // it is still on the disk: only the merged state lacks it
        Assert.Contains("up.amplec", text[text.IndexOf("error    ", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.True(File.Exists(component));

        // Pins: with --yes alone the merge was made though the merged song had an error that neither branch had, and the command ended with 0
        (code, text) = Run("merge", "idea", "--yes", "--project", p);
        Assert.Equal(1, code);
        Assert.Contains("error    other.amplet: ", text, StringComparison.Ordinal);
        Assert.Contains("Nothing was merged: the merged song has 1 new error. Repair them on one of the branches, or merge with --with-errors.", text, StringComparison.Ordinal);
        Assert.True(File.Exists(component));
        Assert.Equal(0, Run("merge", "idea", "--with-errors", "--project", p).Code);   // without --yes it stays a preview
        Assert.True(File.Exists(component));

        (code, text) = Run("merge", "idea", "--yes", "--with-errors", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains("error    other.amplet: ", text, StringComparison.Ordinal);
        Assert.Contains("Merged idea into garage: ", text, StringComparison.Ordinal);
        Assert.False(File.Exists(component));
        Assert.Contains("import \"components/up.amplec\"", File.ReadAllText(other), StringComparison.Ordinal);   // the song still asks for the file that is gone
    }

    private const string Up = """
        ample 1
        component koda.notes.up version 1.0.0 current {
          id "demo.koda.test.up"
          input source: Notes
          output notes: Notes
          process {
            emit source |> transpose(12)
          }
        }
        """;

    private static string Song(int a, int b) =>
        "composition \"s\" { ample 4  tempo 120  master-seed 1 }\n\n" + Synth("a", a) + Synth("b", b);

    private static string Synth(string name, int octave) => $"synth {name} at 1 for 1 {{\n  notes C{octave}:1/4\n}}\n\n";
}
