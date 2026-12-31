using Ample.Core.Abstractions;

namespace Ample.Testing;

/// <summary>Wraps a file system and tells the test just before a file is read whole or deleted, so a test can stop an operation halfway and do something in between.</summary>
/// <param name="inner">The file system that does the work.</param>
public sealed class HookedFileSystem(IFileSystem inner) : IFileSystem
{
    /// <summary>Gets or sets what is called, with the path, just before the text of a file is read whole (not for a peek).</summary>
    public Action<string>? BeforeRead { get; set; }

    /// <summary>Gets or sets what is called, with the path, just before a file is looked at without holding up a save (a peek).</summary>
    public Action<string>? BeforePeek { get; set; }

    /// <summary>Gets or sets what is called, with the path, just before a file is deleted.</summary>
    public Action<string>? BeforeDelete { get; set; }

    /// <inheritdoc />
    public ValueTask<string> ReadAllTextAsync(string path, CancellationToken cancellationToken)
    {
        BeforeRead?.Invoke(path);
        return inner.ReadAllTextAsync(path, cancellationToken);
    }

    /// <inheritdoc />
    public void DeleteFile(string path)
    {
        BeforeDelete?.Invoke(path);
        inner.DeleteFile(path);
    }

    /// <inheritdoc />
    public ValueTask<string> PeekTextAsync(string path, CancellationToken cancellationToken)
    {
        BeforePeek?.Invoke(path);
        return inner.PeekTextAsync(path, cancellationToken);
    }

    /// <inheritdoc />
    public bool FileExists(string path) => inner.FileExists(path);

    /// <inheritdoc />
    public bool DirectoryExists(string path) => inner.DirectoryExists(path);

    /// <inheritdoc />
    public ValueTask<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken) => inner.ReadAllBytesAsync(path, cancellationToken);

    /// <inheritdoc />
    public ValueTask WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken) => inner.WriteAllTextAsync(path, contents, cancellationToken);

    /// <inheritdoc />
    public ValueTask WriteAllBytesDurableAsync(string path, ReadOnlyMemory<byte> contents, CancellationToken cancellationToken) =>
        inner.WriteAllBytesDurableAsync(path, contents, cancellationToken);

    /// <inheritdoc />
    public Stream OpenRead(string path) => inner.OpenRead(path);

    /// <inheritdoc />
    public Stream CreateDurableWriteStream(string path) => inner.CreateDurableWriteStream(path);

    /// <inheritdoc />
    public Stream CreateWriteStream(string path) => inner.CreateWriteStream(path);

    /// <inheritdoc />
    public Stream OpenAppend(string path) => inner.OpenAppend(path);

    /// <inheritdoc />
    public void CreateDirectory(string path) => inner.CreateDirectory(path);

    /// <inheritdoc />
    public void Move(string source, string destination, bool overwrite) => inner.Move(source, destination, overwrite);

    /// <inheritdoc />
    public void MoveDirectory(string source, string destination) => inner.MoveDirectory(source, destination);

    /// <inheritdoc />
    public void DeleteDirectory(string path, bool recursive) => inner.DeleteDirectory(path, recursive);

    /// <inheritdoc />
    public IReadOnlyList<string> GetFiles(string directory) => inner.GetFiles(directory);

    /// <inheritdoc />
    public IReadOnlyList<string> GetDirectories(string directory) => inner.GetDirectories(directory);

    /// <inheritdoc />
    public void FlushDirectory(string directory) => inner.FlushDirectory(directory);

    /// <inheritdoc />
    public long GetFreeSpace(string path) => inner.GetFreeSpace(path);

    /// <inheritdoc />
    public string? GetLinkTarget(string path) => inner.GetLinkTarget(path);

    /// <inheritdoc />
    public IDisposable? TryLockFile(string path) => inner.TryLockFile(path);
}
