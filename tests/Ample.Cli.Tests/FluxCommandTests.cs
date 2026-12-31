namespace Ample.Cli.Tests;

/// <summary><c>ample flux</c> is a second way to the commands of the history, not a second history: both ways do the same to the same project.</summary>
public sealed class FluxCommandTests : IDisposable
{
    private static readonly string[] Verbs = ["history", "checkpoint", "tag", "fork", "go", "peek", "merge", "promote", "drop", "cleanup"];
    private readonly string folder = Directory.CreateTempSubdirectory("ample-cli-flux-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static (int Code, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        int code = CliApplication.Run(args, output);
        return (code, output.ToString());
    }

    [Fact]
    public void The_help_names_Flux_its_line_and_every_command()
    {
        (int code, string help) = Run("flux", "--help");
        Assert.Equal(0, code);
        Assert.Contains("AMPLE FLUX — Try anything, keep everything.", help, StringComparison.Ordinal);
        Assert.All(Verbs.Append("status"), verb => Assert.Contains($"  {verb}", help, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_command_is_still_there_without_flux_and_says_the_same_about_itself()
    {
        foreach (string verb in Verbs)
        {
            (int plainCode, string plain) = Run(verb, "--help");
            (int fluxCode, string flux) = Run("flux", verb, "--help");
            Assert.Equal(0, plainCode);
            Assert.Equal(0, fluxCode);
            Assert.Equal(Told(plain), Told(flux));
        }

        // what the command says of itself: everything but the line that names the way to it
        static string Told(string help) => string.Join('\n', help.ReplaceLineEndings("\n").Split('\n').Where(l => !l.Contains("[options]", StringComparison.Ordinal)
            && !l.TrimStart().StartsWith("Ample", StringComparison.Ordinal) && !l.TrimStart().StartsWith("ample", StringComparison.Ordinal)));
    }

    [Fact]
    public void Both_ways_work_on_the_same_history()
    {
        string p = Path.Combine(folder, "song");
        Assert.Equal(0, Run("new", p).Code);
        File.WriteAllText(Path.Combine(p, "song.amplet"), "v1");
        Assert.Equal(0, Run("flux", "checkpoint", "-m", "first", "--project", p).Code);
        Assert.Contains("first", Run("history", "--project", p).Output, StringComparison.Ordinal);
        Assert.Equal(Run("history", "--project", p).Output, Run("flux", "history", "--project", p).Output);

        Assert.Equal(0, Run("fork", "idea", "--project", p).Code);
        Assert.Contains("idea", Run("flux", "history", "--project", p).Output, StringComparison.Ordinal);
    }

    // Review of #3672, point 4: every command is run under flux, not only asked for its help: go, peek, promote, tag and merge had no run of their own.
    [Fact]
    public void Every_command_does_its_work_under_flux()
    {
        string p = Path.Combine(folder, "song");
        string song = Path.Combine(p, "song.amplet");
        Assert.Equal(0, Run("new", p).Code);
        File.WriteAllText(song, "v1");
        Assert.Equal(0, Run("flux", "checkpoint", "-m", "first", "--project", p).Code);
        Assert.Contains("Branch idea created", Run("flux", "fork", "idea", "--project", p).Output, StringComparison.Ordinal);

        File.WriteAllText(song, "v2");
        Assert.Equal(0, Run("flux", "go", "studio", "--project", p).Code);
        Assert.Equal("v1", File.ReadAllText(song));
        Assert.Equal("v2", Run("flux", "peek", "garage", "--file", "song.amplet", "--project", p).Output.Trim());

        Assert.Contains("1 change(s)", Run("flux", "promote", "--project", p).Output, StringComparison.Ordinal);
        Assert.Contains("Promoted", Run("flux", "promote", "--yes", "--project", p).Output, StringComparison.Ordinal);
        Assert.Equal(0, Run("flux", "tag", "v1", "--reason", "release", "--project", p).Code);
        Assert.Equal(1, Run("flux", "tag", "v1", "--reason", "again", "--project", p).Code);

        Assert.Equal(0, Run("flux", "go", "idea", "--project", p).Code);
        File.WriteAllText(song, "v1 and more");
        Assert.Equal(0, Run("flux", "checkpoint", "-m", "more", "--project", p).Code);
        Assert.Equal(0, Run("flux", "go", "garage", "--project", p).Code);
        Assert.Equal(0, Run("flux", "merge", "idea", "--with-errors", "--yes", "--project", p).Code);
        Assert.Contains("v1 and more", File.ReadAllText(song), StringComparison.Ordinal);   // what idea added is in garage now
        Assert.Contains("garage has everything of idea already.", Run("flux", "merge", "idea", "--project", p).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Status_says_the_branch_the_newest_checkpoint_and_whether_there_is_unkept_work()
    {
        string p = Path.Combine(folder, "song");
        Assert.Equal(0, Run("new", p).Code);
        File.WriteAllText(Path.Combine(p, "song.amplet"), "v1");
        Assert.Equal(0, Run("flux", "checkpoint", "-m", "first", "--project", p).Code);

        (int code, string text) = Run("flux", "status", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains("Working on: garage", text, StringComparison.Ordinal);
        Assert.Contains("first", text, StringComparison.Ordinal);
        Assert.Contains("Changes without a checkpoint: no", text, StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(p, "song.amplet"), "v2");
        Assert.Contains("Changes without a checkpoint: yes", Run("flux", "status", "--project", p).Output, StringComparison.Ordinal);
        Assert.Equal("v2", File.ReadAllText(Path.Combine(p, "song.amplet")));   // status only reads
    }

    // Review of #3672, point 2: "status only reads" was claimed with one file. Every file is looked at here, with its size and time, in a project that has a
    // history and in one that has none yet (no database, no lock file may be made by asking).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Status_changes_no_file_and_makes_none(bool withHistory)
    {
        string p = Path.Combine(folder, "song");
        Assert.Equal(0, Run("new", p).Code);
        File.WriteAllText(Path.Combine(p, "song.amplet"), "v1");
        if (withHistory) Assert.Equal(0, Run("flux", "checkpoint", "-m", "first", "--project", p).Code);
        Assert.Equal(withHistory, Directory.EnumerateFiles(p, "history.db*", SearchOption.AllDirectories).Any());   // a new project has no history before its first act
        File.WriteAllText(Path.Combine(p, "song.amplet"), "v2");   // unkept work, so the comparison with the checkpoint runs too

        string[] before = Snapshot(p);
        (int code, string text) = Run("flux", "status", "--project", p);
        Assert.Equal(0, code);
        Assert.Contains(withHistory ? "Changes without a checkpoint: yes" : "No history yet: this project has no checkpoint.", text, StringComparison.Ordinal);
        // The one thing that a read leaves: the two companions that SQLite makes beside a database in WAL mode when a connection opens it (an empty -wal and
        // its shared index); a connection that may only read cannot take them away, the next one that writes does. No lock file, no database, no record.
        string[] made = [.. Snapshot(p).Except(before)];
        Assert.All(made, f => Assert.Matches(@"^\.ample[\\/]history\.db-(wal 0|shm \d+) ", f));
        Assert.Empty(before.Except(Snapshot(p)));   // nothing that was there changed or went
        if (!withHistory) Assert.Empty(made);

        // Every file with its size and time, and every folder by its name. Not the time of a folder: SQLite makes its shared index (history.db-shm, -wal)
        // beside a database in WAL mode for the length of a read and takes it away again, which moves the time of .ample and nothing else.
        static string[] Snapshot(string root) => [.. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => File.Exists(f) ? $"{Path.GetRelativePath(root, f)} {new FileInfo(f).Length} {File.GetLastWriteTimeUtc(f):O}" : Path.GetRelativePath(root, f) + "/")];
    }

    // Bob's reading of #3672: a history that cannot be read was always called "to complete or repair", also when the reason was another one.
    [Fact]
    public void Status_says_the_real_reason_when_the_history_cannot_be_read()
    {
        string p = Path.Combine(folder, "song");
        Assert.Equal(0, Run("new", p).Code);
        Assert.Equal(0, Run("flux", "checkpoint", "-m", "first", "--project", p).Code);
        string db = Path.Combine(p, ".ample", "history.db");
        foreach (string beside in new[] { db + "-wal", db + "-shm" }) File.Delete(beside);
        File.WriteAllBytes(db, [.. Enumerable.Repeat((byte)'x', 4096)]);   // no database any more

        (int code, string text) = Run("flux", "status", "--project", p);

        Assert.Equal(1, code);
        Assert.Matches(@"could not be read \([^()]*[^.) ]\)\. Nothing was changed\.", text);   // one sentence that ends itself, whatever the database said
        Assert.Contains("not a database", text, StringComparison.Ordinal);   // what SQLite said
        Assert.DoesNotContain("completes it", text, StringComparison.Ordinal);
        Assert.Equal(4096, new FileInfo(db).Length);
    }

    [Fact]
    public void A_dangerous_act_keeps_its_dry_run_under_flux()
    {
        string p = Path.Combine(folder, "song");
        Assert.Equal(0, Run("new", p).Code);
        File.WriteAllText(Path.Combine(p, "song.amplet"), "v1");
        Assert.Equal(0, Run("flux", "checkpoint", "-m", "first", "--project", p).Code);
        Assert.Equal(0, Run("flux", "fork", "idea", "--project", p).Code);

        Assert.Contains("Dry run only", Run("flux", "drop", "idea", "--project", p).Output, StringComparison.Ordinal);
        Assert.Contains("Dry run only", Run("flux", "cleanup", "--project", p).Output, StringComparison.Ordinal);
        Assert.Contains("idea", Run("history", "--project", p).Output, StringComparison.Ordinal);   // nothing was dropped
        Assert.DoesNotContain("(dropped)", Run("history", "--project", p).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Outside_a_project_flux_fails_as_the_plain_command_does()
    {
        string empty = Path.Combine(folder, "empty");
        Directory.CreateDirectory(empty);
        (int plainCode, string plain) = Run("history", "--project", empty);
        (int fluxCode, string flux) = Run("flux", "status", "--project", empty);
        Assert.Equal(1, plainCode);
        Assert.Equal(1, fluxCode);
        Assert.Contains("AMP5210", plain, StringComparison.Ordinal);
        Assert.Contains("AMP5210", flux, StringComparison.Ordinal);
    }
}
