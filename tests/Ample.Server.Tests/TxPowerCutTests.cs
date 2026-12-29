using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;

namespace Ample.Server.Tests;

/// <summary>
/// An import on a disk that forgets (<see cref="ForgetfulDisk"/>): after every step the power goes, with every combination of the changes that were not flushed yet, and after that the
/// import is whole, or not there, or can be finished or taken back. And on a disk that refuses a step. A model: it says nothing about a real disk or file system.
/// </summary>
public sealed class TxPowerCutTests : IDisposable
{
    private const string Id = "x1", RecordFile = ".ample/imports/x1-song.json";
    private static readonly (string Place, string Text)[] Import = [("data/a.txt", "a\n"), ("data/sub/b.txt", "b\n"), ("song.amplet", "song\n")];

    private readonly string work = Directory.CreateTempSubdirectory("ample-powercut-").FullName;
    private int projects;

    public void Dispose() => Directory.Delete(work, recursive: true);

    [Fact]
    public void After_a_power_cut_at_any_step_of_an_import_it_is_whole_or_not_there_or_still_offered()
    {
        string root = Project();
        Assert.InRange(Cuts(root, () => Commit(root)), 60, int.MaxValue);
        AssertWhole(root);
    }

    [Fact]
    public void After_a_power_cut_at_any_step_of_finishing_it_is_whole_or_still_offered()
    {
        string root = Stopped("moved data/a.txt");
        Assert.InRange(Cuts(root, () => TxImportJournal.Finish(root, Id)), 12, int.MaxValue);
        AssertWhole(root);
    }

    [Theory]
    [InlineData("journal")]
    [InlineData("moving data/sub/b.txt")]
    [InlineData("moved song.amplet")]
    [InlineData("flushed folders")]
    public void After_a_power_cut_at_any_step_of_taking_back_it_is_gone_or_still_offered(string stopped)
    {
        string root = Stopped(stopped);
        Assert.InRange(Cuts(root, () => TxImportJournal.TakeBack(root, Id)), 2, int.MaxValue);
        AssertGone(root);
    }

    [Fact]
    public void After_a_power_cut_while_a_failed_import_goes_back_by_itself_it_is_gone_or_still_offered()
    {
        string root = Project();
        bool failed = false;
        TxDisk.Before.Value = (step, path) =>
        {
            // the flush after the record was written: the last thing that can fail
            if (failed || step != "flush folder" || !File.Exists(Path.Combine(root, RecordFile))) return;
            failed = true;
            throw new IOException("the disk is broken");
        };
        try { Assert.InRange(Cuts(root, () => Assert.Throws<IOException>(() => Commit(root))), 60, int.MaxValue); }
        finally { TxDisk.Before.Value = null; }

        Assert.True(failed);
        AssertGone(root);
    }

    // every step one time, and every step from there on
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_disk_that_refuses_a_step_never_gives_half_an_import_that_is_called_whole(bool forGood)
    {
        for (int refused = 0; ; refused++)
        {
            string root = Project();
            int at = 0;
            string what = string.Empty, journal = Path.Combine(root, ".ample", "imports", Id + ".pending.json");
            bool complete = false;
            TxDisk.Before.Value = (step, path) =>
            {
                int now = at++;
                if (now == refused)
                {
                    what = $"{refused} {step} {Path.GetRelativePath(root, path)}";
                    complete = path == journal && step == "delete" || File.Exists(Path.Combine(root, RecordFile)) && !File.Exists(journal);
                }

                if (forGood ? now >= refused : now == refused) throw new IOException("the disk refuses it");
            };
            Exception? thrown;
            try { thrown = Record.Exception(() => Commit(root)); }
            finally { TxDisk.Before.Value = null; }

            if (at <= refused)
            {
                Assert.Null(thrown);
                Assert.True(refused > 25, $"only {refused} steps");
                return;
            }

            Assert.True(thrown is not null || complete, "the import went on over a step that failed: " + what);
            if (thrown is null) AssertWhole(root, what);   // only the tidying up failed
            else if (thrown is IOException) AssertGone(root, what);
            else
            {
                Assert.Equal("AMP5446", Assert.IsType<AmpleException>(thrown).DiagnosticCode);
                AssertRecovers(root, what);
            }
        }
    }

    [Theory]
    [InlineData("record")]
    [InlineData("journal gone")]
    [InlineData("moves gone")]
    public void An_import_that_stops_when_its_record_is_there_is_complete_and_nobody_can_take_it_back(string step)
    {
        string root = Stopped(step);
        File.WriteAllText(Path.Combine(root, "data", "a.txt"), "changed since\n");   // which is no reason to offer it again
        string journal = Path.Combine(root, ".ample", "imports", Id + ".pending.json");
        if (step == "record")
        {
            string text = File.ReadAllText(journal);
            Assert.Equal("AMP5446", Assert.Throws<AmpleException>(() => TxImportJournal.TakeBack(root, Id)).DiagnosticCode);
            File.WriteAllText(journal, text);   // it comes back after a power cut, and its moves do not
            Assert.Equal("completed", TxImportJournal.Finish(root, Id)["state"]!.GetValue<string>());
            File.WriteAllText(journal, text);
        }

        Assert.Empty(TxImportJournal.Pending(root));
        Assert.False(File.Exists(journal));
        Assert.Equal("changed since\n", File.ReadAllText(Path.Combine(root, "data", "a.txt")));
        Assert.Equal("song\n", File.ReadAllText(Path.Combine(root, "song.amplet")));
        Assert.True(File.Exists(Path.Combine(root, RecordFile)));
        Assert.Empty(TxImportJournal.Pending(root));
    }

    // does the work, and after every step looks at every project that a power cut there can leave
    private int Cuts(string root, Action act)
    {
        ForgetfulDisk disk = new(root);
        List<(string At, Action<string> Make)> left = [];
        HashSet<string> seen = [];
        TxDisk.After.Value = (step, path) =>
        {
            disk.Step(step, path);
            left.AddRange(disk.Cut().Where(c => seen.Add(c.Print)).Select(c => ($"{step} {Path.GetRelativePath(root, path)}, kept {c.Kept}", c.Make)));
        };
        try { act(); }
        finally { TxDisk.After.Value = null; }

        foreach ((string at, Action<string> make) in left)
        {
            string after = NewFolder();
            make(after);
            AssertRecovers(after, "after " + at, () =>
            {
                string again = NewFolder();
                make(again);
                return again;
            });
        }

        return left.Count;
    }

    private static void AssertRecovers(string root, string why, Func<string>? again = null)
    {
        JsonArray pending = TxImportJournal.Pending(root);
        if (pending.Count == 0)
        {
            if (File.Exists(Path.Combine(root, RecordFile))) AssertWhole(root, why);
            else AssertGone(root, why);
            return;
        }

        bool canFinish = pending[0]!["canFinish"]!.GetValue<bool>();
        TxImportJournal.TakeBack(root, Id);
        AssertGone(root, why + ", taken back");
        if (!canFinish || again is null) return;
        root = again();
        TxImportJournal.Finish(root, Id);
        AssertWhole(root, why + ", finished");
    }

    private static void AssertWhole(string root, string why = "")
    {
        foreach ((string place, string text) in Import) Assert.True(Text(root, place) == text, $"{place} is {Text(root, place) ?? "gone"}: {why}");
        Assert.True(File.Exists(Path.Combine(root, RecordFile)), "no record: " + why);
        AssertRest(root, why);
    }

    private static void AssertGone(string root, string why = "")
    {
        foreach ((string place, _) in Import) Assert.True(Text(root, place) is null, $"{place} is still there: {why}");
        Assert.False(File.Exists(Path.Combine(root, RecordFile)), "a record: " + why);
        AssertRest(root, why);
    }

    private static void AssertRest(string root, string why)
    {
        Assert.True(TxImportJournal.Pending(root).Count == 0, "still offered: " + why);
        Assert.True(Text(root, "mine.txt") == "mine\n" && Text(root, "data/mine.txt") == "mine too\n", "a file of the person changed: " + why);
    }

    private static string? Text(string root, string place) => File.Exists(Path.Combine(root, place)) ? File.ReadAllText(Path.Combine(root, place)) : null;

    private string NewFolder() => Directory.CreateDirectory(Path.Combine(work, $"p{projects++}")).FullName;

    private string Project()
    {
        string root = NewFolder();
        Directory.CreateDirectory(Path.Combine(root, "data"));
        File.WriteAllText(Path.Combine(root, "mine.txt"), "mine\n");
        File.WriteAllText(Path.Combine(root, "data", "mine.txt"), "mine too\n");
        return root;
    }

    private string Stopped(string step)
    {
        string root = Project();
        TxImportJournal.AfterStep.Value = at => { if (at == step) throw new TxStopped(); };
        try { Assert.Throws<TxStopped>(() => Commit(root)); }
        finally { TxImportJournal.AfterStep.Value = null; }
        return root;
    }

    private static void Commit(string root)
    {
        using TxImportJournal journal = new(root, Id);
        foreach ((string place, string text) in Import) File.WriteAllText(journal.Stage(place), text);
        journal.Commit(RecordFile, new JsonObject { ["song"] = "song.amplet", ["written"] = new JsonArray(1, 2.5) }, CancellationToken.None);
    }
}
