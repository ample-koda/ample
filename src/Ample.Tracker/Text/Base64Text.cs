using System.Text;

namespace Ample.Tracker.Text;

/// <summary>Base64, the same in both languages.</summary>
internal static class Base64Text
{
    private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    /// <summary>The bytes of a text; null when it is none.</summary>
    internal static byte[]? Read(string text)
    {
        int length = text.Length;
        while (length > 0 && text[length - 1] == '=') length--;
        if (length % 4 == 1 || text.Length - length > 2) return null;
        byte[] bytes = new byte[length / 4 * 3 + Math.Max(0, length % 4 - 1)];
        int buffer = 0, held = 0, n = 0;
        for (int i = 0; i < length; i++)
        {
            int v = Letters.IndexOf(text[i], StringComparison.Ordinal);
            if (v < 0) return null;
            buffer = ((buffer << 6) | v) & 0xFFFFFF;
            held += 6;
            if (held < 8) continue;
            held -= 8;
            bytes[n++] = (byte)(buffer >> held);
        }

        return bytes;
    }

    /// <summary>The text of bytes.</summary>
    internal static string Write(ReadOnlySpan<byte> data)
    {
        StringBuilder text = new();
        for (int i = 0; i < data.Length; i += 3)
        {
            int left = data.Length - i, v = (data[i] << 16) | ((left > 1 ? data[i + 1] : 0) << 8) | (left > 2 ? data[i + 2] : 0);
            text.Append(Letters[v >> 18]);
            text.Append(Letters[(v >> 12) & 63]);
            text.Append(left > 1 ? Letters[(v >> 6) & 63] : '=');
            text.Append(left > 2 ? Letters[v & 63] : '=');
        }

        return text.ToString();
    }
}
