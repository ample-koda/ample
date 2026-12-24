using System.Numerics;

namespace Ample.Audio.IO;

/// <summary>
/// Reads the three headers of a Vorbis stream the way NVorbis does, but adds up what the decoder would reserve for them instead of reserving it, and refuses a header that
/// promises more than its bytes hold or more than <see cref="MaxCells"/> (finding 162: a file of 4 kB asked for gigabytes, or kept the decoder in a loop).
/// </summary>
internal sealed class VorbisHeaders
{
    /// <summary>
    /// The most table cells (4 bytes each) one stream may ask for: 32 MB. The largest set-up found in files of libvorbis (all qualities, 8 to 48 kHz, mono to 7.1) and of
    /// ffmpeg's own encoder is far below it (see <c>OggVorbisLimitTests</c>).
    /// </summary>
    internal const long MaxCells = 8L * 1024 * 1024;

    /// <summary>The channel layouts the Vorbis specification describes; an SF3 sample has one.</summary>
    internal const int MaxChannels = 8;

    // what the decoder keeps for one entry of a codebook, in cells: its length and code word (twice at most) and one node of its search list
    private const int CellsPerEntry = 18;

    // one row of a residue's decode map: the array and the reference to it
    private const int CellsPerRow = 8;

    private readonly record struct Book(int Entries, int Dimensions, bool HasValues);

    private byte[] _bytes = [];
    private long _at;

    /// <summary>The table cells the set-up header asks for.</summary>
    internal long Cells { get; private set; }

    /// <summary>Checks header <paramref name="index"/> (0 identification, 1 comments, 2 set-up).</summary>
    /// <exception cref="InvalidDataException">When the header is damaged or asks for too much.</exception>
    public void Check(int index, byte[] packet)
    {
        _bytes = packet;
        _at = 0;
        Require(Bits(8) == (index * 2) + 1 && "vorbis".All(c => Bits(8) == c), "signature");
        if (index == 0) Identification();
        else if (index == 1) Comments();
        else SetUp();
    }

    private void Identification()
    {
        Require(Bits(32) == 0, "version");
        Require(Bits(8) is >= 1 and <= MaxChannels, "channel count");
        Skip(4 * 32);   // the sample rate and the three bit rates
        int small = Bits(4), large = Bits(4);
        Require(small is >= 6 and <= 13 && large >= small && large <= 13, "block sizes");   // 64 to 8192 (Vorbis I, 4.2.2)
    }

    private void Comments()
    {
        Skip(8L * (uint)Bits(32));
        uint count = (uint)Bits(32);
        Require(count <= Left / 32, "comment count");   // each comment has at least its length
        for (uint i = 0; i < count; i++) Skip(8L * (uint)Bits(32));
    }

    private void SetUp()
    {
        Book[] books = new Book[Bits(8) + 1];
        for (int i = 0; i < books.Length; i++) books[i] = Codebook();
        Skip(16L * (Bits(6) + 1));   // time domain transforms, never used
        for (int left = Bits(6) + 1; left > 0; left--) Floor();
        for (int left = Bits(6) + 1; left > 0; left--) Residue(books);
        // the mappings and modes that follow only have small tables of a fixed size, and the decoder checks their indexes
    }

    private Book Codebook()
    {
        Require(Bits(24) == 0x564342, "codebook");
        int dimensions = Bits(16), entries = Bits(24);
        Require(dimensions > 0 && entries > 0, "codebook size");
        Reserve((long)entries * CellsPerEntry);
        if (Bits(1) == 1)
        {
            // the lengths as runs: a run of nothing at the end of the bytes kept the decoder in a loop
            int length = Bits(5) + 1;
            for (int i = 0; i < entries; length++)
            {
                Require(length <= 32, "codebook lengths");
                int run = Bits(BitLength(entries - i));
                Require(run <= entries - i, "codebook lengths");
                i += run;
            }
        }
        else if (Bits(1) == 1)
        {
            Require(entries <= Left, "codebook entries");
            for (int i = 0; i < entries; i++)
            {
                if (Bits(1) == 1) Skip(5);
            }
        }
        else
        {
            Skip(5L * entries);
        }

        int kind = Bits(4);
        if (kind == 0) return new(entries, dimensions, false);
        Require(kind <= 2, "codebook values");
        long table = (long)entries * dimensions;
        Reserve(kind == 1 ? table : table * 2);
        Skip(32 + 32);
        int bits = Bits(4) + 1;
        Skip(1);
        Skip(bits * (kind == 1 ? ValuesPerDimension(entries, dimensions) : table));
        return new(entries, dimensions, true);
    }

    // the decoder's own formula, so that both read the same number of bits
    private static long ValuesPerDimension(int entries, int dimensions)
    {
        // sample-math-ok: counts bits of a header as NVorbis does with the same calls, never a sample
        int root = (int)Math.Floor(Math.Exp(Math.Log(entries) / dimensions));
        // sample-math-ok: the second half of the same count
        return Math.Floor(Math.Pow(root + 1, dimensions)) <= entries ? root + 1 : root;
    }

    private void Floor()
    {
        int kind = Bits(16);
        Require(kind <= 1, "floor");
        if (kind == 0)
        {
            Skip(8 + 16 + 16 + 6 + 8);
            Skip(8L * (Bits(4) + 1));
            return;
        }

        int[] classes = new int[Bits(5)];
        for (int i = 0; i < classes.Length; i++) classes[i] = Bits(4);
        int[] dimensions = new int[classes.Length == 0 ? 0 : classes.Max() + 1];
        for (int i = 0; i < dimensions.Length; i++)
        {
            dimensions[i] = Bits(3) + 1;
            int subclasses = Bits(2);
            if (subclasses > 0) Skip(8);
            Skip(8L << subclasses);
        }

        Skip(2);
        int rangeBits = Bits(4), points = classes.Sum(c => dimensions[c]);
        Require(points <= 62, "floor points");   // the decoder has room for 64 posts, with the two ends
        Skip((long)rangeBits * points);
    }

    private void Residue(Book[] books)
    {
        Require(Bits(16) <= 2, "residue");
        Skip(3 * 24);   // begin, end and partition size: the decoder limits them to the block
        int classifications = Bits(6) + 1, classBook = Bits(8), stages = 0;
        Require(classBook < books.Length, "residue book");
        for (int i = 0; i < classifications; i++)
        {
            stages += BitOperations.PopCount((uint)Bits(3));
            if (Bits(1) == 1) stages += BitOperations.PopCount((uint)Bits(5));
        }

        for (int i = 0; i < stages; i++)
        {
            int book = Bits(8);
            Require(book < books.Length && books[book].HasValues, "residue book");
        }

        // the decoder writes out every combination of classifications the class book can name
        Book named = books[classBook];
        long rows = 1;
        for (int i = 0; i < named.Dimensions && classifications > 1; i++)
        {
            rows *= classifications;
            Require(rows <= named.Entries, "residue classifications");
        }

        Reserve(rows * (named.Dimensions + CellsPerRow));
    }

    private void Reserve(long cells)
    {
        Cells += cells;
        Require(Cells <= MaxCells, "table size");
    }

    private long Left => (8L * _bytes.Length) - _at;

    private void Skip(long bits)
    {
        Require(bits <= Left, "length");
        _at += bits;
    }

    private int Bits(int count)
    {
        Require(count <= Left, "length");
        uint value = 0;
        for (int i = 0; i < count; i++, _at++) value |= (uint)((_bytes[_at >> 3] >> (int)(_at & 7)) & 1) << i;
        return (int)value;
    }

    private static int BitLength(int value) => 32 - BitOperations.LeadingZeroCount((uint)value);

    private static void Require(bool holds, string what)
    {
        if (!holds) throw new InvalidDataException("Vorbis header: " + what);
    }
}
