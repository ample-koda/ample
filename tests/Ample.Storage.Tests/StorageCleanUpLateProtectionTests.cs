using Ample.Audio.Engine;
using Ample.Storage.Takes;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// A clean-up decides once which takes may go and then drops them in batches. What protects a take after that decision (it is selected, kept, part of a regeneration,
/// named in a song, the master of a final, named in a checkpoint) must still hold: the take stays, with its data.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class StorageCleanUpLateProtectionTests
{
    private static readonly DateTimeOffset Later = new(2026, 10, 3, 9, 0, 0, TimeSpan.Zero);

    private static StorageService Service(string root, Takebank bank) => new(bank, root, Path.Combine(root, ".ample", "history.db"), new FakeClock(Later));

    private static async Task<string> MakeAsync(Takebank bank, string block, string settings, string sound)
    {
        TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan(block, settings));
        return (await ticket.CommitAsync([("audio", TakeFixtures.Bytes(sound))])).TakeId;
    }

    private static async Task<string> VictimAsync(string root, Takebank bank, string block = "block:melody")
    {
        string a = await MakeAsync(bank, block, "{\"v\":1}", block + " old sound " + new string('o', 200));
        string b = await MakeAsync(bank, block, "{\"v\":2}", block + " new sound " + new string('n', 200));
        return Service(root, bank).Classify().Single(t => !t.Protected && (t.TakeId == a || t.TakeId == b)).TakeId;
    }

    private static void Sql(Takebank bank, string sql, params (string Name, string Value)[] values)
    {
        using SqliteConnection c = bank.OpenConnection();
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, string value) in values) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    // each road as the code that protects writes it: ControlService for the three tables, a save for the song, FinalsStore, a checkpoint of the history
    private static async Task ProtectAsync(string road, string root, Takebank bank, string victim)
    {
        switch (road)
        {
            case "selected":
                Sql(bank, "CREATE TABLE IF NOT EXISTS c_selected (block TEXT PRIMARY KEY, take_id TEXT NOT NULL)");
                Sql(bank, "INSERT OR REPLACE INTO c_selected (block, take_id) VALUES ('melody', $t)", ("$t", victim));
                break;
            case "kept":
                Sql(bank, "CREATE TABLE IF NOT EXISTS c_variants (block TEXT NOT NULL, take_id TEXT NOT NULL, idx INTEGER NOT NULL, state TEXT NOT NULL, PRIMARY KEY (block, take_id))");
                Sql(bank, "INSERT INTO c_variants (block, take_id, idx, state) VALUES ('melody', $t, 0, 'kept')", ("$t", victim));
                break;
            case "regeneration":
                Sql(bank, "CREATE TABLE IF NOT EXISTS c_regen (id TEXT PRIMARY KEY, block TEXT NOT NULL, old_take TEXT NOT NULL, new_take TEXT NOT NULL, status TEXT NOT NULL)");
                Sql(bank, "INSERT INTO c_regen (id, block, old_take, new_take, status) VALUES ('r1', 'melody', $t, $t, 'pending')", ("$t", victim));
                break;
            case "named in a song":
                File.WriteAllText(Path.Combine(root, "song.amplet"), "# baked " + victim + "\n");
                break;
            case "final":
                new FinalsStore(root).Record("song.amplet", FinalsStore.Full, victim, "out/full.mp3", 10, Later);
                break;
            default:
                string blob = await bank.PutDataAsync(TakeFixtures.Bytes("pinned " + victim));
                Sql(
                    bank,
                    "CREATE TABLE IF NOT EXISTS h_nodes (node_id TEXT PRIMARY KEY, parent_id TEXT NULL, kind TEXT NOT NULL, message TEXT NOT NULL, at TEXT NOT NULL,"
                    + " files_json TEXT NOT NULL, reclaimed INTEGER NOT NULL DEFAULT 0)");
                Sql(bank, "INSERT INTO h_nodes (node_id, kind, message, at, files_json) VALUES ('late', 'checkpoint', 'm', 'now', $f)", ("$f", "{\"song.amplet\":\"" + blob + "\"}"));
                break;
        }
    }

    // Pins: the clean-up dropped every take of its first decision; a take that got its protection after that decision went all the same.
    [Theory]
    [InlineData("selected")]
    [InlineData("kept")]
    [InlineData("regeneration")]
    [InlineData("named in a song")]
    [InlineData("final")]
    [InlineData("checkpoint")]
    public async Task A_take_that_is_protected_after_the_clean_up_decided_stays_with_its_data(string road)
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string victim = await VictimAsync(root, bank);
            string other = await VictimAsync(root, bank, "block:drums");
            string data = bank.GetTake(victim).Data[0].DataId;
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.Plan();
            Assert.Contains(victim, plan.TakeIds);
            bool done = false;
            service.BeforeDrop = () =>
            {
                if (done) return;
                done = true;
                ProtectAsync(road, root, bank, victim).GetAwaiter().GetResult();
            };
            await service.RunAsync(plan, null, CancellationToken.None);

            Assert.True(done);
            Assert.False(bank.GetTake(victim).Tombstoned, "the take that was protected meanwhile was dropped");
            Assert.True(bank.DataExists(data));
            Assert.True(bank.GetTake(other).Tombstoned);   // the rest of the clean-up went on
            Assert.True(Service(root, bank).Classify().Single(t => t.TakeId == victim).Protected);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    private sealed class Stops : IProgress<StorageProgress>
    {
        public void Report(StorageProgress value) => throw new OperationCanceledException("stopped after the first batch");
    }

    // A clean-up that stops half way (a cancel, an error) has dropped some takes already: the second look still comes, so what was protected meanwhile is a take
    // again, what was dropped rightly stays dropped, and no file went.
    [Fact]
    public async Task A_clean_up_that_is_stopped_after_it_dropped_takes_still_gives_back_the_one_that_was_protected_meanwhile()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string victim = await VictimAsync(root, bank);
            string other = await VictimAsync(root, bank, "block:drums");
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.Plan();
            service.BeforeDrop = () => File.WriteAllText(Path.Combine(root, "song.amplet"), "# baked " + victim + "\n");
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await service.RunAsync(plan, new Stops(), CancellationToken.None));

            Assert.False(bank.GetTake(victim).Tombstoned);
            Assert.True(bank.GetTake(other).Tombstoned);
            Assert.All(bank.GetTake(victim).Data.Concat(bank.GetTake(other).Data), d => Assert.True(bank.DataExists(d.DataId)));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }
}
