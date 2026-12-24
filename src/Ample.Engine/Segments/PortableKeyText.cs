using System.Text;

namespace Ample.Engine.Engine;

/// <summary>
/// Makes the identity text of the files a block plays from independent of where the project folder is. Every file entry the identity functions write comes from
/// <c>SampleFingerprints.Describe</c>: <c>full path|size|write time ticks|content</c>, or <c>full path|missing</c>, after an optional prefix (<c>file=</c>, <c>sfz=</c>, <c>font=</c>)
/// and before an optional suffix (<c>|reading=...</c>), one entry per line or per field. Only an entry whose path starts with the project folder is changed: the folder becomes
/// <c>&lt;project&gt;</c> and the write time is dropped (size and content stay, so a changed file still misses). A path outside the project is left as it is.
/// </summary>
internal static class PortableKeyText
{
    /// <summary>The text with the project folder and the write times of the files inside it left out.</summary>
    /// <param name="text">The identity text.</param>
    /// <param name="root">The full path of the project folder, without a trailing separator.</param>
    /// <returns>The portable text.</returns>
    internal static string Of(string text, string root)
    {
        if (text.Length == 0 || root.Length == 0) return text;
        StringBuilder o = new(text.Length);
        int pos = 0;
        while (true)
        {
            int at = text.IndexOf(root, pos, StringComparison.OrdinalIgnoreCase);
            int after = at + root.Length;
            // the folder only counts as a whole name: ".../proj" is not ".../proj2"
            if (at >= 0 && after < text.Length && text[after] is not ('\\' or '/' or '|' or '\n'))
            {
                o.Append(text, pos, after - pos);
                pos = after;
                continue;
            }

            if (at < 0)
            {
                o.Append(text, pos, text.Length - pos);
                return o.ToString();
            }

            o.Append(text, pos, at - pos).Append("<project>");
            int line = text.IndexOf('\n', after);
            if (line < 0) line = text.Length;
            int bar = text.IndexOf('|', after);
            if (bar < 0 || bar >= line)
            {
                pos = after;
                continue;
            }

            o.Append(text, after, bar - after);
            pos = bar;
            // "|size|ticks|": keep the size, drop the ticks; any other shape ("|missing") stays as written
            int sizeEnd = DigitsEnd(text, bar + 1);
            if (sizeEnd > bar + 1 && sizeEnd < text.Length && text[sizeEnd] == '|')
            {
                int ticksEnd = DigitsEnd(text, sizeEnd + 1);
                if (ticksEnd > sizeEnd + 1 && ticksEnd < text.Length && text[ticksEnd] == '|')
                {
                    o.Append(text, bar, sizeEnd - bar);
                    pos = ticksEnd;
                }
            }
        }
    }

    private static int DigitsEnd(string text, int from)
    {
        int i = from;
        while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
        return i;
    }
}
