using System.Collections.Concurrent;
using System.Reflection;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// A store that is thrown away after the run (a CLI build without --cache) writes its takes plain and does not flush them to the device
/// (plan D, 2026-12-19): the flush of each take cost more than its write. Every other store keeps its durable writes.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class ThrowAwayStoreTests
{

    /// <summary>Counts the calls of the file system it passes on.</summary>
    public class Counting : DispatchProxy
    {
        public IFileSystem Inner { get; set; } = null!;

        public ConcurrentDictionary<string, int> Calls { get; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.AddOrUpdate(targetMethod!.Name, 1, (_, n) => n + 1);
            try
            {
                return targetMethod.Invoke(Inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }
    }

    private static byte[] Tone() => Wav.Encode([.. Enumerable.Range(0, 44100).Select(i => (short)(i % 2000))], 44100);

    [Theory]
    [InlineData(TakeStore.ThrowAway, 0)]
    [InlineData(TakeStore.PlainForNow, 1)]
    [InlineData(TakeStore.AsConfigured, 1)]
    public async Task Only_a_store_that_is_thrown_away_skips_the_flush(TakeStore store, int durable)
    {
        IFileSystem fs = DispatchProxy.Create<IFileSystem, Counting>();
        Counting counting = (Counting)(object)fs;
        counting.Inner = new PhysicalFileSystem();
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync(fs);
        TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan());
        counting.Calls.Clear();
        TakeRecord take = await ticket.CommitAsync([("audio", new MemoryStream(Tone()))], "{}", store, CancellationToken.None);

        // a packed store writes the plain take and then its packed copy: two durable writes
        Assert.Equal(durable, Math.Min(1, counting.Calls.GetValueOrDefault(nameof(IFileSystem.CreateDurableWriteStream))));
        Assert.Equal(1 - durable, counting.Calls.GetValueOrDefault(nameof(IFileSystem.CreateWriteStream)));
        Assert.Equal(store != TakeStore.AsConfigured, bank.IsPlainWav(take.Data[0].DataId));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TakeFixtures.Cleanup(root);
    }

    // a player stages each song in a temporary folder and builds its notes into a takebank there: waiting for the disk on every take cost seconds at each open
    // (Transcendence: 5.3 s to open, 2.1 s without), and nothing in that folder has to survive a power cut
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_scratch_takebank_writes_its_takes_without_waiting_for_the_disk(bool scratch)
    {
        IFileSystem fs = DispatchProxy.Create<IFileSystem, Counting>();
        Counting counting = (Counting)(object)fs;
        counting.Inner = new PhysicalFileSystem();
        string root = Path.Combine(Directory.CreateTempSubdirectory("ample-bank-").FullName, "proj");
        using (OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), root, "scratch test"))
        {
            Assert.NotNull(project);
        }

        FakeClock clock = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
        Takebank bank = scratch ? Takebank.OpenScratch(fs, clock, root) : Takebank.Open(fs, clock, root);
        TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan());
        counting.Calls.Clear();
        TakeRecord take = await ticket.CommitAsync([("audio", new MemoryStream(Tone()))], "{}", TakeStore.AsConfigured, CancellationToken.None);

        int waits = counting.Calls.GetValueOrDefault(nameof(IFileSystem.CreateDurableWriteStream))
            + counting.Calls.GetValueOrDefault(nameof(IFileSystem.WriteAllBytesDurableAsync))
            + counting.Calls.GetValueOrDefault(nameof(IFileSystem.FlushDirectory));
        if (scratch) Assert.Equal(0, waits);
        else Assert.True(waits > 0, "a takebank the person keeps waits for the disk");
        using (Stream data = bank.OpenData(take.Data[0].DataId))
        using (MemoryStream copy = new())
        {
            data.CopyTo(copy);
            Assert.Equal(Tone(), copy.ToArray());   // what was written reads back
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TakeFixtures.Cleanup(root);
    }
}
