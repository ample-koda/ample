using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>Sharing data is not sharing a take: a take whose data another take also has does not come back when that other take is written (the rule of
/// TakeComesBackTests in the engine tests, the storage half).</summary>
[Trait("Category", "Takebank")]
public sealed class TakeSharedDataTests
{
    [Fact]
    public async Task A_dropped_take_stays_dropped_when_another_take_with_the_same_data_is_written()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            TakeRecord one = await (await bank.BeginAsync(TakeFixtures.Plan(seed: 1))).CommitAsync([("audio", TakeFixtures.Bytes("the same sound"))]);
            TakeRecord other = await (await bank.BeginAsync(TakeFixtures.Plan(seed: 2))).CommitAsync([("audio", TakeFixtures.Bytes("the same sound"))]);
            Assert.NotEqual(one.TakeId, other.TakeId);
            Assert.Equal(one.Data.Single().DataId, other.Data.Single().DataId);
            bank.Tombstone(one.TakeId, "too busy");

            TakeRecord again = await (await bank.BeginAsync(TakeFixtures.Plan(seed: 2))).CommitAsync([("audio", TakeFixtures.Bytes("the same sound"))]);

            Assert.Equal(other.TakeId, again.TakeId);
            Assert.True(bank.GetTake(one.TakeId).Tombstoned);
            Assert.Equal("too busy", bank.GetTake(one.TakeId).TombstoneReason);

            TakeRecord back = await (await bank.BeginAsync(TakeFixtures.Plan(seed: 1))).CommitAsync([("audio", TakeFixtures.Bytes("the same sound"))]);   // its own content written again
            Assert.Equal(one.TakeId, back.TakeId);
            Assert.False(back.Tombstoned);
            Assert.Equal(one.Created, back.Created);   // as it is today: the time it was first made
        }
        finally { TakeFixtures.Cleanup(root); }
    }
}
