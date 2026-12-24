namespace Ample.Tracker.Formats;

/// <summary>A file as a reader sees it: the only way to touch its bytes. A read past the end gives zeros and sets Short; it never
/// throws.</summary>
internal sealed class Bytes
{
    private readonly byte[] data;

    /// <summary>Over the bytes of a file.</summary>
    internal Bytes(byte[] data, long size)
    {
        this.data = data;
        Length = size;
    }

    /// <summary>The length of the file, which can be more than the bytes that are here (Sniff only looks at its head).</summary>
    internal long Length { get; }

    /// <summary>Whether something was read that is not there.</summary>
    internal bool Short { get; set; }

    /// <summary>One byte.</summary>
    internal int U8(long at)
    {
        if (at >= 0 && at < data.Length) return data[at];
        Short = true;
        return 0;
    }

    /// <summary>One signed byte.</summary>
    internal int S8(long at) => (sbyte)U8(at);

    /// <summary>Two bytes, the low one first.</summary>
    internal int U16(long at) => U8(at) | (U8(at + 1) << 8);

    /// <summary>Two bytes, the high one first.</summary>
    internal int U16Be(long at) => (U8(at) << 8) | U8(at + 1);

    /// <summary>Two signed bytes, the low one first.</summary>
    internal int S16(long at) => (short)U16(at);

    /// <summary>Four bytes, the low one first.</summary>
    internal long U32(long at) => U16(at) + U16(at + 2) * 65536L;

    /// <summary>Four signed bytes, the low one first.</summary>
    internal int S32(long at) => U16(at) | (U16(at + 2) << 16);

    /// <summary>Four bytes, the high one first.</summary>
    internal long U32Be(long at) => U16Be(at) * 65536L + U16Be(at + 2);

    /// <summary>A number of 32 bits with a point, the low byte first.</summary>
    internal double F32(long at) => BitConverter.Int32BitsToSingle(S32(at));

    /// <summary>How many bytes there are from a place on, at most what is asked.</summary>
    internal int Left(long at, long length)
    {
        if (at < 0 || at >= data.Length || length <= 0) return 0;
        return (int)Math.Min(length, data.Length - at);
    }

    /// <summary>A copy of a piece; shorter when the file ends in it.</summary>
    internal byte[] Take(long at, long length)
    {
        int n = Left(at, length);
        if (n < length) Short = true;
        byte[] piece = new byte[n];
        if (n > 0) Array.Copy(data, (int)at, piece, 0, n);
        return piece;
    }

    /// <summary>Whether these letters stand at a place.</summary>
    internal bool Is(long at, string text)
    {
        if (at < 0 || at + text.Length > data.Length) return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (data[at + i] != text[i]) return false;
        }

        return true;
    }

    /// <summary>Letters as they are, one byte each.</summary>
    internal string Ascii(long at, int length)
    {
        string text = "";
        for (int i = 0; i < length; i++) text += (char)U8(at + i);
        return text;
    }

    /// <summary>Whether every byte of a piece has this value.</summary>
    internal bool All(long at, int length, int value)
    {
        for (int i = 0; i < length; i++)
        {
            if (U8(at + i) != value) return false;
        }

        return true;
    }
}
