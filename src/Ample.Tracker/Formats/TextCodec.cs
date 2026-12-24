using System.Text;

namespace Ample.Tracker.Formats;

/// <summary>The character set of a file.</summary>
internal enum CodePage : byte
{
    /// <summary>Latin-1: MOD.</summary>
    Latin1,
    /// <summary>Code page 437: S3M and IT.</summary>
    Dos,
    /// <summary>Windows 1252: XM and what OpenMPT writes.</summary>
    Windows,
    /// <summary>UTF-8, where OpenMPT says so.</summary>
    Utf8,
}

/// <summary>A text as bytes for a file.</summary>
internal sealed class EncodedText
{
    /// <summary>Makes it.</summary>
    internal EncodedText(byte[] data, int lost)
    {
        Data = data;
        Lost = lost;
    }

    /// <summary>The bytes, filled up with zeros to the length of the field.</summary>
    internal byte[] Data { get; }

    /// <summary>How many characters did not fit, by their kind or by the length.</summary>
    internal int Lost { get; }
}

/// <summary>Texts of files, by tables of our own. Control characters show as the Unicode pictures of them, so that a writer can put
/// them back.</summary>
internal static class TextCodec
{
    private const string DosHigh = "ÇüéâäàåçêëèïîìÄÅÉæÆôöòûùÿÖÜ¢£¥₧ƒáíóúñÑªº¿⌐¬½¼¡«»░▒▓│┤╡╢╖╕╣║╗╝╜╛┐└┴┬├─┼╞╟╚╔╩╦╠═╬╧╨╤╥╙╘╒╓╫╪┘┌█▄▌▐▀αßΓπΣσµτΦΘΩδ∞φε∩≡±≥≤⌠⌡÷≈°∙·√ⁿ²■\u00A0";
    private const string WindowsHigh = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008DŽ\u008F\u0090‘’“”•–—˜™š›œ\u009DžŸ";

    /// <summary>The character of a byte.</summary>
    internal static char CharOf(int value, CodePage page)
    {
        if (value < 32) return (char)(0x2400 + value);
        if (value == 127) return '\u2421';
        if (value < 128) return (char)value;
        if (page == CodePage.Dos) return DosHigh[value - 128];
        if (page == CodePage.Windows && value < 160) return WindowsHigh[value - 128];
        return (char)value;
    }

    /// <summary>The byte of a character, -1 when the set does not have it.</summary>
    internal static int ByteOf(char c, CodePage page)
    {
        int code = c;
        if (code >= 0x2401 && code < 0x2420) return code - 0x2400;
        if (code == 0x2421) return 127;
        if (code >= 32 && code < 127) return code;
        for (int b = 128; b < 256; b++)
        {
            if (CharOf(b, page) == c) return b;
        }

        return -1;
    }

    /// <summary>A text from bytes. What stands after the last character that shows is dropped; a zero inside becomes a space.</summary>
    internal static string Decode(byte[] bytes, CodePage page)
    {
        int end = bytes.Length;
        while (end > 0 && (bytes[end - 1] == 0 || bytes[end - 1] == 32)) end--;
        if (page == CodePage.Utf8) return Utf8(bytes.AsSpan(0, end).ToArray());
        StringBuilder text = new();
        for (int i = 0; i < end; i++) text.Append(bytes[i] == 0 ? ' ' : CharOf(bytes[i], page));
        return text.ToString();
    }

    /// <summary>A field of a file as a text.</summary>
    internal static string Field(Bytes b, long at, int length, CodePage page) => Decode(b.Take(at, length), page);

    /// <summary>A field that ends at its first zero.</summary>
    internal static string Stop(Bytes b, long at, int length, CodePage page)
    {
        int n = 0, there = b.Left(at, length);
        while (n < there && b.U8(at + n) != 0) n++;
        return Decode(b.Take(at, n), page);
    }

    /// <summary>A message: a carriage return, a line feed or both end a line.</summary>
    internal static string Message(byte[] bytes, CodePage page)
    {
        int end = bytes.Length;
        while (end > 0 && (bytes[end - 1] == 0 || bytes[end - 1] == 32)) end--;
        StringBuilder text = new();
        for (int i = 0; i < end; i++)
        {
            int c = bytes[i];
            if (c == 10 && i > 0 && bytes[i - 1] == 13) continue;
            if (c == 13 || c == 10) text.Append('\n');
            else text.Append(c == 0 ? ' ' : c == 9 ? '\t' : CharOf(c, page));
        }

        return text.ToString();
    }

    /// <summary>A text of UTF-8 bytes; what is no UTF-8 becomes the replacement character.</summary>
    //js: export const textCodecUtf8 = (bytes) => new TextDecoder('utf-8', { ignoreBOM: true }).decode(bytes);
    //js-skip
    internal static string Utf8(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    /// <summary>The bytes of a text in UTF-8.</summary>
    //js: export const textCodecUtf8Bytes = (text) => new TextEncoder().encode(text);
    //js-skip
    internal static byte[] Utf8Bytes(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>A text as the bytes of a field with a fixed length.</summary>
    internal static EncodedText Encode(string text, CodePage page, int length)
    {
        byte[] bytes = new byte[length];
        int lost = 0, n = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int code = text[i];
            if (code >= 0xDC00 && code < 0xE000) continue;
            if (n >= length)
            {
                lost++;
                continue;
            }

            int value = ByteOf(text[i], page);
            if (value < 0)
            {
                lost++;
                value = '?';
            }

            bytes[n++] = (byte)value;
        }

        return new EncodedText(bytes, lost);
    }

    /// <summary>A message as bytes, its lines ended by a carriage return, with a zero at the end.</summary>
    internal static EncodedText EncodeMessage(string text, CodePage page)
    {
        byte[] bytes = new byte[text.Length + 1];
        int lost = 0, n = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int code = text[i];
            if (code >= 0xDC00 && code < 0xE000) continue;
            int value = code == 10 ? 13 : code == 9 ? 9 : ByteOf(text[i], page);
            if (value < 0)
            {
                lost++;
                value = '?';
            }

            bytes[n++] = (byte)value;
        }

        return new EncodedText(bytes.AsSpan(0, n + 1).ToArray(), lost);
    }
}
