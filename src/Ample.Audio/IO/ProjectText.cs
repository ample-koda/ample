using System.Text;
using System.Text.Unicode;
using Ample.Core.Abstractions;

namespace Ample.Audio.IO;

/// <summary>
/// The one way a text file of a project is written over. A file that has a mark (UTF-8, UTF-16 LE or BE) keeps its encoding and mark.
/// A new file and a file without a mark are UTF-8 without one, and a file without a mark that is not UTF-8 is not written over at all:
/// its text was read with U+FFFD for every byte that is not UTF-8, so writing it back destroys the file. The line ends are the text's.
/// </summary>
public static class ProjectText
{
    /// <summary>Writes a text file of a project.</summary>
    /// <exception cref="AmpleException">AMP5257: the file on the disk is not UTF-8; nothing was written.</exception>
    public static void Write(string path, string text)
    {
        byte[]? old = File.Exists(path) ? File.ReadAllBytes(path) : null;
        File.WriteAllBytes(path, Encode(path, old, text));
    }

    /// <summary>The bytes to write over this file, for a writer with its own way of putting them there.</summary>
    /// <exception cref="AmpleException">AMP5257: the file on the disk is not UTF-8.</exception>
    public static byte[] BytesFor(string path, string text) => Encode(path, File.Exists(path) ? File.ReadAllBytes(path) : null, text);

    /// <summary>The same through a file system, atomically.</summary>
    /// <exception cref="AmpleException">AMP5257: the file on the disk is not UTF-8; nothing was written.</exception>
    public static async ValueTask WriteAsync(IFileSystem fs, string path, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fs);
        byte[]? old = fs.FileExists(path) ? await fs.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false) : null;
        await AtomicFile.WriteBytesAsync(fs, path, Encode(path, old, text), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asks before the first of several writes, so a refusal comes while nothing has changed. A file that is not there passes.</summary>
    /// <exception cref="AmpleException">AMP5257.</exception>
    public static void Check(params IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        foreach (string path in paths.Where(File.Exists)) Encode(path, File.ReadAllBytes(path), string.Empty);
    }

    // what a file on the disk may be written over with, and in which encoding, is decided here and nowhere else
    private static byte[] Encode(string path, byte[]? old, string text)
    {
        string plain = text.StartsWith('\uFEFF') ? text[1..] : text;
        if (Utf16Of(old) is { } utf16)
        {
            return IsText(utf16, old!.AsSpan(2)) ? [.. utf16.Preamble, .. utf16.GetBytes(plain)] : throw Refused(path);
        }

        if (old is not null && !Utf8.IsValid(old)) throw Refused(path);

        bool mark = old is not null && old.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        byte[] body = new UTF8Encoding(false).GetBytes(plain);
        return mark ? [.. Encoding.UTF8.Preamble, .. body] : body;
    }

    private static AmpleException Refused(string path) =>
        new("AMP5257", $"{path} is not valid text in its encoding, so writing it would damage it. Nothing was written. Save the file as UTF-8 first.");

    // half a letter or half a pair is read as U+FFFD: asked with a decoder that throws instead
    private static bool IsText(Encoding encoding, ReadOnlySpan<byte> body)
    {
        if (body.Length % 2 != 0) return false;
        try
        {
            new UnicodeEncoding(encoding.CodePage == Encoding.BigEndianUnicode.CodePage, false, true).GetCharCount(body);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    // FF FE 00 00 is the mark of UTF-32, which is not kept: it is refused as not being UTF-8
    private static Encoding? Utf16Of(byte[]? old) => old switch
    {
        [0xFF, 0xFE, 0, 0, ..] => null,
        [0xFF, 0xFE, ..] => Encoding.Unicode,
        [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode,
        _ => null,
    };
}
