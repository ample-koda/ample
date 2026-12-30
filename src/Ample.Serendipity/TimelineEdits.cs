using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Edits for the arrangement timeline: moves or resizes one part of a block by changing only the two numbers of that part in the block's
/// header (<c>sequencer sq at 1 for 8 as verse, 9 for 8 bake {</c>). The rest of the header (other parts, names, flags) stays as written, and a
/// part written <c>for auto</c> keeps <c>auto</c> when only its start changes. (<see cref="Edits.SetParts"/> rewrites the whole placement up to
/// the brace, which would drop <c>auto</c> and any flag written after the parts, so it is not used here.)
/// </summary>
public static class TimelineEdits
{
    /// <summary>The last bar a part may reach (the same limit as <see cref="Edits.SetParts"/>).</summary>
    public const int MaxBar = 256;

    /// <summary>Sets the start and length (in bars) of part <paramref name="partIndex"/> of a block; returns the new text or why it was refused.</summary>
    public static (string? Text, string? Error) WithPart(AmpleDocument doc, string text, string block, int partIndex, int at, int length)
    {
        if (Edits.OnLines(doc, text, null, (d, t) => WithPart(d, t, block, partIndex, at, length)) is { } spread) return spread;
        BlockNode? b = doc.Blocks.FirstOrDefault(x => string.Equals(x.Name, block, StringComparison.Ordinal));
        if (b is null) return (null, $"There is no block named \"{block}\".");
        if (partIndex < 0 || partIndex >= b.Parts.Count) return (null, $"Block \"{block}\" has no part {partIndex + 1}.");
        if (at < 1 || length < 1 || (long)at + length - 1 > MaxBar)
        {
            return (null, $"A part must start at bar 1 or later, last at least one bar, and end by bar {MaxBar}.");
        }

        if (b.Line < 0 || b.Line >= doc.Lines.Count) return (null, $"The header of block \"{block}\" was not found.");
        string raw = doc.Lines[b.Line];
        List<(int AtStart, int AtEnd, int LenStart, int LenEnd)>? spans = FindParts(raw);
        if (spans is null || spans.Count != b.Parts.Count)
        {
            return (null, $"The placement of block \"{block}\" could not be read from its header; edit it in the source.");
        }

        Part part = b.Parts[partIndex];
        (int atStart, int atEnd, int lenStart, int lenEnd) = spans[partIndex];
        List<TextEdit> edits = [];
        string atText = at.ToString(CultureInfo.InvariantCulture);
        if (raw[atStart..atEnd] != atText) edits.Add(new TextEdit(b.Line + 1, atStart + 1, b.Line + 1, atEnd + 1, atText));

        // an auto length shows as its model length; it is only replaced by a number when the length really changed
        bool keepAuto = part.Auto && length == part.Length;
        string lenText = length.ToString(CultureInfo.InvariantCulture);
        if (!keepAuto && raw[lenStart..lenEnd] != lenText) edits.Add(new TextEdit(b.Line + 1, lenStart + 1, b.Line + 1, lenEnd + 1, lenText));

        // notes that begin again at every clip
        if (edits.Count > 0) edits.AddRange(Edits.NotesFollow(doc, b, [.. b.Parts.Select((p, i) => i == partIndex ? p with { At = at, Length = length } : p)]));
        return edits.Count == 0 ? (text, null) : (Edits.Apply(text, edits), null);
    }

    /// <summary>
    /// Reads the placement of a header: for every part the character range of its start number and of its length (a number or <c>auto</c>).
    /// Null when the header has no placement or it does not have the expected shape.
    /// </summary>
    internal static List<(int AtStart, int AtEnd, int LenStart, int LenEnd)>? FindParts(string header) =>
        FindPartRanges(header)?.Select(p => (p.AtStart, p.AtEnd, p.LenStart, p.LenEnd)).ToList();

    /// <summary>
    /// Removes part <paramref name="partIndex"/> of a block (its start, length and name, and the comma that joins it to its neighbour); returns the new text or why it was refused.
    /// The last part of a block is never removed: a block without a placement plays differently, so it is removed on the board instead.
    /// </summary>
    public static (string? Text, string? Error) WithoutPart(AmpleDocument doc, string text, string block, int partIndex)
    {
        if (Edits.OnLines(doc, text, null, (d, t) => WithoutPart(d, t, block, partIndex)) is { } spread) return spread;
        BlockNode? b = doc.Blocks.FirstOrDefault(x => string.Equals(x.Name, block, StringComparison.Ordinal));
        if (b is null) return (null, $"There is no block named \"{block}\".");
        if (partIndex < 0 || partIndex >= b.Parts.Count) return (null, $"Block \"{block}\" has no part {partIndex + 1}.");
        if (b.Parts.Count == 1) return (null, $"\"{block}\" has only this part; remove the block on the board, or move the part instead.");
        if (b.Line < 0 || b.Line >= doc.Lines.Count) return (null, $"The header of block \"{block}\" was not found.");
        string raw = doc.Lines[b.Line];
        List<(int AtStart, int AtEnd, int LenStart, int LenEnd, int End)>? ranges = FindPartRanges(raw);
        if (ranges is null || ranges.Count != b.Parts.Count) return (null, $"The placement of block \"{block}\" could not be read from its header; edit it in the source.");

        // the first part goes with the comma after it (up to the next part), any other part with the comma before it (from the end of the one before)
        (int from, int to) = partIndex == 0 ? (ranges[0].AtStart, ranges[1].AtStart) : (ranges[partIndex - 1].End, ranges[partIndex].End);
        return (Edits.Apply(text, [new TextEdit(b.Line + 1, from + 1, b.Line + 1, to + 1, string.Empty), .. Edits.NotesFollow(doc, b, [.. b.Parts.Where((_, i) => i != partIndex)])]), null);
    }

    // the character ranges of every part of a header: its start number, its length, and where the part ends (after "as name")
    internal static List<(int AtStart, int AtEnd, int LenStart, int LenEnd, int End)>? FindPartRanges(string header)
    {
        List<(int Start, int End)> tokens = Tokens(header);
        // tokens 0 and 1 are the type and the name (a block may be called "at"); the placement comes after them
        if (tokens.Count < 3) return null;
        int k = tokens.FindIndex(2, t => Word(header, t) == "at");
        if (k < 0) return null;
        k++;
        List<(int, int, int, int, int)> parts = [];
        while (true)
        {
            if (k + 2 >= tokens.Count) return null;
            (int Start, int End) atTok = tokens[k], forTok = tokens[k + 1], lenTok = tokens[k + 2];
            string lenWord = Word(header, lenTok);
            if (!Digits(Word(header, atTok)) || Word(header, forTok) != "for" || (lenWord != "auto" && !Digits(lenWord))) return null;
            k += 3;
            if (k < tokens.Count && Word(header, tokens[k]) == "as") k += 2;
            if (k > tokens.Count) return null;
            parts.Add((atTok.Start, atTok.End, lenTok.Start, lenTok.End, tokens[k - 1].End));
            if (k < tokens.Count && Word(header, tokens[k]) == ",")
            {
                k++;
                continue;
            }

            return parts;
        }
    }

    // splits a header line into tokens up to the opening brace: quoted strings (with \ escapes) are one token, a comma is its own token
    private static List<(int Start, int End)> Tokens(string s)
    {
        List<(int, int)> list = [];
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '{') break;
            int start = i;
            if (c == ',')
            {
                i++;
            }
            else if (c == '"')
            {
                i++;
                bool escaped = false;
                while (i < s.Length)
                {
                    char q = s[i++];
                    if (escaped) escaped = false;
                    else if (q == '\\') escaped = true;
                    else if (q == '"') break;
                }
            }
            else
            {
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != ',' && s[i] != '{' && s[i] != '"') i++;
            }

            list.Add((start, i));
        }

        return list;
    }

    private static string Word(string s, (int Start, int End) t) => s[t.Start..t.End];

    private static bool Digits(string s) => s.Length > 0 && s.Length <= 9 && s.All(ch => ch is >= '0' and <= '9');
}
