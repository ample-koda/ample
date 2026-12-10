using System.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity.Tests;

/// <summary>M12 (the dry run of a dangerous action) and N2 (Save all makes a checkpoint): the shared plan model, its counts and sizes, and the checkpoint.</summary>
public sealed class DryRunTests
{
    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static string TempRoot() => Path.Combine(Path.GetTempPath(), "ample-dryrun-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void A_delete_lists_every_file_of_a_folder_with_its_size_and_the_folders_after_their_files()
    {
        string root = TempRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "samples", "kit"));
            Directory.CreateDirectory(Path.Combine(root, "empty"));
            File.WriteAllBytes(Path.Combine(root, "samples", "kick.wav"), new byte[10]);
            File.WriteAllBytes(Path.Combine(root, "samples", "kit", "snare.wav"), new byte[20]);
            File.WriteAllBytes(Path.Combine(root, "song.amplet"), new byte[5]);

            DryRunPlan plan = DryRunPlan.ForDelete(root, ["samples", "samples/kick.wav", "song.amplet", "empty"]);

            Assert.Equal(35, plan.Bytes);                                     // the file inside a chosen folder counts once
            Assert.Equal(3, plan.Items.Count(i => i.Action == "delete"));
            Assert.Equal(3, plan.Items.Count(i => i.Action == "delete folder"));   // samples, samples/kit and the empty folder
            Assert.True(plan.HasWork);
            int kit = plan.Items.ToList().FindIndex(i => i.Path == "samples/kit");
            int snare = plan.Items.ToList().FindIndex(i => i.Path == "samples/kit/snare.wav");
            Assert.True(snare < kit, "a folder comes after what is in it");
            Assert.Contains("3 files", plan.Summary, StringComparison.Ordinal);
            Assert.Equal(["Delete"], plan.Choices);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_delete_of_an_empty_folder_still_has_work()
    {
        string root = TempRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "empty"));
            DryRunPlan plan = DryRunPlan.ForDelete(root, ["empty"]);
            Assert.True(plan.HasWork);
            Assert.Equal("delete folder", Assert.Single(plan.Items).Action);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("a/../../outside.txt")]
    [InlineData("..\\outside.txt")]
    [InlineData(".ample/project.json")]
    [InlineData("./.ample/x")]
    [InlineData(".AMPLE/x")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("missing.txt")]
    public void A_delete_plan_refuses_a_path_that_leaves_the_project_or_does_not_exist(string relative)
    {
        string root = TempRoot();
        try
        {
            Directory.CreateDirectory(root);
            Assert.Throws<AmpleException>(() => DryRunPlan.ForDelete(root, [relative]));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_delete_plan_refuses_a_folder_with_a_link_inside_as_the_delete_does()
    {
        string root = TempRoot();
        string outside = TempRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "folder"));
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(outside, "private.txt"), "x");
            Assert.True(Ample.Audio.IO.Junction.TryCreate(Path.Combine(root, "folder", "away"), outside), "junction");

            AmpleException refused = Assert.Throws<AmpleException>(() => DryRunPlan.ForDelete(root, ["folder"]));
            Assert.Contains("link", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(Path.Combine(root, "folder", "away"));
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void A_song_clear_lists_the_takes_by_block_with_their_sizes()
    {
        StorageCleanPlan clean = new(["t1", "t2", "t3"], [], 3000, [], [new StorageLine("bass", 2, 2000), new StorageLine("drums", 1, 1000)], 0, 0, 0, [], 0, "f");
        DryRunPlan plan = DryRunPlan.ForSongClear("song.amplet", clean);
        Assert.Equal(2, plan.Count);
        Assert.Equal(3000, plan.Bytes);
        Assert.Equal("remove 2 takes", plan.Items[0].Action);
        Assert.Contains("3 takes", plan.Summary, StringComparison.Ordinal);
        Assert.Contains("2.9 KB", plan.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void A_move_with_lines_that_follow_offers_both_answers_and_lists_each_line()
    {
        RefactorPlan refactor = new([new PathEdit("song.amplet", 4, "  file a.wav", "  file samples/a.wav")], new Dictionary<string, string>());
        DryRunPlan plan = DryRunPlan.ForMove(TempRoot(), "Move a.wav into samples", [new ProjectMove("a.wav", "samples/a.wav", false, refactor)]);
        Assert.Equal(["Move and change the lines", "Move only the files"], plan.Choices);
        Assert.Contains(plan.Items, i => i.Path == "song.amplet:4" && i.Action.Contains("samples/a.wav", StringComparison.Ordinal));
        Assert.Contains(plan.Items, i => i.Path == "a.wav" && i.Action == "move to samples/a.wav");

        DryRunPlan plain = DryRunPlan.ForMove(TempRoot(), "Move a.wav into samples", [new ProjectMove("a.wav", "samples/a.wav", false, new RefactorPlan([], new Dictionary<string, string>()))]);
        Assert.Equal(["Move"], plain.Choices);
    }

    [Fact]
    public void A_restore_counts_the_lines_that_change()
    {
        DryRunPlan plan = DryRunPlan.ForRestore("song.amplet", "a\nb\nc", "a\nB\nc\nd", "ar-12 (before)");
        Assert.Contains("2 lines change", plan.Summary, StringComparison.Ordinal);
        Assert.Equal(["Restore"], plan.Choices);
        Assert.Equal(0, DryRunPlan.ChangedLines("x\r\ny", "x\ny"));
    }

    [Fact]
    public void The_totals_line_counts_every_item_and_the_known_sizes()
    {
        DryRunPlan plan = new("t", "s", [new DryRunItem("delete", "a", 1024), new DryRunItem("delete folder", "b", null)], [], ["Go"]);
        Assert.Equal("2 items, 1.0 KB", plan.TotalLine);
        Assert.Equal("1 item", new DryRunPlan("t", "s", [new DryRunItem("x", "a", null)], [], ["Go"]).TotalLine);
    }

    [Fact]
    public void The_checkpoint_name_has_the_time_and_at_most_three_files()
    {
        DateTimeOffset at = new(2026, 11, 27, 14, 5, 0, TimeSpan.Zero);
        Assert.Equal("Save all 14:05: song.amplet, a.lyr", SaveCheckpoint.Name(at, ["song.amplet", "lyrics/a.lyr"]));
        Assert.Equal("Save all 14:05: a, b, c +2", SaveCheckpoint.Name(at, ["a", "b", "c", "d", "e"]));
        Assert.Equal("Save all 14:05", SaveCheckpoint.Name(at, []));
    }

    [Fact]
    public async Task Save_all_makes_a_checkpoint_in_the_history_and_none_when_nothing_changed()
    {
        string folder = TempRoot();
        try
        {
            using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot()))
            {
                await File.WriteAllTextAsync(Path.Combine(session.ProjectRoot, "beat.amplet"), "composition \"b\" { ample 1  tempo 120 }\n");
                await session.CheckpointAsync("start");   // the first use of the history takes its own snapshot of what is there
                await File.WriteAllTextAsync(Path.Combine(session.ProjectRoot, "beat.amplet"), "composition \"b\" { ample 1  tempo 118 }\n");
                Assert.True(await session.CheckpointAsync("Save all 14:05: beat.amplet"));
                Assert.False(await session.CheckpointAsync("Save all 14:06: beat.amplet"));   // nothing changed since
                await File.WriteAllTextAsync(Path.Combine(session.ProjectRoot, "beat.amplet"), "composition \"b\" { ample 1  tempo 121 }\n");
                Assert.True(await session.CheckpointAsync("Save all 14:07: beat.amplet"));
            }

            Assert.True(File.Exists(Path.Combine(folder, "project", ".ample", "history.db")), "the web's history store");
        }
        finally
        {
            for (int attempt = 0; attempt < 50 && Directory.Exists(folder); attempt++)
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (IOException)
                {
                    await Task.Delay(100);
                }
                catch (UnauthorizedAccessException)
                {
                    await Task.Delay(100);
                }
            }
        }
    }
}
