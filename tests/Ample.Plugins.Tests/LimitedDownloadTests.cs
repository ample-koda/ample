using Ample.Plugins.Package;

namespace Ample.Plugins.Tests;

/// <summary>A pack is counted while it is downloaded (security finding 183, SA-11): an answer without a length no longer fills the disk first.</summary>
public sealed class LimitedDownloadTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-limited-").FullName;

    private string Target => Path.Combine(folder, "pack.zip");

    public void Dispose() => Directory.Delete(folder, true);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(99_999)]
    [InlineData(100_000)]
    public async Task An_answer_within_the_limit_is_whole(int length)
    {
        byte[] data = new byte[length];
        new Random(5).NextBytes(data);
        Assert.True(await LimitedDownload.ToFileAsync(new MemoryStream(data), Target, 100_000, CancellationToken.None));
        byte[] written = await File.ReadAllBytesAsync(Target);
        Assert.True(data.AsSpan().SequenceEqual(written));
    }

    [Fact]
    public async Task An_answer_that_never_ends_stops_at_the_limit()
    {
        EndlessStream answer = new();
        Assert.False(await LimitedDownload.ToFileAsync(answer, Target, 100_000, CancellationToken.None));
        Assert.InRange(new FileInfo(Target).Length, 0, 100_000);
        Assert.InRange(answer.Given, 100_001, 1_000_000);   // read on for one piece at most, not to the end
    }

    [Fact]
    public async Task A_file_that_is_already_there_is_not_replaced()
    {
        await File.WriteAllTextAsync(Target, "mine");
        await Assert.ThrowsAsync<IOException>(() => LimitedDownload.ToFileAsync(new MemoryStream([1]), Target, 10, CancellationToken.None));
        Assert.Equal("mine", await File.ReadAllTextAsync(Target));
    }

    /// <summary>An answer that has no end; it gives up after 50 MB, so a copy without a limit fails the test instead of filling the disk.</summary>
    private sealed class EndlessStream : Stream
    {
        public long Given { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => Given; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Given > 50_000_000) return 0;
            Given += count;
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
