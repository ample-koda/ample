using System.Security.Cryptography;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

public sealed class FileHashCacheTests
{
    [Fact]
    public void The_hash_is_the_sha256_of_the_bytes_and_follows_a_changed_file()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ample-hash-{Guid.NewGuid():N}.bin");
        try
        {
            byte[] first = [1, 2, 3, 4, 5, 6, 7, 8];
            File.WriteAllBytes(path, first);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(first)), FileHashCache.Sha256Hex(path));
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(first)), FileHashCache.Sha256Hex(path));

            byte[] second = [8, 7, 6, 5, 4, 3, 2, 1];   // same length, another content and last-write time
            File.WriteAllBytes(path, second);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(second)), FileHashCache.Sha256Hex(path));

            File.WriteAllBytes(path, [9, 9, 9]);   // another length
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(new byte[] { 9, 9, 9 })), FileHashCache.Sha256Hex(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // eight callers that ask for one file while its first read is under way get that read's hash: the file is read once (the gm instruments of an exact open
    // each read the same SoundFont at once, 2026-12-21)
    [Fact]
    public async Task Callers_that_ask_while_a_file_is_read_wait_for_that_read()
    {
        string path = Path.GetFullPath(Path.Combine(Path.GetTempPath(), $"ample-hash-{Guid.NewGuid():N}.bin"));
        byte[] bytes = [3, 1, 4, 1, 5, 9, 2, 6];
        File.WriteAllBytes(path, bytes);
        using ManualResetEventSlim gate = new(false);
        int entered = 0;
        Action<string> hold = p =>
        {
            if (p != path) return;   // another test's file
            Interlocked.Increment(ref entered);
            gate.Wait(TimeSpan.FromSeconds(30));
        };
        FileHashCache.BeforeRead += hold;
        try
        {
            Task<string> first = Task.Factory.StartNew(() => FileHashCache.Sha256Hex(path), TaskCreationOptions.LongRunning);
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            while (Volatile.Read(ref entered) == 0 && clock.Elapsed < TimeSpan.FromSeconds(30)) Thread.Yield();   // test-pattern-ok: liveness bound only
            int asked = 0;
            Task<string>[] others = [.. Enumerable.Range(0, 7).Select(_ => Task.Factory.StartNew(
                () =>
                {
                    Interlocked.Increment(ref asked);
                    return FileHashCache.Sha256Hex(path);
                },
                TaskCreationOptions.LongRunning))];

            // the others are on their way while the first read is held; reading themselves, they would come in here too
            clock.Restart();
            while ((Volatile.Read(ref asked) < 7 || clock.Elapsed < TimeSpan.FromMilliseconds(300)) && Volatile.Read(ref entered) < 8
                && clock.Elapsed < TimeSpan.FromSeconds(30))
            {
                Thread.Yield();   // test-pattern-ok: liveness bound only
            }

            gate.Set();
            string expected = Convert.ToHexStringLower(SHA256.HashData(bytes));
            Assert.Equal(expected, await first);
            Assert.All(await Task.WhenAll(others), hash => Assert.Equal(expected, hash));
            Assert.Equal(1, FileHashCache.Reads[path]);
        }
        finally
        {
            gate.Set();
            FileHashCache.BeforeRead -= hold;
            File.Delete(path);
        }
    }
}
