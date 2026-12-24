using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>A proposal says that a file is removed only when it is certain that the file is gone. A listing that missed a file is no proof of that.</summary>
public sealed class AiProposalReliableTests : IAsyncLifetime
{
    private readonly string top = Directory.CreateTempSubdirectory("ample-proposal-").FullName;
    private readonly List<string> links = [];
    private ProjectSession session = null!;
    private AiTask task = null!;

    public async Task InitializeAsync()
    {
        string project = Path.Combine(top, "live");
        using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), project, "p", null, CancellationToken.None))
        {
            _ = made;
        }

        session = await ProjectSession.OpenAsync(new ServerOptions(project, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(top, "library")), new EventBus(), CancellationToken.None);
        task = new()
        {
            Request = new AiTaskRequest("modify-file", "file", "x", "song.amplet", "song.amplet", null, null, null, null),
            Workspace = Path.Combine(top, "work"),
            SkipBuildRequested = true,
        };
        foreach (string rel in new[] { "keep.txt", "map/part.txt" })
        {
            string full = Path.Combine(task.ProjectDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "mine\n");
            task.Baseline[rel] = "mine\n";
        }
    }

    public async Task DisposeAsync()
    {
        TaskFiles.BeforeUse = null;
        await session.DisposeAsync();
        links.ForEach(Directory.Delete);   // the link itself: what it leads to stays
        Directory.Delete(top, recursive: true);
    }

    private string Mine(string rel) => Path.Combine(task.ProjectDir, rel);

    [Fact]
    public async Task A_file_and_a_folder_that_are_really_removed_are_deletions()
    {
        File.Delete(Mine("keep.txt"));
        Directory.Delete(Mine("map"), recursive: true);
        await session.Ai.BuildProposalAsync(task);
        Assert.Equal(["keep.txt", "map/part.txt"], task.Changes.Where(c => c.Status == "deleted").Select(c => c.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_folder_that_became_a_link_deletes_nothing()
    {
        string outside = Path.Combine(top, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "part.txt"), "theirs\n");
        Directory.Delete(Mine("map"), recursive: true);
        if (OperatingSystem.IsWindows()) Assert.True(Junction.TryCreate(Mine("map"), outside));
        else Directory.CreateSymbolicLink(Mine("map"), outside);
        links.Add(Mine("map"));

        await session.Ai.BuildProposalAsync(task);
        Assert.Empty(task.Changes);
        Assert.Contains(task.Log, l => l.Text.Contains("map/part.txt", StringComparison.Ordinal));   // and it is said
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_text_that_became_too_large_or_binary_is_left_as_it_was_and_not_deleted(bool large)
    {
        if (large) File.WriteAllText(Mine("keep.txt"), new string('x', 2_000_001));
        else File.WriteAllBytes(Mine("keep.txt"), [65, 0, 66]);
        await session.Ai.BuildProposalAsync(task);
        Assert.Empty(task.Changes);
        Assert.Contains(task.Log, l => l.Text.Contains("keep.txt", StringComparison.Ordinal));
    }

    [WindowsFact("a file that another program holds")]
    public async Task A_file_that_another_program_holds_is_no_deletion()
    {
        using (new FileStream(Mine("keep.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Contains(TaskFiles.ProjectFiles(task), f => Path.GetFileName(f) == "keep.txt");
            Exception? ex = await Record.ExceptionAsync(() => session.Ai.BuildProposalAsync(task));
            Assert.DoesNotContain(task.Changes, c => c.Status == "deleted");
            Assert.True(ex is AmpleException { DiagnosticCode: "AMP5458" }, "the proposal says that it could not be read: " + ex);
        }

        await session.Ai.BuildProposalAsync(task);
        Assert.Empty(task.Changes);
    }

    [Fact]
    public async Task A_file_whose_name_only_changed_its_case_is_never_lost()
    {
        File.Move(Mine("keep.txt"), Mine("Keep.txt"));
        await session.Ai.BuildProposalAsync(task);
        if (OperatingSystem.IsWindows()) Assert.Empty(task.Changes);
        else if (OperatingSystem.IsLinux()) Assert.Equal(["added Keep.txt", "deleted keep.txt"], task.Changes.Select(c => c.Status + " " + c.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_file_over_its_limit_is_refused_before_it_is_read_and_one_at_the_limit_is_given()
    {
        File.WriteAllBytes(Mine("sound.wav"), new byte[1000]);
        Assert.Equal(1000, TaskFiles.ReadBytes(task, Mine("sound.wav"), max: 1000).Length);
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.ReadBytes(task, Mine("sound.wav"), max: 999)).DiagnosticCode);

        Large("big.wav", TaskFiles.MaxFileBytes + 1);
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.ReadBytes(task, Mine("big.wav"))).DiagnosticCode);
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.Copy(task, Mine("big.wav"))).DiagnosticCode);
        Assert.Empty(Directory.EnumerateDirectories(top, "*.private"));   // nothing of the refused copy stays
    }

    [Fact]
    public void A_file_that_grows_while_it_is_read_stops_at_the_limit()
    {
        string file = Path.Combine(top, "grows.bin");
        File.WriteAllBytes(file, new byte[10]);
        using FileStream input = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using Growing output = new(file);
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.CopyBounded(input, output, "grows.bin", max: 1_000_000)).DiagnosticCode);
        Assert.InRange(output.Length, 10, 1_000_000);

        input.Position = 0;
        using Growing again = new(file);
        TaskFiles.Budget budget = new(new FileInfo(file).Length);
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.CopyBounded(input, again, "grows.bin", budget: budget)).DiagnosticCode);
    }

    [Fact]
    public void A_copy_of_the_proposal_is_refused_when_its_files_are_too_large_together()
    {
        for (int i = 0; i < 3; i++) Large($"part{i}.bin", TaskFiles.MaxFileBytes);   // each may pass, together they are 600 MB
        TaskFiles.Budget budget = new(TaskFiles.MaxCopyBytes);
        AmpleException? refused = null;
        for (int i = 0; i < 3 && refused is null; i++)
        {
            using FileStream input = TaskFiles.Open(task, Mine($"part{i}.bin"));
            refused = Record.Exception(() => TaskFiles.CopyBounded(input, Stream.Null, $"part{i}.bin", budget: budget)) as AmpleException;
            Assert.Equal(i == 2, refused is not null);
        }

        Assert.Equal("AMP5458", refused!.DiagnosticCode);
        Large("over.bin", TaskFiles.MaxFileBytes + 1);
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.Snapshot(task)).DiagnosticCode);   // said, not left out
        Assert.Empty(Directory.EnumerateDirectories(top, "*.private"));
    }

    [Fact]
    public async Task The_texts_of_a_proposal_have_a_limit_together_and_going_over_it_removes_nothing()
    {
        string text = new('x', (int)TaskFiles.MaxTextBytes);
        for (long made = 0, i = 0; made <= TaskFiles.MaxProposalBytes; made += text.Length, i++) File.WriteAllText(Mine($"text{i}.txt"), text);
        Assert.Equal("AMP5458", (await Assert.ThrowsAsync<AmpleException>(() => session.Ai.BuildProposalAsync(task))).DiagnosticCode);
        Assert.Empty(task.Changes);
    }

    [Fact]
    public void A_copy_that_stops_halfway_leaves_no_half_file_in_the_project()
    {
        File.WriteAllBytes(Mine("sound.wav"), new byte[1000]);
        string to = Path.Combine(top, "live", "sound.wav");
        Assert.Throws<AmpleException>(() => AiService.CopyOut(task, "sound.wav", to, new TaskFiles.Budget(999)));
        Assert.False(File.Exists(to));
        AiService.CopyOut(task, "sound.wav", to, new TaskFiles.Budget(1000));
        Assert.Equal(1000, new FileInfo(to).Length);
        Assert.Throws<IOException>(() => AiService.CopyOut(task, "sound.wav", to, new TaskFiles.Budget(1000)));
        Assert.Equal(1000, new FileInfo(to).Length);   // a file that was there is not ours to remove
    }

    private void Large(string name, long bytes)
    {
        using FileStream file = new(Mine(name), FileMode.CreateNew, FileAccess.Write);
        file.SetLength(bytes);
    }

    // while the first file is copied into it, that file grows at the other end
    private sealed class Growing(string file) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            base.Write(buffer, offset, count);
            using FileStream more = new(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            more.Write(new byte[count * 2]);
        }
    }
}
