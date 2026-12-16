using System.Buffers.Binary;
using System.Security.Cryptography;
using Ample.Engine.Engine;
using Ample.Storage.Takes;

namespace Ample.Engine.Segments;

/// <summary>
/// The counters of the persistent tier of the segment cache. The ids follow the metric vocabulary of plan/pulse/performance-ledger.md section 3.1
/// (<c>cache.disk</c> and its parts), so a benchmark record can name them without a table of its own.
/// </summary>
public sealed record SegmentDiskStats
{
    /// <summary>Gets <c>cache.disk.hits</c>: segments read back from disk after a memory miss.</summary>
    public long Hits { get; init; }

    /// <summary>Gets <c>cache.disk.misses</c>: lookups that found no blob for the segment.</summary>
    public long Misses { get; init; }

    /// <summary>Gets <c>cache.disk.writes</c>: segments recorded in the bank (new blob or deduplicated by content).</summary>
    public long Writes { get; init; }

    /// <summary>Gets <c>cache.disk.dedups</c>: writes whose content was in the bank already (nothing new on disk).</summary>
    public long Dedups { get; init; }

    /// <summary>Gets <c>cache.disk.bytesWritten</c>: bytes of blobs that were new (disk bytes, packed).</summary>
    public long BytesWritten { get; init; }

    /// <summary>Gets <c>cache.disk.bytes</c>: bytes the segment blobs take on disk now (a blob shared with a take is not counted).</summary>
    public long BytesOnDisk { get; init; }

    /// <summary>Gets <c>cache.disk.segments</c>: segments the index knows.</summary>
    public int Segments { get; init; }

    /// <summary>Gets <c>cache.disk.evictions</c>: segment rows dropped to stay under the disk budget.</summary>
    public long Evictions { get; init; }

    /// <summary>Gets <c>cache.disk.bytesEvicted</c>: disk bytes given back by evictions and invalidations.</summary>
    public long BytesEvicted { get; init; }

    /// <summary>Gets <c>cache.disk.corrupt</c>: blobs that were missing, unreadable, of the wrong shape or of the wrong hash; the segment was made again.</summary>
    public long Corrupt { get; init; }

    /// <summary>Gets <c>cache.disk.tooLarge</c>: segments not written because one blob would exceed the whole disk budget.</summary>
    public long TooLarge { get; init; }

    /// <summary>Gets <c>cache.disk.writeFailures</c>: writes that failed (the audio was still served from memory).</summary>
    public long WriteFailures { get; init; }
}

/// <summary>The optional second tier of <see cref="SegmentStore"/>: exact segments that survive a restart. Called from worker threads only, never from the audio thread.</summary>
public interface ISegmentDisk
{
    /// <summary>Loads a segment. False (never wrong audio) when it is missing, damaged or of another shape than the one asked for.</summary>
    /// <param name="key">The segment key.</param>
    /// <param name="startFrame">The first frame.</param>
    /// <param name="endFrame">The frame after the last one.</param>
    /// <param name="samples">The channels, exactly <c>end - start</c> samples each.</param>
    /// <returns>True when the segment was read and verified.</returns>
    bool TryLoad(string key, long startFrame, long endFrame, out short[][] samples);

    /// <summary>Records an exact segment. Never throws for a disk problem: the segment stays in memory.</summary>
    /// <param name="key">The segment key.</param>
    /// <param name="startFrame">The first frame.</param>
    /// <param name="endFrame">The frame after the last one.</param>
    /// <param name="samples">The channels.</param>
    void Store(string key, long startFrame, long endFrame, short[][] samples);

    /// <summary>Drops every segment of a key (its inputs changed).</summary>
    /// <param name="key">The segment key.</param>
    void Drop(string key);

    /// <summary>Gets the ranges of the key's segments that overlap <c>[start, end)</c> (not their audio). A tier that cannot say gives none.</summary>
    /// <param name="key">The segment key.</param>
    /// <param name="startFrame">The first frame.</param>
    /// <param name="endFrame">The frame after the last one.</param>
    /// <returns>The ranges, in order of start.</returns>
    IReadOnlyList<SegmentRange> Ranges(string key, long startFrame, long endFrame) => [];

    /// <summary>Drops one segment of a key (it was joined into a coarser one).</summary>
    /// <param name="key">The segment key.</param>
    /// <param name="startFrame">The first frame.</param>
    /// <param name="endFrame">The frame after the last one.</param>
    void Drop(string key, long startFrame, long endFrame) { }

    /// <summary>Gets the counters.</summary>
    /// <returns>A snapshot.</returns>
    SegmentDiskStats Stats();
}

/// <summary>
/// The disk tier on the take bank: one content-addressed blob per segment (a 16 bit PCM WAV, so the bank's packing applies), an owner row per segment in
/// <c>segment_blobs</c> (so the bank's clean-ups do not treat the blob as an orphan), a disk budget with least-recently-used eviction, and a check of every read.
/// </summary>
public sealed class TakebankSegmentDisk : ISegmentDisk
{
    private readonly Takebank bank;
    private readonly int sampleRate;
    private readonly long budgetBytes;
    private readonly object counters = new();
    private long hits, misses, writes, dedups, bytesWritten, evictions, bytesEvicted, corrupt, tooLarge, writeFailures;

    /// <summary>The key a segment has in the bank: the content key with the build of the code that made it, so a segment of another build is never served (#2515 finding).</summary>
    /// <param name="key">The content key.</param>
    /// <returns>The bank key.</returns>
    internal static string BankKey(string key) => EngineBuild.ForSegments() + "|" + key;

    /// <summary>Initializes a new instance of the <see cref="TakebankSegmentDisk"/> class.</summary>
    /// <param name="bank">The take bank that holds the blobs (a writable one).</param>
    /// <param name="sampleRate">The rate of the audio; it is part of every blob, so a blob of another rate is not served.</param>
    /// <param name="budgetBytes">The most disk bytes the segment blobs may take.</param>
    public TakebankSegmentDisk(Takebank bank, int sampleRate, long budgetBytes)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sampleRate, 0);
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        this.bank = bank;
        this.sampleRate = sampleRate;
        this.budgetBytes = budgetBytes;
    }

    /// <inheritdoc />
    public bool TryLoad(string key, long startFrame, long endFrame, out short[][] samples)
    {
        samples = [];
        SegmentBlob? blob;
        try
        {
            blob = bank.FindSegment(BankKey(key), startFrame, endFrame);
        }
        catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            lock (counters) misses++;
            return false;
        }

        if (blob is null)
        {
            lock (counters) misses++;
            return false;
        }

        (short[][]? read, Fault fault) = Verified(blob, endFrame - startFrame);
        if (read is null)
        {
            if (fault == Fault.Passing)
            {
                // the file could not be read now (in use, no access): nothing says it is damaged, so the segment stays
                lock (counters) misses++;
                return false;
            }

            // gone, of another shape or damaged: forget the segment, so the next put writes a good one; the caller makes the audio again.
            // Only a proven wrong hash may delete a file that a take names too.
            try
            {
                long freed = bank.ForgetSegment(BankKey(key), startFrame, endFrame, damaged: fault == Fault.Damaged);
                lock (counters) bytesEvicted += freed;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                // the row stays; the next read fails the same check and falls back the same way
            }

            lock (counters) corrupt++;
            return false;
        }

        lock (counters) hits++;
        samples = read;
        return true;
    }

    /// <inheritdoc />
    public void Store(string key, long startFrame, long endFrame, short[][] samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        byte[] wav = Encode(samples, sampleRate);
        try
        {
            if (wav.Length > budgetBytes)
            {
                lock (counters) tooLarge++;
                return;
            }

            SegmentPut put = bank.PutSegment(BankKey(key), startFrame, endFrame, samples.Length, wav);
            long onDisk = put.NewBlob ? bank.DiskSizeOfData(put.DataId) : 0;
            SegmentTrim trim = bank.TrimSegments(budgetBytes);
            lock (counters)
            {
                writes++;
                if (put.NewBlob) bytesWritten += onDisk;
                else dedups++;
                evictions += trim.Rows;
                bytesEvicted += trim.Bytes;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or Ample.Core.Abstractions.AmpleException)
        {
            lock (counters) writeFailures++;
        }
    }

    /// <inheritdoc />
    public void Drop(string key)
    {
        try
        {
            SegmentTrim freed = bank.ForgetSegments(BankKey(key));
            lock (counters) bytesEvicted += freed.Bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // the rows stay; the key of changed inputs is another one, so nobody asks for them
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<SegmentRange> Ranges(string key, long startFrame, long endFrame)
    {
        try
        {
            return [.. bank.SegmentRanges(BankKey(key), startFrame, endFrame).Select(r => new SegmentRange(r.Start, r.End))];
        }
        catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            return [];
        }
    }

    /// <inheritdoc />
    public void Drop(string key, long startFrame, long endFrame)
    {
        try
        {
            long freed = bank.ForgetSegment(BankKey(key), startFrame, endFrame);
            lock (counters) bytesEvicted += freed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // the row stays; it is a correct segment that nobody asks for any more
        }
    }

    /// <inheritdoc />
    public SegmentDiskStats Stats()
    {
        long onDisk = bank.SegmentBytesOnDisk();
        int segments = bank.SegmentCount();
        lock (counters)
        {
            return new SegmentDiskStats
            {
                Hits = hits,
                Misses = misses,
                Writes = writes,
                Dedups = dedups,
                BytesWritten = bytesWritten,
                BytesOnDisk = onDisk,
                Segments = segments,
                Evictions = evictions,
                BytesEvicted = bytesEvicted,
                Corrupt = corrupt,
                TooLarge = tooLarge,
                WriteFailures = writeFailures,
            };
        }
    }

    // the stored bytes must hash to the data id (the content address), and the header must say exactly the shape that was asked for
    private (short[][]? Samples, Fault Fault) Verified(SegmentBlob blob, long frames)
    {
        try
        {
            using Stream stream = bank.OpenData(blob.DataId);
            using MemoryStream copy = new();
            stream.CopyTo(copy);
            byte[] bytes = copy.ToArray();
            if (!string.Equals("sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes)), blob.DataId, StringComparison.Ordinal)) return (null, Fault.Damaged);
            short[][]? x = Decode(bytes, blob.Channels, frames, sampleRate);
            return (x, x is null ? Fault.Unusable : Fault.None);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or Ample.Core.Abstractions.AmpleException)
        {
            return (null, Fault.Unusable);   // not on disk
        }
        catch (InvalidDataException)
        {
            return (null, Fault.Damaged);   // the packed container itself does not decode
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, Fault.Passing);
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            return (null, Fault.Unusable);
        }
    }

    // why a read gave no audio
    private enum Fault
    {
        None,
        Passing,
        Unusable,
        Damaged,
    }

    internal static byte[] Encode(short[][] samples, int sampleRate)
    {
        int channels = samples.Length;
        long frames = samples[0].LongLength;
        long dataBytes = frames * channels * sizeof(short);
        if (dataBytes > int.MaxValue - 44) throw new ArgumentException("a segment too large for one blob", nameof(samples));
        byte[] wav = new byte[44 + dataBytes];
        Span<byte> w = wav;
        "RIFF"u8.CopyTo(w);
        BinaryPrimitives.WriteInt32LittleEndian(w[4..], (int)(36 + dataBytes));
        "WAVEfmt "u8.CopyTo(w[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(w[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(w[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(w[22..], (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(w[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(w[28..], sampleRate * channels * sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(w[32..], (short)(channels * sizeof(short)));
        BinaryPrimitives.WriteInt16LittleEndian(w[34..], 16);
        "data"u8.CopyTo(w[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(w[40..], (int)dataBytes);
        int at = 44;
        for (long i = 0; i < frames; i++)
        {
            for (int c = 0; c < channels; c++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(w[at..], samples[c][i]);
                at += 2;
            }
        }

        return wav;
    }

    internal static short[][]? Decode(byte[] wav, int channels, long frames, int sampleRate)
    {
        long dataBytes = frames * channels * sizeof(short);
        if (channels < 1 || wav.LongLength != 44 + dataBytes) return null;
        ReadOnlySpan<byte> w = wav;
        if (!w[..4].SequenceEqual("RIFF"u8) || !w.Slice(8, 8).SequenceEqual("WAVEfmt "u8) || !w.Slice(36, 4).SequenceEqual("data"u8)) return null;
        if (BinaryPrimitives.ReadInt16LittleEndian(w[20..]) != 1 || BinaryPrimitives.ReadInt16LittleEndian(w[22..]) != channels
            || BinaryPrimitives.ReadInt32LittleEndian(w[24..]) != sampleRate || BinaryPrimitives.ReadInt16LittleEndian(w[34..]) != 16
            || BinaryPrimitives.ReadInt32LittleEndian(w[40..]) != dataBytes) return null;
        short[][] x = new short[channels][];
        for (int c = 0; c < channels; c++) x[c] = new short[frames];
        int at = 44;
        for (long i = 0; i < frames; i++)
        {
            for (int c = 0; c < channels; c++)
            {
                x[c][i] = BinaryPrimitives.ReadInt16LittleEndian(w[at..]);
                at += 2;
            }
        }

        return x;
    }
}
