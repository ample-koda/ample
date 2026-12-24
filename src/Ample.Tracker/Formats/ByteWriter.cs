namespace Ample.Tracker.Formats;

/// <summary>A file that is being written, numbers with the low byte first unless the name says otherwise.</summary>
internal sealed class ByteWriter
{
    private byte[] data = new byte[4096];

    /// <summary>How many bytes there are, which is where the next one goes.</summary>
    internal int Length { get; private set; }

    private void Need(int more)
    {
        if (Length + (long)more <= data.Length) return;
        byte[] wider = new byte[(int)Math.Min(int.MaxValue - 64, Math.Max(data.Length * 2L, Length + (long)more))];
        Array.Copy(data, 0, wider, 0, Length);
        data = wider;
    }

    internal void U8(int v)
    {
        Need(1);
        data[Length] = (byte)v;
        Length++;
    }

    internal void U16(int v)
    {
        U8(v & 255);
        U8((v >> 8) & 255);
    }

    internal void U16Be(int v)
    {
        U8((v >> 8) & 255);
        U8(v & 255);
    }

    /// <summary>A number of 0 to 4,294,967,295.</summary>
    internal void U32(long v)
    {
        U16((int)(v % 65536));
        U16((int)(v / 65536));
    }

    /// <summary>A number that may be below zero.</summary>
    internal void S32(int v)
    {
        U16(v & 0xFFFF);
        U16((v >> 16) & 0xFFFF);
    }

    internal void F32(double v) => S32(BitConverter.SingleToInt32Bits((float)v));

    internal void Put(byte[] bytes)
    {
        Need(bytes.Length);
        Array.Copy(bytes, 0, data, Length, bytes.Length);
        Length += bytes.Length;
    }

    /// <summary>A mark of plain letters.</summary>
    internal void Ascii(string text)
    {
        for (int i = 0; i < text.Length; i++) U8((int)text[i]);
    }

    /// <summary>A text in a field of a fixed length.</summary>
    internal void Field(string text, CodePage page, int length) => Put(TextCodec.Encode(text, page, length).Data);

    /// <summary>The same with spaces behind it, as FastTracker 2 writes a name. Gives the length of the name.</summary>
    internal int Spaced(string text, CodePage page, int length)
    {
        byte[] data = TextCodec.Encode(text, page, length).Data;
        int used = length;
        while (used > 0 && data[used - 1] == 0) data[--used] = 32;
        Put(data);
        return used;
    }

    /// <summary>The same byte a number of times.</summary>
    internal void Fill(int count, int value)
    {
        for (int i = 0; i < count; i++) U8(value);
    }

    /// <summary>Zeros up to a multiple of a number.</summary>
    internal void Align(int unit)
    {
        while (Length % unit != 0) U8(0);
    }

    /// <summary>Changes a byte that was written before.</summary>
    internal void U8At(int at, int v) => data[at] = (byte)v;

    /// <summary>Changes 2 bytes that were written before.</summary>
    internal void U16At(int at, int v)
    {
        data[at] = (byte)(v & 255);
        data[at + 1] = (byte)((v >> 8) & 255);
    }

    /// <summary>Changes 4 bytes that were written before.</summary>
    internal void U32At(int at, long v)
    {
        U16At(at, (int)(v % 65536));
        U16At(at + 2, (int)(v / 65536));
    }

    /// <summary>All of it.</summary>
    internal byte[] ToArray()
    {
        byte[] whole = new byte[Length];
        Array.Copy(data, 0, whole, 0, Length);
        return whole;
    }
}
