using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Storage.Backup;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// A project can come from somebody else with its history, its black box or as an archive (security finding 220). None of the three writes into the folder of git or the private
/// folder, in any spelling, and what is refused leaves the project as it was. A person's own backup keeps its .git.
/// </summary>
public sealed class HistoryPlacesTests
{
    private const string Evil = "#!/bin/sh\necho owned\n";

    // a revision that says that the text of a file belongs at another place, as a history that was made by hand can say it
    private static async Task ForgeAsync(HistoryRig rig, string path)
    {
        rig.Write("evil.amplet", Evil);
        rig.Write("song.amplet", "changed\n");
        NodeInfo node = await rig.History.CheckpointAsync("evil") ?? throw new InvalidOperationException("nothing was saved");
        Dictionary<string, string> files = new() { ["song.amplet"] = node.Files["song.amplet"], [path] = node.Files["evil.amplet"] };
        File.Delete(Path.Combine(rig.Root, "evil.amplet"));
        rig.Write("song.amplet", "one\n");
        await rig.History.CheckpointAsync("back");
        using SqliteConnection db = new($"Data Source={Path.Combine(rig.Root, ".ample", "history.db")};Pooling=False");
        db.Open();
        using SqliteCommand add = db.CreateCommand();
        add.CommandText = "INSERT INTO h_nodes (node_id, parent_id, kind, message, at, files_json) VALUES ('forged', NULL, 'checkpoint', 'm', '2026-10-02T09:00:00Z', $f);"
            + "INSERT INTO h_lines (name, kind, head, created_at) VALUES ('evil', 'work', 'forged', '2026-10-02T09:00:00Z');";
        add.Parameters.AddWithValue("$f", JsonSerializer.Serialize(files));
        add.ExecuteNonQuery();
    }

    [Theory]
    [InlineData(".ample/plugin-settings.json")]
    [InlineData(".ample/project.json")]
    [InlineData("./.ample/ai/memory/project.md")]
    [InlineData("a/../.AMPLE/tool.json")]
    [InlineData("sub/.ample/project.json")]
    public async Task A_revision_that_names_the_private_folder_is_refused_and_nothing_changes(string path)
    {
        using HistoryRig rig = await HistoryRig.CreateAsync(("song.amplet", "one\n"));
        await ForgeAsync(rig, path);
        string? before = rig.Read(path);
        string line = rig.History.CurrentLine;
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(async () => await rig.History.GoAsync("evil"));
        Assert.Equal("AMP5202", refused.DiagnosticCode);
        Assert.Equal("one\n", rig.Read("song.amplet"));
        Assert.Equal(before, rig.Read(path));
        Assert.Equal(line, rig.History.CurrentLine);
    }

    [Theory]
    [InlineData(".git/hooks/post-checkout")]
    [InlineData(".git/config")]
    [InlineData("./.git/config")]
    [InlineData("a/../.GIT/config")]
    [InlineData("sub/.git/hooks/pre-commit")]
    public async Task A_revision_never_writes_into_the_folder_of_git(string path)
    {
        using HistoryRig rig = await HistoryRig.CreateAsync(("song.amplet", "one\n"), (".git/config", "[core]\n"));
        await ForgeAsync(rig, path);
        await rig.History.GoAsync("evil");
        Assert.Equal("changed\n", rig.Read("song.amplet"));   // the sources of the revision are put back
        Assert.Equal("[core]\n", rig.Read(".git/config"));
        string[] written = [.. Directory.GetFiles(rig.Root, "*", SearchOption.AllDirectories).Where(f => !f.Contains(Path.Combine(".ample", "data"), StringComparison.Ordinal))
            .Where(f => new FileInfo(f).Length == Evil.Length && File.ReadAllText(f) == Evil)];
        Assert.Empty(written);
    }

    [Fact]
    public async Task A_file_of_git_with_the_name_of_a_source_is_not_part_of_the_history_and_going_back_leaves_it()
    {
        using HistoryRig rig = await HistoryRig.CreateAsync(("song.amplet", "one\n"));
        await rig.History.ForkAsync("other");
        rig.Write(".git/refs/heads/song.amplet", "0123\n");
        rig.Write("song.amplet", "two\n");
        NodeInfo node = await rig.History.CheckpointAsync("two") ?? throw new InvalidOperationException("nothing was saved");
        Assert.Equal(["song.amplet"], node.Files.Keys);
        await rig.History.GoAsync("other");
        Assert.Equal("one\n", rig.Read("song.amplet"));
        Assert.Equal("0123\n", rig.Read(".git/refs/heads/song.amplet"));
    }

    [Theory]
    [InlineData(".git/hooks/post-checkout")]
    [InlineData(".Git/config")]
    [InlineData("sub/.git/config")]
    [InlineData(".ample/tool.json")]
    [InlineData("./.ample/project.json")]
    public async Task A_command_of_the_black_box_is_refused_there(string path)
    {
        using HistoryRig rig = await HistoryRig.CreateAsync(("song.amplet", "one\n"));
        string? before = rig.Read(path);
        CommandBus bus = new(rig.Journal, rig.Context, "test");
        Assert.Equal("AMP5202", (await Assert.ThrowsAsync<AmpleException>(async () => await bus.ExecuteAsync(new WriteFileCommand(path, Evil)))).DiagnosticCode);
        Assert.Equal("AMP5202", (await Assert.ThrowsAsync<AmpleException>(async () => await bus.ExecuteAsync(new ImportFileCommand(path, [1])))).DiagnosticCode);
        Assert.Equal(before, rig.Read(path));
    }

    [Fact]
    public async Task What_the_black_box_kept_of_a_received_project_is_not_put_back_into_git()
    {
        using HistoryRig rig = await HistoryRig.CreateAsync(("song.amplet", "one\n"));
        string pre = JsonSerializer.Serialize(new { path = ".git/hooks/post-checkout", existed = true, text = Evil });
        JournalRecord record = await rig.Journal.AppendAsync("a", "file.write", "start", Guid.NewGuid().ToString(), "{}", pre);
        CommandBus bus = new(rig.Journal, rig.Context, "test");
        Assert.Equal("AMP5202", (await Assert.ThrowsAsync<AmpleException>(async () => await bus.ExecuteAsync(new RestorePreImageCommand(record)))).DiagnosticCode);
        Assert.Null(rig.Read(".git/hooks/post-checkout"));
    }

    [UnixFact]
    public async Task A_link_into_the_folder_of_git_is_refused_too()
    {
        using HistoryRig rig = await HistoryRig.CreateAsync(("song.amplet", "one\n"), (".git/hooks/keep", "x"));
        Directory.CreateSymbolicLink(Path.Combine(rig.Root, "notes"), Path.Combine(rig.Root, ".git", "hooks"));
        CommandBus bus = new(rig.Journal, rig.Context, "test");
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(async () => await bus.ExecuteAsync(new WriteFileCommand("notes/post-checkout", Evil)));
        Assert.Equal("AMP5202", refused.DiagnosticCode);
        Assert.Null(rig.Read(".git/hooks/post-checkout"));
    }

    [Fact]
    public async Task An_archive_that_was_received_gives_no_git_folder_and_a_backup_of_your_own_does()
    {
        using HistoryRig rig = await HistoryRig.CreateAsync(("song.amplet", "one\n"), (".git/config", "[core]\n"), ("sub/.git/hooks/pre-commit", Evil));
        ProjectManifest m = ProjectFile.Parse(File.ReadAllText(Path.Combine(rig.Root, ".ample", "project.json")));
        string work = Directory.CreateTempSubdirectory("ample-places-").FullName;
        try
        {
            string archive = Path.Combine(work, "p.ample");
            Archive.Export(rig.Root, m.Id, m.Name, archive, true, rig.Clock);
            string imported = Path.Combine(work, "imported");
            Archive.Import(archive, imported, newId: true);
            Assert.Equal("one\n", File.ReadAllText(Path.Combine(imported, "song.amplet")));
            Assert.Empty(Directory.GetDirectories(imported, ".git", SearchOption.AllDirectories));

            BackupStore store = new(Path.Combine(work, "target"), rig.Clock);
            BackupReport report = store.Create(rig.Root, m.Id, m.Name);
            string restored = Path.Combine(work, "restored");
            store.RestoreToFolder(report.Id, restored);
            Assert.Equal("[core]\n", File.ReadAllText(Path.Combine(restored, ".git", "config")));
            Assert.Equal(Evil, File.ReadAllText(Path.Combine(restored, "sub", ".git", "hooks", "pre-commit")));
        }
        finally
        {
            Directory.Delete(work, true);
        }
    }
}
