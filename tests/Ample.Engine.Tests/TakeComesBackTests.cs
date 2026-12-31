using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.BlackBox;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// A take has the id of its content, so the same content written again is the same take. What then comes back, and what does not: a take that a cache dropped comes
/// back with the write; a variant the person discarded stays discarded until the person asks for it; the selected take stays the selected take. The rule is a
/// owner's (2026-12-30): a variant that is asked for again after a discard is a candidate again, and only that act of the person brings it back.
/// </summary>
public sealed class TakeComesBackTests
{
    private static AmpleDocument Doc() => EngineRig.Parse(EngineRig.Hello);

    private static string[] States(ControlRig r) => [.. r.Control.Variants("drums").Select(v => v.State)];

    // the build that made variant i, without the request for variants: what a cache that fills itself again does
    private static async Task<string?> BuildOf(ControlRig r, int i)
    {
        ulong seed = Ample.Audio.Random.SeedDeriver.Derive(7, "block", "drums", "variant", (ulong)i);
        BuildOptions options = new(Only: "drums", ExtraRenderers: r.Extras, Control: r.Control, Override: new BlockOverride("drums", seed, "variant", false, null));
        BuildReport report = await r.Engine.BuildAsync(Doc(), options);
        return report.Blocks.Single(b => b.Block == "drums").TakeId;
    }

    [Fact]
    public async Task A_take_that_a_cache_dropped_comes_back_with_the_write_and_its_variant_is_what_it_was()
    {
        using ControlRig r = await ControlRig.CreateAsync();
        MadeVariants made = await r.Control.RequestVariantsAsync(Doc(), "drums", 3);
        await r.Control.KeepAsync("drums", made[0].TakeId);
        r.Bank.Tombstone(made[0].TakeId, "evicted from the build cache");
        r.Bank.Tombstone(made[2].TakeId, "evicted from the build cache");

        Assert.Equal(made[0].TakeId, await BuildOf(r, 0));
        Assert.Equal(made[2].TakeId, await BuildOf(r, 2));

        Assert.False(r.Bank.GetTake(made[0].TakeId).Tombstoned);
        Assert.False(r.Bank.GetTake(made[2].TakeId).Tombstoned);
        Assert.Equal(["kept", "candidate", "candidate"], States(r));
        Assert.Equal(made[0].Created, r.Bank.GetTake(made[0].TakeId).Created);   // as it is today: the take keeps the time it was first made
    }

    [Fact]
    public async Task A_build_that_gives_the_content_of_a_discarded_variant_may_use_it_and_the_variant_stays_discarded()
    {
        using ControlRig r = await ControlRig.CreateAsync();
        MadeVariants made = await r.Control.RequestVariantsAsync(Doc(), "drums", 3);
        await r.Control.SelectTakeAsync("drums", made[1].TakeId);
        await r.Control.DiscardAsync("drums", made[2].TakeId, "too busy");

        Assert.Equal(made[2].TakeId, await BuildOf(r, 2));   // the same content, the same take

        Assert.False(r.Bank.GetTake(made[2].TakeId).Tombstoned);   // storage offers it again: the build needed exactly this
        Assert.Equal(["candidate", "selected", "discarded"], States(r));   // the person's no stands
        Assert.Equal(made[1].TakeId, r.Control.SelectedTake("drums"));
    }

    [Fact]
    public async Task A_variant_that_is_asked_for_again_after_a_discard_is_a_candidate_again()
    {
        using ControlRig r = await ControlRig.CreateAsync();
        MadeVariants made = await r.Control.RequestVariantsAsync(Doc(), "drums", 3);
        await r.Control.DiscardAsync("drums", made[2].TakeId, "too busy");

        MadeVariants again = await r.Control.RequestVariantsAsync(Doc(), "drums", 3);   // the person asks: an act of the person

        Assert.Equal(made.Select(t => t.TakeId), again.Select(t => t.TakeId));
        Assert.False(r.Bank.GetTake(made[2].TakeId).Tombstoned);
        Assert.Equal(["candidate", "candidate", "candidate"], States(r));   // red before the repair: the request returned it as made and the list said discarded
        Assert.Equal([made[2].TakeId], again.CameBack);
        IReadOnlyList<Ample.Storage.BlackBox.JournalRecord> box = await r.Journal.ReadAllAsync();
        Assert.Contains(box, e => e.Kind == "variants.discard" && e.PayloadJson.Contains(made[2].TakeId, StringComparison.Ordinal));   // the no of before is still told
        Assert.Contains(box, e => e.Kind == "variants.back" && e.PayloadJson.Contains(made[2].TakeId, StringComparison.Ordinal)
            && e.PayloadJson.Contains("asked for again", StringComparison.Ordinal));
        Assert.True(box.Last(e => e.Kind == "variants.discard").Seq < box.First(e => e.Kind == "variants.back").Seq);

        Assert.Empty((await r.Control.RequestVariantsAsync(Doc(), "drums", 3)).CameBack);   // asked once more: nothing comes back, nothing is told again
        Assert.Equal(box.Count(e => e.Kind == "variants.back"), (await r.Journal.ReadAllAsync()).Count(e => e.Kind == "variants.back"));
    }

    [Fact]
    public async Task The_selected_take_stays_the_selected_take_through_a_drop_a_write_and_a_discard_of_another()
    {
        using ControlRig r = await ControlRig.CreateAsync();
        MadeVariants made = await r.Control.RequestVariantsAsync(Doc(), "drums", 3);
        await r.Control.SelectTakeAsync("drums", made[1].TakeId);

        await r.Control.DiscardAsync("drums", made[0].TakeId, "no");
        r.Bank.Tombstone(made[2].TakeId, "evicted from the build cache");
        await BuildOf(r, 0);
        await BuildOf(r, 2);
        await r.Control.RequestVariantsAsync(Doc(), "drums", 3);

        Assert.Equal(made[1].TakeId, r.Control.SelectedTake("drums"));
        Assert.Equal("selected", States(r)[1]);
        Assert.Equal("AMP5262", (await Assert.ThrowsAsync<AmpleException>(async () => await r.Control.DiscardAsync("drums", made[1].TakeId, "no"))).DiagnosticCode);
    }

    [Fact]
    public async Task A_discard_is_in_the_black_box_whatever_comes_back_later()
    {
        using ControlRig r = await ControlRig.CreateAsync();
        MadeVariants made = await r.Control.RequestVariantsAsync(Doc(), "drums", 3);
        await r.Control.DiscardAsync("drums", made[2].TakeId, "too busy");
        await BuildOf(r, 2);

        Assert.Null(r.Bank.GetTake(made[2].TakeId).TombstoneReason);   // as it is today: the reason is not on the take any more
        Assert.Contains(await r.Journal.ReadAllAsync(), e => e.Kind == "variants.discard" && e.PayloadJson.Contains(made[2].TakeId, StringComparison.Ordinal)
            && e.PayloadJson.Contains("too busy", StringComparison.Ordinal));
    }

    // The process dies between the start record and the change: from that moment the database cannot be opened (it holds a trigger, which AMPLE refuses) and no
    // end can be written (the clock of the black box stops). What is left must tell it: an unfinished record, and the row as it was.
    [Fact]
    public async Task A_run_that_dies_before_the_change_leaves_an_unfinished_record_and_the_variant_discarded()
    {
        using ControlRig r = await ControlRig.CreateAsync();
        MadeVariants made = await r.Control.RequestVariantsAsync(Doc(), "drums", 3);
        await r.Control.DiscardAsync("drums", made[2].TakeId, "too busy");
        string other = Path.Combine(r.Root, "..", "other");   // a black box of its own, whose clock can stop
        Directory.CreateDirectory(other);
        PhysicalFileSystem fs = new();
        StoppingClock clock = new();
        using Journal journal = await Journal.OpenAsync(fs, clock, other, "p");
        CommandBus bus = new(journal, new CommandContext(fs, r.Root, clock), "test");
        ControlService control = new(new SystemClock(), r.Root, r.Bank, r.Engine, bus, 7, r.Extras);
        void Database(string sql)
        {
            using SqliteConnection c = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(r.Root, ".ample", "history.db"), Pooling = false }.ToString());
            c.Open();
            using SqliteCommand command = c.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        clock.DiesAt(3, () => Database("CREATE TRIGGER gone BEFORE UPDATE ON c_variants BEGIN SELECT 1; END"));   // 1 and 2: the request itself
        await Assert.ThrowsAnyAsync<Exception>(async () => await control.RequestVariantsAsync(Doc(), "drums", 3));
        clock.Lives();
        Database("DROP TRIGGER gone");

        InterruptedCommand left = Assert.Single(await journal.FindInterruptedAsync());
        Assert.Equal("variants.back", left.Start.Kind);
        Assert.Contains(made[2].TakeId, left.Start.PayloadJson, StringComparison.Ordinal);
        Assert.Equal(["candidate", "candidate", "discarded"], States(r));
    }

    private sealed class StoppingClock : IClock
    {
        private Action? dies;
        private int left;

        public DateTimeOffset UtcNow
        {
            get
            {
                if (dies is null) return DateTimeOffset.UnixEpoch;
                if (--left < 0) throw new InvalidOperationException("the process is gone");
                if (left == 0) dies();
                return DateTimeOffset.UnixEpoch;
            }
        }

        public void DiesAt(int record, Action how) => (left, dies) = (record, how);

        public void Lives() => dies = null;
    }
}
