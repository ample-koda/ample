using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// A merge or a promote that stops half way: the branch and what it remembers of the other one never go on without the working files, or the next checkpoint would take the
/// work of the other branch out while the history says that it is in.
/// </summary>
public sealed class HistoryMergeFailureTests
{
    private const string Head = "composition \"s\" { ample 4  tempo 120  master-seed 1 }\n\n";
    private static readonly string SpecFolder = Path.Combine(RepoRoot.Folder, "spec");

    private static readonly SpecData Spec = SpecData.FromFiles(Directory.GetFiles(SpecFolder, "*.json", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(SpecFolder, f).Replace('\\', '/'), File.ReadAllText));

    private static readonly Dictionary<string, string?> Merged = new() { ["song.amplet"] = Song(2, 3), ["notes.txt"] = "of idea", ["old.txt"] = null, ["modules/gone.module"] = null };

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_change_that_stops_at_any_file_moves_no_branch_and_the_next_try_brings_everything(bool promote, bool cancelled)
    {
        int stopped = 0;
        for (int step = 1; ; step++)
        {
            FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
            using HistoryRig r = await PartedAsync(files, promote);
            Dictionary<string, string?> before = State(r);
            string head = r.History.LineOf(r.History.CurrentLine).Head;
            using CancellationTokenSource stop = new();
            int at = files.Operations + step;
            if (cancelled) files.Before = n => { if (n == at) stop.Cancel(); };
            else files.FailAt = at;
            Exception? failed = await Record.ExceptionAsync(() => RunAsync(r, promote, stop.Token));
            files.FailAt = 0;
            files.Before = null;
            if (failed is null)
            {
                await IsDoneAsync(r);
                break;   // every place where it can stop was tried
            }

            stopped++;
            if (r.History.LineOf(r.History.CurrentLine).Head == head)
            {
                Assert.Equal(before, State(r));
                Assert.DoesNotContain(r.History.AllNodes(), n => n.OtherId is not null);
                await RunAsync(r, promote, CancellationToken.None);
            }

            await IsDoneAsync(r);   // also when it stopped after the last step: then the branch and the files went on together
        }

        Assert.True(stopped >= 3, $"It stopped only {stopped} times.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_history_that_cannot_be_written_gives_the_files_back(bool promote)
    {
        using HistoryRig r = await PartedAsync(new PhysicalFileSystem(), promote);
        Dictionary<string, string?> before = State(r);
        int nodes = r.History.AllNodes().Count;
        Change(r, "DROP TABLE h_node_merges");   // the checkpoint can be written, what it was merged from cannot
        await Assert.ThrowsAnyAsync<Exception>(() => RunAsync(r, promote, CancellationToken.None));
        Assert.Equal(before, State(r));
        Assert.Equal(nodes, r.History.AllNodes().Count);   // no half of it stays: not the checkpoint, not that it was merged
        Change(r, "CREATE TABLE h_node_merges (node_id TEXT PRIMARY KEY REFERENCES h_nodes(node_id), other_id TEXT NOT NULL)");
        await RunAsync(r, promote, CancellationToken.None);
        await IsDoneAsync(r);
    }

    // The transaction of the history does not hold the files, so a program that is killed leaves some of them new. What a person finds then: unsaved changes on their branch, each file
    // whole, and no branch that moved. Everything of before is in the head, and the next try (or a checkpoint first, and then the next try) brings all of the other branch.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_program_that_is_killed_after_any_file_loses_nothing_and_the_next_try_brings_everything(bool promote, bool checkpointFirst)
    {
        int killed = 0;
        for (int written = 0; ; written++)
        {
            FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
            using HistoryRig r = await PartedAsync(files, promote);
            Dictionary<string, string?> before = State(r);
            string line = r.History.CurrentLine, head = r.History.LineOf(line).Head;
            int last = files.Operations + written;
            files.Before = n => { if (n > last) throw new IOException("killed"); };   // nothing works any more from here, putting back neither
            bool history = false;
            if (await Record.ExceptionAsync(() => RunAsync(r, promote, CancellationToken.None)) is null) history = true;
            files.Before = null;
            if (history)
            {
                await IsDoneAsync(r);
                break;   // it was killed after every file
            }

            killed++;
            HistoryService next = await r.ReopenAsync();
            Assert.Equal(line, next.CurrentLine);
            Assert.Equal(head, next.LineOf(line).Head);
            Assert.DoesNotContain(next.AllNodes(), n => n.OtherId is not null);
            Dictionary<string, string?> found = State(r);
            Assert.All(found, f => Assert.True(f.Value == before[f.Key] || f.Value == Merged[f.Key], $"{f.Key} is neither the old nor the new one: {f.Value}"));
            Assert.Equal(found.Any(f => f.Value != before[f.Key]), await next.IsDirtyAsync());
            IReadOnlyDictionary<string, string> kept = await next.PeekAsync(head);
            Assert.All(before, f => Assert.Equal(f.Value, kept.GetValueOrDefault(f.Key)));
            if (checkpointFirst && await next.IsDirtyAsync()) await next.CheckpointAsync("what I found");
            await RunAsync(next, promote, CancellationToken.None);
            await IsDoneAsync(r);
        }

        Assert.True(killed >= 4, $"It was killed only {killed} times.");
    }

    // all files are there and only the history is not: the last moment at which it can be killed
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_program_that_ended_between_the_files_and_the_history_is_merged_again_without_loss(bool promote)
    {
        using HistoryRig r = await PartedAsync(new PhysicalFileSystem(), promote);
        foreach ((string path, string? text) in Merged)
        {
            if (text is null) File.Delete(Path.Combine(r.Root, path));
            else r.Write(path, text);
        }

        await RunAsync(await r.ReopenAsync(), promote, CancellationToken.None);
        await IsDoneAsync(r);
    }

    // Pins: a merge or a promote that the program died in left the files half moved, and nothing said so at the next open: only the health page listed a record number
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_that_the_program_died_in_is_named_at_the_next_open(bool promote)
    {
        FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
        using HistoryRig r = await PartedAsync(files, promote);
        string copy = Path.Combine(Path.GetDirectoryName(r.Root)!, "after-the-cut");
        int at = files.Operations + 2;
        // AMPLE Redux as a power cut at this moment leaves it on the disk (the lock of the running program is not a part of that)
        files.Before = n => { if (n == at) Copy(Path.Combine(r.Root, ".ample", "blackbox"), Path.Combine(copy, ".ample", "blackbox")); };
        await RunAsync(r, promote, CancellationToken.None);
        files.Before = null;
        Assert.Empty(HistoryCutOff.Of(await r.Journal.FindInterruptedAsync(), _ => false));   // here it ended

        PhysicalFileSystem fs = new();
        using Journal after = await Journal.OpenAsync(fs, r.Clock, copy, "p");
        IReadOnlyList<InterruptedCommand> interrupted = await after.FindInterruptedAsync();
        CutOffChange cut = Assert.Single(HistoryCutOff.Of(interrupted, _ => false));
        Assert.Equal(promote ? ("promote", "garage", "studio") : ("merge", "idea", "garage"), (cut.Kind, cut.From, cut.To));
        string which = promote ? "The promote of garage into studio" : "The merge of idea into garage";
        Assert.Equal(which + " on 2 October was cut off. No checkpoint was made. The folder may hold a part of it.", cut.Said("2 October"));

        // the person has seen it: it is said once
        await new CommandBus(after, new CommandContext(fs, copy, r.Clock), "test").ResolveAsync(interrupted.Single(i => i.Start.Seq == cut.Seq), "seen");
        Assert.Empty(HistoryCutOff.Of(await after.FindInterruptedAsync(), _ => false));
    }

    [Fact]
    public async Task A_change_that_failed_with_an_error_is_not_one_that_was_cut_off()
    {
        FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
        using HistoryRig r = await PartedAsync(files, promote: false);
        files.FailAt = files.Operations + 2;
        Assert.NotNull(await Record.ExceptionAsync(() => RunAsync(r, promote: false, CancellationToken.None)));
        files.FailAt = 0;
        Assert.Empty(HistoryCutOff.Of(await r.Journal.FindInterruptedAsync(), _ => false));   // it said so and put the files back
    }

    [Fact]
    public void A_record_that_does_not_name_its_branches_is_still_named()
    {
        JournalRecord start = new(7, string.Empty, DateTimeOffset.UnixEpoch, "test", "history.merge", "start", "c", "not json", null, null);
        CutOffChange cut = Assert.Single(HistoryCutOff.Of([new InterruptedCommand(start), new InterruptedCommand(start with { Seq = 8, Kind = "file.write" })], _ => false));
        Assert.Equal("A merge was cut off. No checkpoint was made. The folder may hold a part of it.", cut.Said(string.Empty));
    }

    private static void Copy(string from, string to)
    {
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static Task RunAsync(HistoryRig r, bool promote, CancellationToken cancellationToken) => RunAsync(r.History, promote, cancellationToken);

    private static async Task RunAsync(HistoryService history, bool promote, CancellationToken cancellationToken)
    {
        if (promote)
        {
            await history.PromoteAsync(cancellationToken: cancellationToken);
            return;
        }

        ProjectMerge merge = ProjectMerge.Of(await history.ReadMergeAsync("idea", cancellationToken), (text, _) => Parser.Parse(text, Spec));
        Assert.Empty(merge.Choices);
        await history.MergeAsync(merge.Sides, merge.Files(new HashSet<MergeChoice>()), cancellationToken);
    }

    private static async Task IsDoneAsync(HistoryRig r)
    {
        Assert.Equal(Merged, State(r));
        Assert.False(await r.History.IsDirtyAsync());
        Assert.NotNull(r.History.AllNodes().Single(n => n.NodeId == r.History.LineOf(r.History.CurrentLine).Head).OtherId);
    }

    private static Dictionary<string, string?> State(HistoryRig r) => Merged.Keys.ToDictionary(p => p, r.Read);

    // a merge: idea changed b, brought notes.txt and removed old.txt, garage changed a; a promote: garage has all of it and studio, the open branch, has none
    private static async Task<HistoryRig> PartedAsync(IFileSystem files, bool promote)
    {
        HistoryRig r = await HistoryRig.CreateAsync(files, ("song.amplet", Song(1, 1)), ("old.txt", "old"), ("modules/gone.module", "gone"));
        if (!promote)
        {
            await r.History.ForkAsync("idea");
            r.Write("song.amplet", Song(2, 1));
            await r.History.CheckpointAsync("mine");
            await r.History.GoAsync("idea");
        }

        r.Write("song.amplet", promote ? Song(2, 3) : Song(1, 3));
        r.Write("notes.txt", "of idea");
        File.Delete(Path.Combine(r.Root, "old.txt"));
        File.Delete(Path.Combine(r.Root, "modules", "gone.module"));
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync(promote ? "studio" : "garage");
        return r;
    }

    private static void Change(HistoryRig r, string sql)
    {
        using SqliteConnection c = new($"Data Source={Path.Combine(r.Root, ".ample", "history.db")};Pooling=False");
        c.Open();
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string Song(int a, int b) => Head + Synth("a", a) + Synth("b", b);

    private static string Synth(string name, int octave) => $"synth {name} at 1 for 1 {{\n  notes C{octave}:1/4\n}}\n\n";
}
