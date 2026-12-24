using Ample.Core.Abstractions;

namespace Ample.Storage.Takes;

/// <summary>
/// A file system for a takebank that is thrown away when its folder goes (the temporary stage of a player): a durable write is a plain write and a folder is not flushed,
/// because nothing in it has to survive a power cut. Everything else is the inner file system's.
/// </summary>
/// <param name="inner">The file system written through.</param>
internal sealed class ScratchFileSystem(IFileSystem inner) : IFileSystem
{
    /// <inheritdoc />
    public bool FileExists(string path) => inner.FileExists(path);

    /// <inheritdoc />
    public bool DirectoryExists(string path) => inner.DirectoryExists(path);

    /// <inheritdoc />
    public ValueTask<string> ReadAllTextAsync(string path, CancellationToken cancellationToken) => inner.ReadAllTextAsync(path, cancellationToken);

    /// <inheritdoc />
    public ValueTask<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken) => inner.ReadAllBytesAsync(path, cancellationToken);

    /// <inheritdoc />
    public ValueTask WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken) => inner.WriteAllTextAsync(path, contents, cancellationToken);

    /// <inheritdoc />
    public async ValueTask WriteAllBytesDurableAsync(string path, ReadOnlyMemory<byte> contents, CancellationToken cancellationToken)
    {
        await using Stream stream = inner.CreateWriteStream(path);
        await stream.WriteAsync(contents, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Stream OpenRead(string path) => inner.OpenRead(path);

    /// <inheritdoc />
    public Stream CreateDurableWriteStream(string path) => inner.CreateWriteStream(path);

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
    public void DeleteFile(string path) => inner.DeleteFile(path);

    /// <inheritdoc />
    public void DeleteDirectory(string path, bool recursive) => inner.DeleteDirectory(path, recursive);

    /// <inheritdoc />
    public IReadOnlyList<string> GetFiles(string directory) => inner.GetFiles(directory);

    /// <inheritdoc />
    public IReadOnlyList<string> GetDirectories(string directory) => inner.GetDirectories(directory);

    /// <inheritdoc />
    public void FlushDirectory(string directory)
    {
        // nothing to keep: the folder is thrown away
    }

    /// <inheritdoc />
    public long GetFreeSpace(string path) => inner.GetFreeSpace(path);

    /// <inheritdoc />
    public string? GetLinkTarget(string path) => inner.GetLinkTarget(path);

    /// <inheritdoc />
    public IDisposable? TryLockFile(string path) => inner.TryLockFile(path);
}
