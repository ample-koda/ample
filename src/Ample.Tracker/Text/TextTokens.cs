using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>Gives every word of a text its kind, for the colours.</summary>
internal static class TextTokens
{
    /// <summary>The words in order.</summary>
    internal static List<TrackerToken> Of(string text)
    {
        List<TrackerToken> tokens = [];
        List<TextSection> sections = [];
        Lexer.Sections(text, 0, 1, [], sections);
        TrackerFormat format = TextParser.FormatOf(sections);
        int at = 0;
        foreach (TextSection s in sections)
        {
            Between(text, at, s.Start, tokens);
            if (s.Keyword == "pattern") Pattern(text, s, format, tokens);
            else Section(text, s, tokens);
            at = s.End;
        }

        Between(text, at, text.Length, tokens);
        return tokens;
    }

    private static void Add(List<TrackerToken> tokens, TrackerTokenKind kind, Word w)
    {
        if (w.End > w.Start) tokens.Add(new TrackerToken(kind, w.Start, w.End - w.Start));
    }

    // Between two statements there are only comments.
    private static void Between(string text, int from, int to, List<TrackerToken> tokens)
    {
        foreach (Word w in Lexer.Words(text, from, to)) Add(tokens, w.Kind == WordKind.Comment ? TrackerTokenKind.Comment : TrackerTokenKind.Unknown, w);
    }

    private static bool IsAny(string word, string[] list) => Array.IndexOf(list, word) >= 0;

    /// <summary>Whether a word is a choice that some statement knows.</summary>
    internal static bool IsChoice(string word)
    {
        if (IsAny(word, TextWords.Formats) || IsAny(word, TextWords.Pitches) || IsAny(word, TextWords.Tempos) || IsAny(word, TextWords.Mixes) || IsAny(word, TextWords.Resamplings)) return true;
        if (IsAny(word, TextWords.Ramps) || IsAny(word, TextWords.NewNotes) || IsAny(word, TextWords.Checks) || IsAny(word, TextWords.Actions) || IsAny(word, TextWords.Velocities)) return true;
        if (IsAny(word, TextWords.PluginVolumes) || IsAny(word, TextWords.Waves) || IsAny(word, TextWords.Storages) || IsAny(word, TextWords.Places) || IsAny(word, TextWords.Tunings)) return true;
        return IsAny(word, TextWords.Globals) || IsAny(word, TextWords.Routings);
    }

    // What a word of a statement is.
    private static TrackerTokenKind KindOf(string place, string word)
    {
        if (word.Length == 0) return TrackerTokenKind.Unknown;
        if (TextWords.Find(place, word) is not null || TextWords.Find(TextWords.IsSongKey(place) ? "" : "-", word) is not null) return TrackerTokenKind.Option;
        if (place == "profile")
        {
            if ((word[0] == '+' || word[0] == '-') && Quirk.Of(word.Substring(1)) >= 0) return TrackerTokenKind.Option;
            foreach (string name in Profiles.Names)
            {
                if (name == word) return TrackerTokenKind.Option;
            }

            return TrackerTokenKind.Unknown;
        }

        if (place == "flags")
        {
            string flag = word.StartsWith("no-", StringComparison.Ordinal) ? word.Substring(3) : word;
            return IsAny(flag, TextWords.Flags) ? TrackerTokenKind.Option : TrackerTokenKind.Unknown;
        }

        if (word[0] == '#') return TrackerTokenKind.Number;
        int dots = word.IndexOf("..", StringComparison.Ordinal);
        if (CellText.NoteOf(dots > 0 ? word.Substring(0, dots) : word) >= 1 && !Num.IsNumber(word)) return TrackerTokenKind.Note;
        if (word[0] >= '0' && word[0] <= '9' || word == "+" || word == "-" || Num.IsNumber(word)) return TrackerTokenKind.Number;
        if (IsChoice(word)) return TrackerTokenKind.Option;
        for (int i = 0; i < word.Length; i++)
        {
            if (!Lexer.IsHex(word[i])) return TrackerTokenKind.Unknown;
        }

        return place is "sample" or "plugin" or "macros" or "origin" ? TrackerTokenKind.Number : TrackerTokenKind.Unknown;
    }

    private static void Section(string text, TextSection s, List<TrackerToken> tokens)
    {
        bool first = true, data = false;
        int depth = 0;
        string before = "";
        foreach (Word w in Lexer.Words(text, s.Start, s.End))
        {
            if (w.Kind == WordKind.Open)
            {
                depth++;
                data = s.Keyword is "chunk" or "midi-map" || (s.Keyword == "plugin" && before == "data");
            }

            if (w.Kind == WordKind.Close)
            {
                depth--;
                data = false;
            }

            if (first) Add(tokens, TextWords.IsStatement(w.Value) ? TrackerTokenKind.Keyword : TrackerTokenKind.Unknown, w);
            else if (w.Kind == WordKind.Comment) Add(tokens, TrackerTokenKind.Comment, w);
            else if (w.Kind == WordKind.Text || w.Kind == WordKind.Line) Add(tokens, TrackerTokenKind.Text, w);
            else if (w.Kind == WordKind.Bad) Add(tokens, TrackerTokenKind.Unknown, w);
            else if (w.Kind != WordKind.Word) Add(tokens, TrackerTokenKind.Punctuation, w);
            else if (data) Add(tokens, TrackerTokenKind.Text, w);
            else if (before == "=" && w.Value.Length == 64) Add(tokens, TrackerTokenKind.Number, w);
            else Add(tokens, KindOf(s.Keyword, w.Value), w);
            first = false;
            before = w.Value;
        }
    }

    private static void Pattern(string text, TextSection s, TrackerFormat format, List<TrackerToken> tokens)
    {
        int brace = PatternParser.Brace(s.Text), open = brace < 0 ? s.End : s.Start + brace;
        bool first = true;
        foreach (Word w in Lexer.Words(text, s.Start, open))
        {
            if (first) Add(tokens, TrackerTokenKind.Keyword, w);
            else if (w.Kind == WordKind.Text) Add(tokens, TrackerTokenKind.Text, w);
            else if (w.Kind == WordKind.Comment) Add(tokens, TrackerTokenKind.Comment, w);
            else Add(tokens, w.Kind == WordKind.Word ? KindOf("pattern", w.Value) : TrackerTokenKind.Unknown, w);
            first = false;
        }

        if (brace < 0) return;
        tokens.Add(new TrackerToken(TrackerTokenKind.Punctuation, open, 1));
        for (int at = open + 1; at < s.End;)
        {
            int end = Math.Min(Lexer.LineEnd(text, at), s.End), p = Lexer.SkipSpace(text, at, end), close = text.IndexOf('}', p);
            bool last = close >= 0 && close < end && s.Closed && end == s.End;
            Row(text, p, last ? close : end, format, tokens);
            if (last) tokens.Add(new TrackerToken(TrackerTokenKind.Punctuation, close, 1));
            if (last && close + 1 < end) Between(text, close + 1, end, tokens);
            at = end + 1;
        }
    }

    private static void Row(string text, int from, int to, TrackerFormat format, List<TrackerToken> tokens)
    {
        RowWords row = RowText.Read(text, from, to);
        TrackerTokenKind[] kinds = new TrackerTokenKind[row.Words.Count];
        for (int i = 0; i < kinds.Length; i++)
        {
            WordKind k = row.Words[i].Kind;
            kinds[i] = k == WordKind.Comment ? TrackerTokenKind.Comment : k == WordKind.Bar || (row.Star && i == 1) ? TrackerTokenKind.Punctuation
                : i == 0 && row.Row >= 0 ? TrackerTokenKind.Number : TrackerTokenKind.Unknown;
        }

        foreach (CellWords c in row.Cells)
        {
            if (c.Channel > 0) kinds[c.From] = TrackerTokenKind.Number;
            CellRead read = CellText.Read(row.Words, c.From + 1, c.To, format);
            for (int i = c.From + 1; i < c.To; i++)
            {
                int column = i - c.From - 1;
                if (column > 3 || (read.Code.Length > 0 && column >= read.Word)) break;
                kinds[i] = column == 0 ? TrackerTokenKind.Note : column == 1 ? TrackerTokenKind.Instrument : column == 2 ? TrackerTokenKind.Volume : TrackerTokenKind.Effect;
            }
        }

        for (int i = 0; i < kinds.Length; i++) Add(tokens, kinds[i], row.Words[i]);
    }
}
