using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// A new file is made only when there is none, and taken away only for who made it while no command wrote it and it is empty. Every command that changes a file
/// takes the lock of its path and ends the claim there, so the look and the removal cannot have a writer between them.
/// </summary>
public sealed class NewFilesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-newfiles-" + Guid.NewGuid().ToString("N"));
    private readonly CommandContext context;

    public NewFilesTests()
    {
        Directory.CreateDirectory(root);
        context = new CommandContext(new PhysicalFileSystem(), root, new FakeClock(new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero)));
    }

    public void Dispose()
    {
        NewFiles.WhileHeld = null;
        try { Directory.Delete(root, true); } catch (IOException) { }
    }

    private string Full(string path) => Path.Combine(root, path);

    private async Task<string> MadeAsync(string path)
    {
        NewFileCommand make = new(path);
        await make.ExecuteAsync(context, CancellationToken.None);
        return make.Created;
    }

    private async Task<string?> RemoveAsync(string path, string created)
    {
        try
        {
            await new RemoveNewFileCommand(path, created).ExecuteAsync(context, CancellationToken.None);
            return null;
        }
        catch (AmpleException refused) when (refused.DiagnosticCode == "AMP5280")
        {
            return refused.Message;
        }
    }

    [Fact]
    public async Task A_file_is_made_once_and_a_file_that_is_there_is_not_touched()
    {
        Assert.Equal(32, (await MadeAsync("a/new.txt")).Length);
        Assert.Equal(string.Empty, await File.ReadAllTextAsync(Full("a/new.txt")));
        await Assert.ThrowsAsync<AmpleException>(() => MadeAsync("a/new.txt"));
        await File.WriteAllTextAsync(Full("there.txt"), "somebody's");
        Assert.Equal("AMP5280", (await Assert.ThrowsAsync<AmpleException>(() => MadeAsync("there.txt"))).DiagnosticCode);
        Assert.Equal("somebody's", await File.ReadAllTextAsync(Full("there.txt")));
    }

    // a writer that does not go through a command (another program) between the lock and the making: the file system refuses the second making
    [Fact]
    public async Task A_file_that_appears_in_the_instant_of_the_making_is_not_emptied()
    {
        string full = Full("raced.txt");
        NewFiles.WhileHeld = path => { if (path == full) File.WriteAllText(full, "written by another program"); };
        Assert.Equal("AMP5280", (await Assert.ThrowsAsync<AmpleException>(() => MadeAsync("raced.txt"))).DiagnosticCode);
        Assert.Equal("written by another program", await File.ReadAllTextAsync(full));
    }

    [Fact]
    public async Task The_new_file_goes_for_its_word_only_and_only_while_it_is_empty()
    {
        string created = await MadeAsync("gone.txt");
        Assert.NotNull(await RemoveAsync("gone.txt", "another word"));
        Assert.NotNull(await RemoveAsync("gone.txt", string.Empty));
        await File.WriteAllTextAsync(Full("gone.txt"), "typed by another program");
        Assert.Equal("it has a text now", await RemoveAsync("gone.txt", created));
        await File.WriteAllTextAsync(Full("gone.txt"), string.Empty);
        Assert.Null(await RemoveAsync("gone.txt", created));
        Assert.False(File.Exists(Full("gone.txt")));
        Assert.NotNull(await RemoveAsync("gone.txt", created));   // not twice
    }

    // The record of a making or a removal that was refused is put back by every road there is (the command line restores any start record, the health page an
    // interrupted one; both run RestorePreImageCommand): the file that made it refuse is still there with its bytes.
    [Theory]
    [InlineData("new")]
    [InlineData("remove")]
    public async Task Putting_back_the_record_of_a_refused_command_leaves_the_file_of_somebody_else(string command)
    {
        Journal journal = await Journal.OpenAsync(context.Fs, context.Clock, root, "p");
        CommandBus bus = new(journal, context, "test");
        string created = await MadeAsync("own.txt");
        await File.WriteAllTextAsync(Full("own.txt"), "somebody's text");
        await File.WriteAllTextAsync(Full("there.txt"), "somebody's text");
        ICommand refused = command == "new" ? new NewFileCommand("there.txt") : new RemoveNewFileCommand("own.txt", created);
        string file = Full(command == "new" ? "there.txt" : "own.txt");
        await Assert.ThrowsAsync<AmpleException>(async () => await bus.ExecuteAsync(refused));
        IReadOnlyList<JournalRecord> all = await journal.ReadAllAsync();
        JournalRecord start = all.Single(r => r.Phase == "start");
        Assert.True(NewFiles.ChangedNothing(start, all));   // the command line refuses on this
        await bus.ExecuteAsync(new RestorePreImageCommand(start));   // and a road that does not ask still puts back what was really there
        Assert.Equal("somebody's text", await File.ReadAllTextAsync(file));
    }

    // the file appears after the record was written and before the making: the record says it was not there, and only the refusal of the road saves it
    [Fact]
    public async Task The_record_of_a_making_that_lost_the_race_is_not_put_back()
    {
        Journal journal = await Journal.OpenAsync(context.Fs, context.Clock, root, "p");
        CommandBus bus = new(journal, context, "test");
        string full = Full("raced.txt");
        NewFiles.WhileHeld = path => { if (path == full) File.WriteAllText(full, "written by another program"); };
        await Assert.ThrowsAsync<AmpleException>(async () => await bus.ExecuteAsync(new NewFileCommand("raced.txt")));
        IReadOnlyList<JournalRecord> all = await journal.ReadAllAsync();
        Assert.True(NewFiles.ChangedNothing(all.Single(r => r.Phase == "start"), all));
        JournalRecord write = new(9, string.Empty, default, "test", "file.write", "start", "other", "{\"path\":\"raced.txt\",\"length\":3}", null, null);
        Assert.False(NewFiles.ChangedNothing(write, all));   // an ordinary write is put back as before
    }

    public static TheoryData<string> Writers => ["write", "write empty", "import", "delete and make by hand", "move away and back", "move its folder", "restore"];

    // every command that changes a file ends the claim, also when the file is empty again afterwards
    [Theory]
    [MemberData(nameof(Writers))]
    public async Task Any_command_that_changes_the_file_ends_the_claim(string writer)
    {
        string created = await MadeAsync("dir/kept.txt"), full = Full("dir/kept.txt");
        CancellationToken none = CancellationToken.None;
        switch (writer)
        {
            case "write":
                await new WriteFileCommand("dir/kept.txt", "a text").ExecuteAsync(context, none);
                await File.WriteAllTextAsync(full, string.Empty);
                break;
            case "write empty":
                await new WriteFileCommand("dir/kept.txt", string.Empty).ExecuteAsync(context, none);
                break;
            case "import":
                await new ImportFileCommand("dir/kept.txt", []).ExecuteAsync(context, none);
                break;
            case "delete and make by hand":
                await new DeleteFileCommand("dir/kept.txt").ExecuteAsync(context, none);
                await File.WriteAllTextAsync(full, string.Empty);
                break;
            case "move away and back":
                await new MoveProjectPathCommand("dir/kept.txt", "dir/other.txt", false).ExecuteAsync(context, none);
                await new MoveProjectPathCommand("dir/other.txt", "dir/kept.txt", false).ExecuteAsync(context, none);
                break;
            case "move its folder":
                await new MoveProjectPathCommand("dir", "elsewhere", true).ExecuteAsync(context, none);
                Directory.Move(Full("elsewhere"), Full("dir"));
                break;
            default:
                string pre = JsonSerializer.Serialize(new { path = "dir/kept.txt", existed = true, text = string.Empty });
                await new RestorePreImageCommand(new JournalRecord(1, string.Empty, default, "test", "file.write", "start", "c", "{}", pre, null)).ExecuteAsync(context, none);
                break;
        }

        Assert.Equal("it was not made by this request, or was written since", await RemoveAsync("dir/kept.txt", created));
        Assert.True(File.Exists(full));
    }

    // The finding: the removal looked (the word fits, the file is empty), a write came, the removal deleted the text. Now the write waits for the lock of the
    // path, and whichever is first, the text of the writer is there at the end.
    [Theory]
    [InlineData("write")]
    [InlineData("import")]
    public async Task A_write_that_comes_while_the_file_is_taken_away_is_not_lost(string writer)
    {
        string created = await MadeAsync("raced.txt"), full = Full("raced.txt");
        Task? write = null;
        using ManualResetEventSlim looked = new();
        NewFiles.WhileHeld = path =>
        {
            if (path != full || write is not null) return;
            ICommand command = writer == "write" ? new WriteFileCommand("raced.txt", "a text") : new ImportFileCommand("raced.txt", "a text"u8.ToArray());
            write = Task.Run(async () => await command.ExecuteAsync(context, CancellationToken.None));
            Assert.False(write.Wait(300), "the write did not wait for the lock of the path");   // test-pattern-ok: a write without the lock ends long before this
        };
        Assert.Null(await RemoveAsync("raced.txt", created));
        await write!.WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Equal("a text", await File.ReadAllTextAsync(full));
    }

    // the other order: the write has the lock first; the removal then finds the claim ended
    [Fact]
    public async Task A_removal_that_comes_while_the_file_is_written_leaves_it()
    {
        string created = await MadeAsync("raced.txt"), full = Full("raced.txt");
        Task<string?>? removal = null;
        NewFiles.WhileHeld = path =>
        {
            if (path != full || removal is not null) return;
            removal = Task.Run(() => RemoveAsync("raced.txt", created));
            Assert.False(removal.Wait(300), "the removal did not wait for the lock of the path");   // test-pattern-ok: as above
        };
        await new WriteFileCommand("raced.txt", string.Empty).ExecuteAsync(context, CancellationToken.None);   // empty: only the claim can tell
        Assert.Equal("it was not made by this request, or was written since", await removal!.WaitAsync(TimeSpan.FromMinutes(1)));
        Assert.True(File.Exists(full));
    }

    [Fact]
    public async Task On_a_file_system_that_tells_case_apart_the_claim_is_of_the_one_file()
    {
        string created = await MadeAsync("notes.txt");
        bool apart = !File.Exists(Full("NOTES.txt"));
        if (apart) await File.WriteAllTextAsync(Full("NOTES.txt"), string.Empty);
        string? why = await RemoveAsync("NOTES.txt", created);
        if (apart)
        {
            Assert.NotNull(why);   // the word of notes.txt does not fit NOTES.txt
            Assert.True(File.Exists(Full("NOTES.txt")));
        }
        else
        {
            Assert.Null(why);   // one file under two spellings
        }
    }
}
