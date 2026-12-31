using System.Text;
using Ample.Core.Abstractions;

namespace Ample.Audio.IO;

/// <summary>The real file system.</summary>
public sealed class PhysicalFileSystem : IFileSystem
{
    /// <inheritdoc />
    public bool FileExists(string path) => File.Exists(path);

    /// <inheritdoc />
    public bool DirectoryExists(string path) => Directory.Exists(path);

    /// <inheritdoc />
    public async ValueTask<string> ReadAllTextAsync(string path, CancellationToken cancellationToken) => await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> PeekTextAsync(string path, CancellationToken cancellationToken) => await AtomicFile.ReadSharedAsync(path, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken) => await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken) =>
        await File.WriteAllTextAsync(path, contents, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask WriteAllBytesDurableAsync(string path, ReadOnlyMemory<byte> contents, CancellationToken cancellationToken)
    {
        await using FileStream stream = new(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
        await stream.WriteAsync(contents, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    /// <inheritdoc />
    public Stream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);

    /// <inheritdoc />
    public Stream CreateDurableWriteStream(string path) => new DurableStream(path);

    /// <inheritdoc />
    public Stream CreateWriteStream(string path) => new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

    /// <inheritdoc />
    public Stream OpenAppend(string path) => new AppendStream(path);

    /// <inheritdoc />
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    /// <inheritdoc />
    public void Move(string source, string destination, bool overwrite)
    {
        // a replace waits for a reader of the destination: replacing the project file under load returned a 500 for that
        if (overwrite) AtomicFile.MoveOver(source, destination);
        else File.Move(source, destination, overwrite: false);
    }

    /// <inheritdoc />
    public void MoveDirectory(string source, string destination) => Directory.Move(source, destination);

    /// <inheritdoc />
    public void DeleteFile(string path) => File.Delete(path);

    /// <inheritdoc />
    public bool TryCreateNew(string path)
    {
        try
        {
            using FileStream made = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return true;
        }
        catch (IOException) when (File.Exists(path) || Directory.Exists(path))
        {
            return false;   // the file system refused: something is there
        }
    }

    /// <inheritdoc />
    public void DeleteDirectory(string path, bool recursive) => Directory.Delete(path, recursive);

    /// <inheritdoc />
    public IReadOnlyList<string> GetFiles(string directory) => [.. Directory.GetFiles(directory).Order(StringComparer.Ordinal)];

    /// <inheritdoc />
    public IReadOnlyList<string> GetDirectories(string directory) => [.. Directory.GetDirectories(directory).Order(StringComparer.Ordinal)];

    /// <inheritdoc />
    public void FlushDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = FolderFlush.Try(directory, out _);   // best effort: who needs to know that it was done uses FolderFlush.Need
    }

    /// <inheritdoc />
    public long GetFreeSpace(string path)
    {
        string root = Path.GetPathRoot(Path.GetFullPath(path)) ?? Path.GetFullPath(path);
        return new DriveInfo(root).AvailableFreeSpace;
    }

    /// <inheritdoc />
    public string? GetLinkTarget(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        // where the link really ends: a link in a folder on the way to its target is followed too (ProjectPath.Physical)
        return info.LinkTarget is null ? null : ProjectPath.Physical(path);
    }

    /// <inheritdoc />
    public IDisposable? TryLockFile(string path)
    {
        try
        {
            return new HeldLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException)
        {
            return null;
        }
    }

    private sealed class DurableStream(string path) : FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough | FileOptions.Asynchronous)
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Flush(flushToDisk: true);
            }

            base.Dispose(disposing);
        }
    }

    private sealed class AppendStream(string path) : FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough)
    {
        public override void Flush() => Flush(flushToDisk: true);
    }

    private sealed class HeldLock(FileStream stream) : IDisposable
    {
        public void Dispose() => stream.Dispose();
    }
}
