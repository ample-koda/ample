using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>When a command that stopped half way cannot put the files back either, the error names the files that are not as they were.</summary>
public sealed class HistoryPutBackTests
{
    private static readonly Dictionary<string, string> Before = new() { ["song.amplet"] = "one", ["notes.txt"] = "of one", ["old.amplet"] = "old" };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_that_cannot_be_put_back_is_named(bool restore)
    {
        int told = 0;
        for (int written = 1; ; written++)
        {
            FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
            using HistoryRig r = await HistoryRig.CreateAsync(files, ("song.amplet", "one"), ("notes.txt", "of one"), ("old.amplet", "old"));
            string first = r.History.LineOf("garage").Head;
            await r.History.ForkAsync("sketch");
            await r.History.GoAsync("sketch");
            r.Write("song.amplet", "two");
            r.Write("notes.txt", "of two");
            File.Delete(Path.Combine(r.Root, "old.amplet"));
            await r.History.CheckpointAsync("theirs");
            await r.History.GoAsync("garage");
            if (restore)
            {
                r.Write("song.amplet", "two");
                r.Write("notes.txt", "of two");
                File.Delete(Path.Combine(r.Root, "old.amplet"));
                await r.History.CheckpointAsync("second");
            }

            Dictionary<string, string?> before = State(r);
            int last = files.Operations + written;
            files.Before = n => { if (n > last) throw new IOException("no more writing"); };   // neither the command nor the putting back
            Exception? failed = await Record.ExceptionAsync(() => restore ? r.History.RestoreRevisionAsync(first).AsTask() : r.History.GoAsync("sketch").AsTask());
            files.Before = null;
            if (failed is null) break;

            string[] other = [.. State(r).Where(f => f.Value != before[f.Key]).Select(f => f.Key)];
            if (other.Length == 0) continue;
            told++;
            AmpleException ample = Assert.IsType<AmpleException>(failed);
            Assert.Equal("AMP5248", ample.DiagnosticCode);
            Assert.All(other, path => Assert.Contains(path, ample.Message, StringComparison.Ordinal));
            Assert.All(Before.Keys.Except(other), path => Assert.DoesNotContain(path, ample.Message, StringComparison.Ordinal));
            Assert.IsType<IOException>(ample.InnerException);   // what stopped it first
        }

        Assert.True(told >= 2, $"It left a mixture only {told} times.");
    }

    // an editor saves between the write of the command and the failure: that save is the newest thing there is, and it stays
    [Fact]
    public async Task A_file_that_was_saved_by_something_else_meanwhile_is_left_as_saved_and_named()
    {
        FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
        using HistoryRig r = await PartedAsync(files, "one", "of one", "two", "of two");
        string song = Path.Combine(r.Root, "song.amplet");
        bool saved = false;
        files.Before = _ =>
        {
            if (saved || File.ReadAllText(song) != "two") return;
            saved = true;
            File.WriteAllText(song, "saved by the editor");
            throw new IOException("stopped");
        };

        AmpleException ample = await Assert.ThrowsAsync<AmpleException>(() => r.History.GoAsync("sketch").AsTask());

        files.Before = null;
        Assert.Equal("saved by the editor", r.Read("song.amplet"));
        Assert.Equal("of one", r.Read("notes.txt"));
        Assert.Equal("AMP5248", ample.DiagnosticCode);
        Assert.Contains("song.amplet", ample.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("notes.txt", ample.Message, StringComparison.Ordinal);
    }

    // the record that stopped the command is often why the putting back fails too, with whatever the database or the disk throws then
    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(NotSupportedException))]
    public async Task Any_kind_of_failure_while_putting_back_ends_the_same_way(Type kind)
    {
        FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
        using HistoryRig r = await PartedAsync(files, "one", "of one", "two", "of two");
        int last = 0;
        bool first = true;
        files.Before = n =>
        {
            if (File.ReadAllText(Path.Combine(r.Root, "notes.txt")) != "of two" && File.ReadAllText(Path.Combine(r.Root, "song.amplet")) != "two") return;
            if (first) { first = false; last = n; throw new IOException("stopped"); }
            if (n > last) throw (Exception)Activator.CreateInstance(kind, "another kind")!;
        };

        AmpleException ample = await Assert.ThrowsAsync<AmpleException>(() => r.History.GoAsync("sketch").AsTask());

        files.Before = null;
        Assert.Equal("AMP5248", ample.DiagnosticCode);
        Assert.IsType<IOException>(ample.InnerException);
    }

    [Theory]
    [InlineData("\r\n", false)]
    [InlineData("\n", true)]
    public async Task A_file_with_these_bytes_that_was_put_back_or_never_changed_is_not_named(string end, bool mark)
    {
        System.Text.UTF8Encoding encoding = new(mark);
        for (int written = 1; ; written++)
        {
            FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
            using HistoryRig r = await PartedAsync(files, "one", "of one", "two", "of two");
            string song = Path.Combine(r.Root, "song.amplet");
            await File.WriteAllTextAsync(song, $"one{end}more{end}", encoding);
            await r.History.CheckpointAsync("with these bytes");
            int at = files.Operations + written;
            files.FailAt = at;   // one failure: everything else is put back
            Exception? failed = await Record.ExceptionAsync(() => r.History.GoAsync("sketch").AsTask());
            files.FailAt = 0;
            if (failed is null) break;
            Assert.IsNotType<AmpleException>(failed);
            if (r.History.CurrentLine == "garage") Assert.Equal($"one{end}more{end}", await File.ReadAllTextAsync(song));
        }
    }

    [Fact]
    public async Task A_switch_says_where_you_still_are_and_a_long_list_is_cut_short()
    {
        FaultyFileSystem files = new(new PhysicalFileSystem(), 0);
        (string, string)[] many = [.. Enumerable.Range(10, 24).Select(i => ($"n{i}.txt", "one"))];
        using HistoryRig r = await HistoryRig.CreateAsync(files, many);
        await r.History.ForkAsync("sketch");
        await r.History.GoAsync("sketch");
        foreach ((string path, _) in many) r.Write(path, "two");
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync("garage");
        int last = files.Operations + 60;
        files.Before = n => { if (n > last) throw new IOException("no more writing"); };

        AmpleException ample = await Assert.ThrowsAsync<AmpleException>(() => r.History.GoAsync("sketch").AsTask());

        files.Before = null;
        string[] stuck = Assert.IsType<string[]>(ample.Data["files"]);
        Assert.True(stuck.Length > 10, $"only {stuck.Length}");
        Assert.Contains($" and {stuck.Length - 10} more. You are still on garage: ", ample.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(stuck[10], ample.Message, StringComparison.Ordinal);
    }

    private static async Task<HistoryRig> PartedAsync(FaultyFileSystem files, string song, string notes, string song2, string notes2)
    {
        HistoryRig r = await HistoryRig.CreateAsync(files, ("song.amplet", song), ("notes.txt", notes));
        await r.History.ForkAsync("sketch");
        await r.History.GoAsync("sketch");
        r.Write("song.amplet", song2);
        r.Write("notes.txt", notes2);
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync("garage");
        return r;
    }

    private static Dictionary<string, string?> State(HistoryRig r) => Before.Keys.ToDictionary(p => p, r.Read);
}
