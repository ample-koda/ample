using System.Security.Cryptography;
using Ample.Audio.IO;

namespace Ample.Audio.Engine;

// the one part of a paste that writes files: here with the other code that may write them directly (BlackBoxTests)
public sealed partial class BlockFileScan
{
    /// <summary>Writes the files, all of them or none: when one cannot be written the ones before it go again. Nothing in the project is replaced.</summary>
    /// <param name="copies">The files.</param>
    /// <param name="toRoot">The folder of the project.</param>
    /// <param name="token">Cancels the work.</param>
    /// <returns>What was made, files before the folders they are in: for <see cref="TakeBack"/>.</returns>
    /// <exception cref="IOException">A file changed since the paste was worked out, its place was taken, or it could not be written.</exception>
    public static IReadOnlyList<string> Write(IReadOnlyList<BlockFileCopy> copies, string toRoot, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(copies);
        PhysicalFileSystem fs = new();
        List<string> made = [], folders = [];
        try
        {
            foreach (BlockFileCopy c in copies)
            {
                token.ThrowIfCancellationRequested();
                string full = Place(fs, toRoot, c.Destination);
                for (string? up = Path.GetDirectoryName(full); up is not null && !Directory.Exists(up); up = Path.GetDirectoryName(up)) folders.Add(up);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                if (Place(fs, toRoot, c.Destination) != full) throw new IOException($"{c.Destination} is not a place in the project.");   // again, after the folder was made
                string part;
                using (FileStream target = AtomicFile.CreateTemp(full, out part))
                {
                    try
                    {
                        if (CopyAndHash(c.Source, target, token) != c.Sha) throw new IOException($"{Path.GetFileName(c.Source)} changed while it was copied.");
                    }
                    catch
                    {
                        target.Dispose();
                        AtomicFile.TryDelete(part);
                        throw;
                    }
                }

                AtomicFile.MoveOrDelete(part, full, overwrite: false);
                made.Add(full);
            }

            return Made();
        }
        catch
        {
            TakeBack(Made());
            throw;
        }

        List<string> Made() => [.. made, .. folders.Distinct().OrderByDescending(f => f.Length)];
    }

    private static string CopyAndHash(string source, FileStream target, CancellationToken token)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using FileStream read = File.OpenRead(source);
        byte[] part = new byte[1 << 20];
        for (int n = read.Read(part); n > 0; n = read.Read(part))
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(part, 0, n);
            target.Write(part, 0, n);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
