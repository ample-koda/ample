using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Audio.Tracker;

/// <summary>A file that a tracker read, as an identity names it.</summary>
/// <param name="Path">The path in the project, with <c>/</c>.</param>
/// <param name="Full">The full path on this machine; the same as <paramref name="Path"/> for a file that was sent as bytes.</param>
/// <param name="Sha256">The lower-case hex sha-256 of the file.</param>
public sealed record TrackerFile(string Path, string Full, string Sha256);

/// <summary>
/// Where the files of a tracker come from: the folder of the project, or the files a page sent (Lite). Every path is checked here (<see cref="EngineFiles.Resolve"/>); a refused
/// path is an <see cref="AmpleException"/>, a file that is not there is null.
/// </summary>
internal abstract class TrackerFileReader
{
    /// <summary>A test: called with the full path after a file was read and before it is checked that it stayed the same.</summary>
    internal static readonly AsyncLocal<Action<string>?> AfterRead = new();

    /// <summary>A test: called with the full path when the file is open and its length was looked at, before its bytes are read.</summary>
    internal static readonly AsyncLocal<Action<string>?> BeforeBytes = new();

    /// <summary>Gets the name of the place, so that two projects never share what was read.</summary>
    public abstract string Scope { get; }

    /// <summary>The full path of a file, or null when it is not there.</summary>
    /// <param name="path">The path in the project.</param>
    /// <returns>The path.</returns>
    public abstract string? Find(string path);

    /// <summary>The hash of a file that is there, from memory when it did not change. No more than the limit is ever read.</summary>
    /// <param name="path">The path in the project.</param>
    /// <param name="most">The most bytes.</param>
    /// <returns>The sha-256, or null when the file is not there.</returns>
    /// <exception cref="AmpleException">AMP5810: the file is larger.</exception>
    public abstract string? Hash(string path, long most);

    /// <summary>The bytes of a file and their hash, or null when it is not there. No more than the limit is ever read, also of a file that grows or is
    /// replaced meanwhile.</summary>
    /// <param name="path">The path in the project.</param>
    /// <param name="most">The most bytes.</param>
    /// <returns>The bytes and the file.</returns>
    public abstract (byte[] Bytes, TrackerFile File)? Read(string path, long most);

    /// <summary>The sound of bytes that are not a WAV, as WAV bytes; null when this place cannot decode it. It takes the bytes that were read, never the path: the file
    /// may be another one by now.</summary>
    /// <param name="bytes">The bytes of the file.</param>
    /// <param name="name">Its name, for a message.</param>
    /// <param name="most">The most bytes of the WAV.</param>
    /// <param name="token">Ends the decoder.</param>
    /// <returns>The WAV bytes.</returns>
    public abstract byte[]? Decode(byte[] bytes, string name, long most, CancellationToken token);

    /// <summary>The reader of the files that a length or a render is worked out from.</summary>
    /// <param name="files">The files.</param>
    /// <returns>The reader.</returns>
    public static TrackerFileReader Of(BuildFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return files.ProjectRoot.Length > 0 ? new OnDisk(files.ProjectRoot, files.Above, files.AboveAt, files.AboveOpen) : new Sent(files.ReadBytes);
    }

    /// <summary>The refusal of a file over the limit.</summary>
    /// <param name="path">The path in the project.</param>
    /// <param name="length">Its length.</param>
    /// <param name="most">The limit.</param>
    /// <returns>The exception.</returns>
    protected static AmpleException TooLarge(string path, long length, long most) =>
        new("AMP5810", FormattableString.Invariant($"\"{path}\" has {length} bytes; a tracker reads at most {most}."));

    private sealed class OnDisk(string projectRoot, string? above, Func<string, string>? aboveAt, Func<string, FileStream>? aboveOpen) : TrackerFileReader
    {
        private const int Attempts = 3;

        public override string Scope { get; } = Path.GetFullPath(projectRoot) + (above is null ? string.Empty : "|" + Path.GetFullPath(above));

        public override string? Find(string path) => At(path)?.Full;

        // the file, and whether the host opens it (it lies in the folder of a proposal that somebody else may write in)
        private (string Full, bool Held)? At(string path)
        {
            if (above is not null && (aboveAt is null ? EngineFiles.Resolve(above, path) : aboveAt(path)) is { } newer && File.Exists(newer)) return (newer, aboveOpen is not null);
            string full = EngineFiles.Resolve(projectRoot, path);
            return File.Exists(full) ? (full, false) : null;
        }

        public override string? Hash(string path, long most)
        {
            if (At(path) is not { } at) return null;
            if (at.Held) return Read(path, most)?.File.Sha256;
            string full = at.Full;
            long length = new FileInfo(full).Length;
            if (length > most) throw TooLarge(path, length, most);
            return FileHashCache.Sha256Within(full, most) ?? throw TooLarge(path, most + 1, most);
        }

        // steady: a file that is written while it is read is read again, so the hash is always that of the bytes in hand
        public override (byte[] Bytes, TrackerFile File)? Read(string path, long most)
        {
            for (int attempt = 1; ; attempt++)
            {
                if (At(path) is not ({ } full, bool held)) return null;
                (byte[] bytes, long written, bool steady) = Bytes(full, path, most, held ? aboveOpen : null);
                if (steady)
                {
                    string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                    FileHashCache.Learn(full, bytes.LongLength, written, hash);   // what was read counts, also when an older file had this length and time
                    return (bytes, new TrackerFile(path, full, hash));
                }

                FileHashCache.Forget(full);
                if (attempt == Attempts) throw new AmpleException("AMP5810", $"\"{path}\" keeps changing while it is read. Build again when it is saved.");
            }
        }

        // from one open handle, at most one byte more than its length: that byte says that it grew, and nothing is reserved for what is not there yet
        private static (byte[] Bytes, long Written, bool Steady) Bytes(string full, string path, long most, Func<string, FileStream>? open)
        {
            using FileStream stream = open?.Invoke(full) ?? new(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            long length = stream.Length;
            if (length > most) throw TooLarge(path, length, most);
            Stamp before = Stamp.Of(stream);
            BeforeBytes.Value?.Invoke(full);
            byte[] bytes = new byte[length];
            int got = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            bool whole = got == bytes.Length && stream.ReadByte() < 0;
            AfterRead.Value?.Invoke(full);
            // the path still leads to the file in hand, and nobody wrote in it
            FileInfo now = new(full);
            return (bytes, before.Written.Ticks, whole && Stamp.Of(stream) == before && now.Exists && Stamp.Of(now) == before);
        }

        public override byte[]? Decode(byte[] bytes, string name, long most, CancellationToken token) => AudioFile.DecodeWav(bytes, name, most, token);

        // the time a file was made tells a file that was put in its place from the one that was there, also with the same length and time of writing
        private readonly record struct Stamp(long Length, DateTime Written, DateTime Made)
        {
            public static Stamp Of(FileStream stream) =>
                new(stream.Length, File.GetLastWriteTimeUtc(stream.SafeFileHandle), File.GetCreationTimeUtc(stream.SafeFileHandle));

            public static Stamp Of(FileInfo file) => new(file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc);
        }
    }

    private sealed class Sent(Func<string, byte[]?> read) : TrackerFileReader
    {
        public override string Scope => string.Empty;

        public override string? Find(string path) => read(path) is null ? null : path;

        public override string? Hash(string path, long most) => Read(path, most)?.File.Sha256;

        public override (byte[] Bytes, TrackerFile File)? Read(string path, long most)
        {
            if (read(path) is not { } bytes) return null;
            if (bytes.LongLength > most) throw TooLarge(path, bytes.LongLength, most);
            return (bytes, new TrackerFile(path, path, Convert.ToHexStringLower(SHA256.HashData(bytes))));
        }

        public override byte[]? Decode(byte[] bytes, string name, long most, CancellationToken token) => null;
    }
}
