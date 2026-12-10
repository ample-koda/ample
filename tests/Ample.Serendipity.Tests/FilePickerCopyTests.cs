using System.IO;
using Ample.Audio.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The copy of a file from outside that the file picker of a parameter makes (Z7): the upload folder of its kind, overwrite or keep both when the name is taken,
/// and every refusal of a place outside the project.
/// </summary>
public sealed class FilePickerCopyTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 11, 26, 12, 34, 56, DateTimeKind.Utc);
    private readonly PhysicalFileSystem fs = new();
    private readonly string root = Directory.CreateTempSubdirectory("ample-pick-").FullName;
    private readonly string outside = Directory.CreateTempSubdirectory("ample-pick-out-").FullName;
    private readonly FileKindInfo midi = FileKinds.KindOf("a.mid")!;

    public void Dispose()
    {
        // a junction is taken away on its own first: a recursive delete of a tree with a junction in it fails on Windows (it tries to unmount it as a
        // volume mount point), and the test then failed in its cleanup although the refusal it checks was right (Z27)
        string link = Path.Combine(root, "assets", "midi");
        if (Directory.Exists(link) && new DirectoryInfo(link).LinkTarget is not null) Directory.Delete(link);
        foreach (string folder in new[] { root, outside })
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private string Outside(string name, string text)
    {
        string path = Path.Combine(outside, name);
        File.WriteAllText(path, text);
        return path;
    }

    private string InProject(string relative, string text)
    {
        string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task A_free_name_is_copied_without_a_question()
    {
        string source = Outside("My Song!.MID", "new");
        bool asked = false;
        (string? project, string? problem) = await FilePickerCopy.CopyAsync(fs, root, source, midi, _ =>
        {
            asked = true;
            return CopyChoice.Cancel;
        }, Noon);
        Assert.Null(problem);
        Assert.Equal("assets/midi/My-Song.mid", project);
        Assert.False(asked);
        Assert.Equal("new", File.ReadAllText(Path.Combine(root, "assets", "midi", "My-Song.mid")));
    }

    [Fact]
    public async Task Keep_both_gives_a_free_name_with_the_time_in_it_and_keeps_the_old_file()
    {
        string old = InProject("assets/midi/beat.mid", "old");
        (string? project, _) = await FilePickerCopy.CopyAsync(fs, root, Outside("beat.mid", "new"), midi, _ => CopyChoice.KeepBoth, Noon);
        Assert.Equal("assets/midi/beat-20261126-123456.mid", project);
        Assert.Equal("old", File.ReadAllText(old));
        Assert.Equal("new", File.ReadAllText(Path.Combine(root, "assets", "midi", "beat-20261126-123456.mid")));
    }

    [Fact]
    public void Keep_both_counts_on_when_the_name_with_the_time_is_taken_too()
    {
        InProject("assets/midi/beat.mid", "old");
        InProject("assets/midi/beat-20261126-123456.mid", "second");
        InProject("assets/midi/beat-20261126-123456-2.mid", "third");
        CopyPlan plan = FilePickerCopy.Plan(fs, root, midi, "beat.mid")!;
        Assert.True(plan.Taken);
        CopyPlan free = FilePickerCopy.KeepBoth(fs, root, plan, Noon)!;
        Assert.Equal("assets/midi/beat-20261126-123456-3.mid", free.Relative);
        Assert.False(free.Taken);
    }

    [Fact]
    public async Task Overwrite_replaces_the_file_of_that_name_and_only_after_the_choice()
    {
        string old = InProject("assets/midi/beat.mid", "old");
        (string? project, _) = await FilePickerCopy.CopyAsync(fs, root, Outside("beat.mid", "new"), midi, _ => CopyChoice.Overwrite, Noon);
        Assert.Equal("assets/midi/beat.mid", project);
        Assert.Equal("new", File.ReadAllText(old));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(old)!));
    }

    [Fact]
    public async Task Cancel_copies_nothing_and_gives_no_problem()
    {
        string old = InProject("assets/midi/beat.mid", "old");
        (string? project, string? problem) = await FilePickerCopy.CopyAsync(fs, root, Outside("beat.mid", "new"), midi, _ => CopyChoice.Cancel, Noon);
        Assert.Null(project);
        Assert.Null(problem);
        Assert.Equal("old", File.ReadAllText(old));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(old)!));
    }

    [Fact]
    public void A_keep_both_or_free_name_is_never_written_over_when_a_file_appears_in_between()
    {
        CopyPlan plan = FilePickerCopy.Plan(fs, root, midi, "beat.mid")!;
        Assert.False(plan.Taken);
        InProject("assets/midi/beat.mid", "appeared");
        Assert.ThrowsAny<IOException>(() => FilePickerCopy.Copy(fs, root, Outside("beat.mid", "new"), plan, overwrite: false));
        Assert.Equal("appeared", File.ReadAllText(Path.Combine(root, "assets", "midi", "beat.mid")));
    }

    [Theory]
    [InlineData(@"..\..\evil.mid")]
    [InlineData("../../evil.mid")]
    [InlineData(@"C:\Windows\evil.mid")]
    [InlineData("/etc/evil.mid")]
    [InlineData("./../evil.MID")]
    public void A_name_with_a_path_in_it_stays_in_the_upload_folder(string fileName)
    {
        CopyPlan plan = FilePickerCopy.Plan(fs, root, midi, fileName)!;
        Assert.StartsWith("assets/midi/", plan.Relative, StringComparison.Ordinal);
        Assert.Equal("assets/midi/evil.mid", plan.Relative);
        Assert.StartsWith(root, plan.Full, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("a.exe")]
    [InlineData("song.amplet")]
    [InlineData("noextension")]
    public void A_file_of_another_kind_is_refused(string fileName) => Assert.Null(FilePickerCopy.Plan(fs, root, midi, fileName));

    [Fact]
    public void A_folder_with_the_name_is_refused_and_not_replaced()
    {
        Directory.CreateDirectory(Path.Combine(root, "assets", "midi", "beat.mid"));
        Assert.Null(FilePickerCopy.Plan(fs, root, midi, "beat.mid"));
    }

    [Fact]
    public void A_plan_whose_place_changed_is_refused_at_the_write()
    {
        CopyPlan forged = new("assets/midi/beat.mid", Path.Combine(outside, "beat.mid"), false);   // a full path that is not where the project path resolves
        Assert.ThrowsAny<IOException>(() => FilePickerCopy.Copy(fs, root, Outside("x.mid", "new"), forged, overwrite: true));
        Assert.False(File.Exists(Path.Combine(outside, "beat.mid")));
        CopyPlan escaping = new("../beat.mid", Path.Combine(root, "..", "beat.mid"), false);
        Assert.ThrowsAny<IOException>(() => FilePickerCopy.Copy(fs, root, Outside("y.mid", "new"), escaping, overwrite: true));
    }

    [Fact]
    public void A_keep_both_name_in_the_private_folder_or_outside_is_refused()
    {
        Assert.Null(FilePickerCopy.KeepBoth(fs, root, new CopyPlan(".ample/x.mid", Path.Combine(root, ".ample", "x.mid"), true), Noon));
        Assert.Null(FilePickerCopy.KeepBoth(fs, root, new CopyPlan("../x.mid", Path.Combine(root, "..", "x.mid"), true), Noon));
        Assert.Null(FilePickerCopy.KeepBoth(fs, root, new CopyPlan(".AMPLE/x.mid", Path.Combine(root, ".AMPLE", "x.mid"), true), Noon));
    }

    [Fact]
    public async Task An_upload_folder_that_is_a_junction_out_of_the_project_is_refused()
    {
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        if (!FileKindsTests.MakeJunction(Path.Combine(root, "assets", "midi"), outside)) return;   // no pwsh here: nothing to check
        Assert.Null(FilePickerCopy.Plan(fs, root, midi, "beat.mid"));
        (string? project, string? problem) = await FilePickerCopy.CopyAsync(fs, root, Path.Combine(root, "..", "none.mid"), midi, _ => CopyChoice.Overwrite, Noon);
        Assert.Null(project);
        Assert.NotNull(problem);
        Assert.Empty(Directory.GetFiles(outside));
    }

    [Fact]
    public void The_question_names_the_file_and_both_sizes()
    {
        string text = FilePickerCopy.Question(new CopyPlan("assets/midi/beat.mid", Path.Combine(root, "beat.mid"), true), 12, 34);
        Assert.Contains("assets/midi/beat.mid", text, StringComparison.Ordinal);
        Assert.Contains("12", text, StringComparison.Ordinal);
        Assert.Contains("34", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, CopyChoice.Overwrite)]
    [InlineData(1, CopyChoice.KeepBoth)]
    [InlineData(2, CopyChoice.Cancel)]
    [InlineData(-1, CopyChoice.Cancel)]
    public void The_answers_map_to_the_choices_and_closing_cancels(int answer, CopyChoice expected)
    {
        Assert.Equal(expected, FilePickerCopy.ChoiceOf(answer));
        Assert.Equal("Cancel", FilePickerCopy.Answers[^1]);   // the safe answer is last (ChoiceDialog gives it when the window is closed)
    }
}
