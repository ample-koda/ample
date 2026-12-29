using Ample.Plugins.Package;

namespace Ample.Server.Tests;

/// <summary>What an import has put on the disk itself before it goes on: after a power cut the journal never says more than what is there.</summary>
public sealed partial class TxReviewTests
{
    [Fact]
    public async Task An_import_puts_every_step_on_the_disk_before_the_step_that_counts_on_it()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n"), Source("data/sub/b.txt", "b\n")], Small, "in.amplet");
        List<string> steps = [];
        TxImportJournal.AfterStep.Value = steps.Add;
        try { await ImportAsync(s, path, "anyway"); }
        finally { TxImportJournal.AfterStep.Value = null; }

        Assert.Equal(
            [
                "flushed 00000", "flushed 00001", "flushed 00002", "journal",
                "flushed move 00000", "moving data/a.txt", "moved data/a.txt",
                "flushed move 00001", "moving data/sub/b.txt", "moved data/sub/b.txt",
                "flushed move 00002", "moving in.amplet", "moved in.amplet",
                "flushed folders", "record", "journal gone", "moves gone",
            ],
            steps);
    }
}
