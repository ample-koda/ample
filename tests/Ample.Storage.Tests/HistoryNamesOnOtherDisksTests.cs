using Ample.Core.Abstractions;
using Ample.Storage.History;

namespace Ample.Core.Tests;

/// <summary>
/// Names that differ only in their case are two files on one disk (Linux) and one file on another (Windows, macOS). A project moves between them, so every test
/// here asks the disk it runs on and holds for both answers: nothing is lost in silence, and the folder is what the branch holds, with its names.
/// </summary>
public sealed class HistoryNamesOnOtherDisksTests
{
    private static bool TellsApart(string root)
    {
        string probe = Path.Combine(root, ".ample", "case-probe");
        File.WriteAllText(probe, string.Empty);
        bool apart = !File.Exists(Path.Combine(root, ".ample", "CASE-PROBE"));
        File.Delete(probe);
        return apart;
    }

    // every source file with the name the disk has for it, folders too
    private static string[] Names(HistoryRig r)
    {
        List<string> names = [];
        void Walk(string folder, string prefix)
        {
            foreach (string file in Directory.GetFiles(folder)) names.Add(prefix + Path.GetFileName(file));
            foreach (string dir in Directory.GetDirectories(folder).Where(d => Path.GetFileName(d) != ".ample")) Walk(dir, prefix + Path.GetFileName(dir) + "/");
        }

        Walk(r.Root, string.Empty);
        names.Sort(StringComparer.Ordinal);
        return [.. names];
    }

    private static async Task OtherBranchAsync(HistoryRig r, Action change)
    {
        await r.History.CheckpointAsync("start");
        await r.History.ForkAsync("idea");
        await r.History.GoAsync("idea");
        change();
        await r.History.CheckpointAsync("other names");
    }

    // Pins: a revision that holds song.amplet and Song.amplet (made on Linux) was put in place on a disk that takes them for one file: the second was written into the
    // first, the command said it went well, the folder held one of the two and the next checkpoint recorded the other as removed.
    [Fact]
    public async Task A_revision_with_two_names_that_are_one_file_on_this_disk_is_refused_before_a_file_changes()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await r.History.CheckpointAsync("start");
        await r.History.ForkAsync("idea");
        MergeSides sides = await r.History.ReadMergeAsync("idea");
        Dictionary<string, string> both = new() { ["song.amplet"] = "small", ["Song.amplet"] = "capital" };
        string head = r.History.LineOf("garage").Head;
        if (TellsApart(r.Root))
        {
            await r.History.MergeAsync(sides, both);
            Assert.Equal(["Song.amplet", "song.amplet"], Names(r));
            Assert.Equal("capital", r.Read("Song.amplet"));
            Assert.Equal("small", r.Read("song.amplet"));
            Assert.False(await r.History.IsDirtyAsync());
            return;
        }

        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(async () => await r.History.MergeAsync(sides, both));
        Assert.Equal("AMP5249", refused.DiagnosticCode);
        Assert.Contains("Song.amplet", refused.Message, StringComparison.Ordinal);
        Assert.Contains("song.amplet", refused.Message, StringComparison.Ordinal);
        Assert.Equal(["song.amplet"], Names(r));
        Assert.Equal("one", r.Read("song.amplet"));
        Assert.Equal(head, r.History.LineOf("garage").Head);
        Assert.False(await r.History.IsDirtyAsync());
    }

    // The same refusal for the other roads. The revision is made on this disk, which must tell the names apart for that; then the test says that it does not.
    [TwoNamesTheory]
    [InlineData("go")]
    [InlineData("restore")]
    [InlineData("promote")]
    public async Task Every_road_that_replaces_files_refuses_such_a_revision(string road)
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await OtherBranchAsync(r, () => r.Write("Song.amplet", "two"));   // two files here: this test needs a disk that tells the names apart to make them
        string idea = r.History.LineOf("idea").Head;
        await r.History.GoAsync("garage");
        string head = r.History.LineOf("garage").Head;
        r.History.OneFileOnThisDisk = (_, _) => true;   // this disk takes the two names for one
        r.Write("song.amplet", "not kept yet");   // the refusal comes before the automatic checkpoint: this stays where it is, and no checkpoint is made
        int nodes = r.History.AllNodes().Count;
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(async () =>
        {
            if (road == "go") await r.History.GoAsync("idea");
            else if (road == "restore") await r.History.RestoreRevisionAsync(idea);
            else await r.History.PromoteAsync("idea", "garage");
        });
        Assert.Equal("AMP5249", refused.DiagnosticCode);
        Assert.Contains("Song.amplet and song.amplet", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing in the project was changed.", refused.Message, StringComparison.Ordinal);
        Assert.Equal(["song.amplet"], Names(r));
        Assert.Equal("not kept yet", r.Read("song.amplet"));
        Assert.Equal(nodes, r.History.AllNodes().Count);
        Assert.Equal("garage", r.History.CurrentLine);
        Assert.Equal(head, r.History.LineOf("garage").Head);
    }

    // Pins: a folder whose name changed only in its case kept its old name on a disk that takes the two for one: the file was deleted and written again inside the
    // folder that was still there, the folder never matched the branch, and the next checkpoint gave the branch the old name back.
    [Fact]
    public async Task Going_to_a_branch_that_holds_a_folder_under_a_name_in_another_case_gives_the_folder_that_name()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("Songs/demo.amplet", "of garage"), ("Songs/Deep/b.amplet", "b"), ("Songs/second.amplet", "second"));
        await OtherBranchAsync(r, () =>
        {
            Directory.Delete(Path.Combine(r.Root, "Songs"), true);
            r.Write("songs/demo.amplet", "of idea");
            r.Write("songs/deep/b.amplet", "b");
            r.Write("songs/second.amplet", "second");
        });
        Assert.Equal(["songs/deep/b.amplet", "songs/demo.amplet", "songs/second.amplet"], Names(r));

        await r.History.GoAsync("garage");
        Assert.Equal(["Songs/Deep/b.amplet", "Songs/demo.amplet", "Songs/second.amplet"], Names(r));
        Assert.Equal("of garage", r.Read("Songs/demo.amplet"));
        Assert.False(await r.History.IsDirtyAsync());

        await r.History.GoAsync("idea");
        Assert.Equal(["songs/deep/b.amplet", "songs/demo.amplet", "songs/second.amplet"], Names(r));
        Assert.False(await r.History.IsDirtyAsync());
    }

    // A folder goes only when nothing at all is left in it. One that holds a file the history does not keep (a sample, a note) stays with that file, under its
    // name: on a disk that takes the names for one the songs keep the old name of the folder then, and their content is right.
    [Fact]
    public async Task A_folder_that_holds_a_file_the_history_does_not_keep_stays_with_that_file()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("Songs/demo.amplet", "of garage"));
        await OtherBranchAsync(r, () =>
        {
            Directory.Delete(Path.Combine(r.Root, "Songs"), true);
            r.Write("songs/demo.amplet", "of idea");
        });
        r.Write("songs/take.wav", "mine");
        bool apart = TellsApart(r.Root);

        await r.History.GoAsync("garage");
        Assert.Equal("mine", r.Read("songs/take.wav"));
        Assert.Equal("of garage", r.Read("Songs/demo.amplet"));
        Assert.Equal(apart ? ["Songs/demo.amplet", "songs/take.wav"] : ["songs/demo.amplet", "songs/take.wav"], Names(r));
    }

    // Pins: a module is never deleted by going back, so one whose name changed only in its case kept its old name on a disk that takes the two for one: the folder
    // never matched the branch. There the name is the same file, so it is renamed.
    [Fact]
    public async Task Going_to_a_branch_that_holds_a_module_under_a_name_in_another_case_gives_the_module_that_name()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"), ("Kit.module", "of garage"));
        await OtherBranchAsync(r, () =>
        {
            File.Delete(Path.Combine(r.Root, "Kit.module"));
            r.Write("kit.module", "of idea");
        });

        // the same on every disk since a module of the branch you leave does not go along to a branch that keeps modules: where the disk tells the two names
        // apart the other module goes by that rule, where it takes them for one it is renamed
        await r.History.GoAsync("garage");
        Assert.Equal("of garage", r.Read("Kit.module"));
        Assert.Equal(["Kit.module", "song.amplet"], Names(r));
        Assert.False(await r.History.IsDirtyAsync());
        await r.History.GoAsync("idea");
        Assert.Equal(["kit.module", "song.amplet"], Names(r));
        Assert.Equal("of idea", r.Read("kit.module"));
        Assert.False(await r.History.IsDirtyAsync());
    }

    /// <summary>A theory that makes two files whose names differ only in case: skipped, with the reason, on a disk that takes them for one.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class TwoNamesTheoryAttribute : TheoryAttribute
    {
        public TwoNamesTheoryAttribute()
        {
            string folder = Directory.CreateTempSubdirectory("ample-case-").FullName;
            try
            {
                File.WriteAllText(Path.Combine(folder, "a"), string.Empty);
                if (File.Exists(Path.Combine(folder, "A"))) Skip = "This disk takes two names that differ only in case for one file, so the revision of this test cannot be made here.";
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
