using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker;

// The twin of this file is web/lib/tracker/text/facade.mjs, written by hand: the public calls over the classes of this folder.

public static partial class TrackerText
{
    public static partial bool LooksLike(string text)
    {
        for (int at = 0; at < text.Length;)
        {
            int end = Lexer.LineEnd(text, at), p = Lexer.SkipSpace(text, at, end);
            if (p < end && text[p] != '#')
            {
                List<Word> words = Lexer.Words(text, p, end);
                return words.Count > 1 && words[0].Value == "tracker" && Num.Int(words[1].Value, -1) >= 0;
            }

            at = end + 1;
        }

        return false;
    }

    public static partial TrackerParse Parse(string text, TrackerSampleSource samples, TrackerLimits limits, CancellationToken token) =>
        Finish(TextParser.Read(text, null, samples, limits, token));

    public static partial TrackerParse Parse(string text, TrackerParse previous, TrackerSampleSource samples, TrackerLimits limits, CancellationToken token) =>
        Finish(TextParser.Read(text, previous.Map, samples, limits, token));

    private static TrackerParse Finish(TextReading r) => new(r.Issues.Errors > 0 ? null : r.Module, r.Map, r.Issues.Items);

    public static partial string Format(TrackerModule module, TrackerTextOptions options) => Formatter.Format(module, options);

    public static partial string FormatText(string text) => TextTidy.Tidy(text);

    public static partial IReadOnlyList<TrackerToken> Tokens(string text) => TextTokens.Of(text);

    public static partial IReadOnlyList<TrackerCompletion> Complete(string text, int offset) => TextHelp.Complete(text, offset);

    public static partial TrackerHover? Hover(string text, int offset) => TextHelp.Hover(text, offset);
}

public static partial class TrackerImport
{
    public static partial TrackerExtract ToText(TrackerModule module, string samplesFolder, CancellationToken token)
    {
        TextFiles made = Importer.ToText(module, samplesFolder, token);
        return new TrackerExtract(made.Text, [.. made.Files.Select(f => (f.Path, f.Bytes))]);
    }
}

public static partial class CellCodec
{
    public static partial TrackerIssue? ReadCell(string text, TrackerFormat format, out TrackerCell cell)
    {
        List<Word> words = CellWordsOf(text);
        CellRead read = CellText.Read(words, 0, words.Count, format);
        cell = read.Cell;
        if (read.Code.Length == 0) return null;
        Word at = words[read.Word];
        return new TrackerIssue(read.Code, TrackerSeverity.Error, read.Message, new TrackerPlace(1, at.Start + 1, at.End + 1));
    }

    // A cell has no comment: a hash sign is an effect here.
    private static List<Word> CellWordsOf(string text)
    {
        List<Word> words = [];
        for (int p = Lexer.SkipSpace(text, 0, text.Length); p < text.Length; p = Lexer.SkipSpace(text, p, text.Length))
        {
            int start = p;
            while (p < text.Length && !Lexer.IsSpace(text[p])) p++;
            words.Add(new Word(WordKind.Word, start, p, text[start..p], words.Count == 0));
        }

        return words;
    }

    public static partial string WriteCell(TrackerCell cell, TrackerFormat format) => CellText.Write(cell, format);

    public static partial string NoteName(byte note) => CellText.NoteName(note);

    public static partial int NoteOf(string text) => CellText.NoteOf(text);

    public static partial string WriteBlock(TrackerModule module, TrackerSelection selection) => CellBlocks.Write(module, selection);

    public static partial TrackerCellBlock? ReadBlock(string text, TrackerFormat format) => CellBlocks.Read(text, format);
}
