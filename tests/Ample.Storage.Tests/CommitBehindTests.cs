using System.Text;
using Ample.Audio.IO;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// A take committed behind its caller (plan D step 6, <see cref="TakeTicket.CommitBehind"/>): every reader of the process finds it before it is written,
/// and the clean-up leaves the content of a pending take alone.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class CommitBehindTests
{
    private static MemoryStream Buffer(byte[] bytes) => new(bytes, 0, bytes.Length, false, true);

    private static byte[] ReadAll(Stream s)
    {
        using (s)
        {
            using MemoryStream ms = new();
            s.CopyTo(ms);
            return ms.ToArray();
        }
    }

    [Fact]
    public async Task Another_takebank_object_of_the_project_reads_a_pending_take_and_its_bytes_before_they_are_written()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            byte[] audio = Encoding.UTF8.GetBytes("bytes on their way to the writer");
            TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan());
            PendingCommit pending = ticket.CommitBehind([("audio", Buffer(audio))], "{}", TakeStore.AsConfigured, () => go.Task, CancellationToken.None)!;

            Takebank other = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);
            TakeRecord seen = other.GetTake(pending.TakeId);
            Assert.Equal(audio, ReadAll(other.OpenData(seen.Data[0].DataId)));
            Assert.Equal(audio, ReadAll(other.OpenDataSeekable(seen.Data[0].DataId, () => new MemoryStream(), CancellationToken.None)));
            Assert.True(other.DataExists(seen.Data[0].DataId));
            Assert.Empty(other.ListTakes());   // no row yet: another process sees nothing until the write

            go.SetResult();
            TakeRecord written = await pending.Written.WaitAsync(TimeSpan.FromMinutes(1));
            Assert.Equal(pending.TakeId, written.TakeId);
            Assert.Equal(0, bank.PendingCount);
            Assert.Single(other.ListTakes());
            Assert.Equal(audio, ReadAll(other.OpenData(written.Data[0].DataId)));
        }
        finally { TakeFixtures.Cleanup(root); }
    }

    // a failed task as a start value is replaced and never waited for: the finalizer then reports it, once for each take
    [Fact]
    public void A_write_that_is_not_there_yet_is_no_failed_task()
    {
        PendingCommit pending = new("take");
        Assert.Throws<InvalidOperationException>(() => { _ = pending.Written; });
    }

    [Fact]
    public async Task The_clean_up_does_not_remove_a_file_whose_content_a_pending_take_names()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            byte[] audio = Encoding.UTF8.GetBytes("content that is on disk already, with no take");
            string dataId = await bank.PutDataAsync(Buffer(audio));   // an orphan: the next put of the same bytes adopts it
            TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan());
            PendingCommit pending = ticket.CommitBehind([("audio", Buffer(audio))], "{}", TakeStore.AsConfigured, () => go.Task, CancellationToken.None)!;

            Takebank cleaner = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);
            long onDisk = cleaner.DiskSizeOfData(dataId);
            cleaner.RemoveData(dataId);
            Assert.Equal(onDisk, cleaner.DiskSizeOfData(dataId));   // still there while the take waits for the writer
            go.SetResult();
            await pending.Written.WaitAsync(TimeSpan.FromMinutes(1));
            Assert.Equal(audio, ReadAll(bank.OpenData(dataId)));
        }
        finally { TakeFixtures.Cleanup(root); }
    }
}
