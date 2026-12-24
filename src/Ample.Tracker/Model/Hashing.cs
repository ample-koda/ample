using System.Security.Cryptography;
using System.Text;

namespace Ample.Tracker;

// The twin (web/lib/tracker/model/hashing.mjs) is written by hand over web/lib/sha256.mjs.

/// <summary>Fingerprints of texts and bytes.</summary>
internal static class Hashing
{
    /// <summary>The SHA-256 of bytes in lower-case hex.</summary>
    internal static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The SHA-256 of a text in UTF-8, in lower-case hex.</summary>
    internal static string OfText(string text) => Hex(Encoding.UTF8.GetBytes(text));

    /// <summary>The SHA-256 of 16-bit samples as they stand in a WAV file, low byte first.</summary>
    internal static string OfSamples(ReadOnlySpan<short> data)
    {
        byte[] bytes = new byte[data.Length * 2];
        for (int i = 0; i < data.Length; i++)
        {
            bytes[i * 2] = (byte)data[i];
            bytes[i * 2 + 1] = (byte)(data[i] >> 8);
        }

        return Hex(bytes);
    }
}
