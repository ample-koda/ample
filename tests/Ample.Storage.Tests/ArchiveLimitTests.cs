using System.IO.Compression;
using System.Text;
using Ample.Core.Abstractions;
using Ample.Storage.Backup;

namespace Ample.Core.Tests;

/// <summary>Security finding 173: a small archive could fill the memory with its manifest or the drive with its files. Every size is held to a limit before it is used.</summary>
[Trait("Category", "Backup")]
public sealed class ArchiveLimitTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-archive-limit-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static BackupManifest Listing(params long[] sizes) => new(
        1, "id", Guid.Empty, "p", DateTimeOffset.UnixEpoch, false, [.. sizes.Select((s, i) => new BackupEntry($"f{i}", new string('0', 64), s))]);

    private string Zip(string name, params (string Entry, Action<Stream> Write)[] entries)
    {
        string file = Path.Combine(folder, name);
        using ZipArchive zip = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach ((string entry, Action<Stream> write) in entries)
        {
            using Stream s = zip.CreateEntry(entry, CompressionLevel.Fastest).Open();
            write(s);
        }

        return file;
    }

    private static void Zeros(Stream s, long bytes)
    {
        byte[] block = new byte[1 << 20];
        for (long left = bytes; left > 0; left -= block.Length) s.Write(block, 0, (int)Math.Min(left, block.Length));
    }

    [Fact]
    public void A_manifest_past_its_limit_is_refused_without_being_read_into_memory()
    {
        string file = Zip("bomb.zip", ("manifest.json", s => Zeros(s, 400L << 20)));
        Assert.InRange(new FileInfo(file).Length, 1, 8L << 20);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal("AMP5302", Assert.Throws<AmpleException>(() => Archive.ReadManifest(file)).DiagnosticCode);
        // the old reader made a text of the whole entry (2 bytes a character, twice while it grew): more than 800 MB
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 400L << 20);
    }

    [Fact]
    public void The_number_and_the_total_size_of_the_files_are_limited()
    {
        Archive.CheckLimits(Listing(1, 2, 3), 3, 6);
        Assert.Equal("AMP5302", Assert.Throws<AmpleException>(() => Archive.CheckLimits(Listing(1, 2, 3), 2, 6)).DiagnosticCode);
        Assert.Equal("AMP5302", Assert.Throws<AmpleException>(() => Archive.CheckLimits(Listing(1, 2, 4), 3, 6)).DiagnosticCode);
        Assert.Equal("AMP5302", Assert.Throws<AmpleException>(() => Archive.CheckLimits(Listing(long.MaxValue, long.MaxValue), 3, 6)).DiagnosticCode);
        Assert.Equal("AMP5302", Assert.Throws<AmpleException>(() => Archive.CheckLimits(Listing(5, -4, 5), 3, 6)).DiagnosticCode);
    }

    private string Listed(long listed)
    {
        string manifest = "{\"format\":1,\"projectId\":\"" + Guid.NewGuid() + "\",\"projectName\":\"p\",\"created\":\"2026-12-23T00:00:00Z\","
            + "\"includesTakes\":false,\"entries\":[{\"path\":\"big.bin\",\"hash\":\"" + new string('0', 64) + "\",\"size\":" + listed + "}]}";
        return Zip("size.zip", ("manifest.json", s => s.Write(Encoding.UTF8.GetBytes(manifest))), ("files/big.bin", s => Zeros(s, 5L << 20)));
    }

    [Theory]
    [InlineData(10L)]
    [InlineData(1L << 50)]
    public void A_file_that_is_not_the_size_the_manifest_says_or_does_not_fit_writes_nothing(long listed)
    {
        string file = Listed(listed);
        string target = Path.Combine(folder, "imported");
        AmpleException refused = Assert.Throws<AmpleException>(() => Archive.Import(file, target, false));
        Assert.Equal("AMP5302", refused.DiagnosticCode);
        Assert.Contains("larger", refused.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(target));
        Assert.Empty(Directory.GetDirectories(folder));
    }

    [Fact]
    public void An_archive_that_does_not_fit_on_the_drive_is_refused_for_a_folder_that_is_not_there_yet()
    {
        string target = Path.Combine(folder, "new", "deeper", "imported");
        long free = Assert.NotNull(Archive.FreeSpace(target));
        if (free < Archive.MaxTotalBytes)   // else the total limit refuses it first
        {
            AmpleException refused = Assert.Throws<AmpleException>(() => Archive.Import(Listed(free), target, false));
            Assert.Equal("AMP5302", refused.DiagnosticCode);
            Assert.Contains("MB free", refused.Message, StringComparison.Ordinal);
        }

        Assert.Empty(Directory.GetDirectories(folder));
    }
}
