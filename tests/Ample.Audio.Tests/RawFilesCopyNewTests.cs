using Ample.Audio.IO;

namespace Ample.Audio.Tests;

/// <summary>The copy of a library import: a new file only, never a replaced one, and no temporary file left behind.</summary>
public sealed class RawFilesCopyNewTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-copy-new-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    [Fact]
    public async Task A_new_file_gets_the_bytes_and_no_temporary_file_stays()
    {
        string source = Path.Combine(folder, "a.wav"), target = Path.Combine(folder, "b.wav");
        await File.WriteAllBytesAsync(source, [1, 2, 3, 4]);
        await RawFiles.CopyNewAsync(source, target, CancellationToken.None);
        Assert.Equal([1, 2, 3, 4], await File.ReadAllBytesAsync(target));
        Assert.Equal(["a.wav", "b.wav"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_existing_file_is_never_replaced_and_the_temporary_file_is_removed()
    {
        string source = Path.Combine(folder, "a.wav"), target = Path.Combine(folder, "b.wav");
        await File.WriteAllBytesAsync(source, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(target, [9]);
        await Assert.ThrowsAnyAsync<IOException>(async () => await RawFiles.CopyNewAsync(source, target, CancellationToken.None));
        Assert.Equal([9], await File.ReadAllBytesAsync(target));
        Assert.Equal(["a.wav", "b.wav"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_missing_source_leaves_nothing()
    {
        string target = Path.Combine(folder, "b.wav");
        await Assert.ThrowsAnyAsync<IOException>(async () => await RawFiles.CopyNewAsync(Path.Combine(folder, "gone.wav"), target, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(folder));
    }
}
