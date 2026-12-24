using Ample.Tracker.Foundations;

namespace Ample.Tracker.Text;

/// <summary>Reads the words of a statement one after the other, and reports what it cannot read.</summary>
internal sealed class WordCursor
{
    private readonly string text;
    private readonly List<Word> words;
    private readonly List<TrackerIssue> issues;
    private readonly string place;
    private readonly Word last;
    private int at;

    /// <summary>Makes it for a statement; comments are left out.</summary>
    internal WordCursor(string text, string place, List<TrackerIssue> issues)
    {
        this.text = text;
        this.place = place;
        this.issues = issues;
        words = [];
        foreach (Word w in Lexer.Words(text, 0, text.Length))
        {
            if (w.Kind != WordKind.Comment) words.Add(w);
        }

        last = new Word(WordKind.End, text.Length, text.Length, "", true);
    }

    /// <summary>The next word; it stays.</summary>
    internal Word Peek => at < words.Count ? words[at] : last;

    /// <summary>Whether there are no more words.</summary>
    internal bool Done => at >= words.Count;

    /// <summary>Whether the next word starts as a number does.</summary>
    internal bool IsNumber => Peek.Kind == WordKind.Word && Peek.Value.Length > 0 && Num.IsNumber(Peek.Value);

    /// <summary>The next word; it is taken.</summary>
    internal Word Take()
    {
        Word w = Peek;
        at++;
        return w;
    }

    /// <summary>Takes the next word when it is this one.</summary>
    internal bool TakeIf(string word)
    {
        if (Peek.Kind != WordKind.Word || Peek.Value != word) return false;
        at++;
        return true;
    }

    /// <summary>Takes the next word when it is of this kind.</summary>
    internal bool TakeKind(WordKind kind)
    {
        if (Peek.Kind != kind) return false;
        at++;
        return true;
    }

    /// <summary>Reports something wrong about a word.</summary>
    internal void Put(string code, TrackerSeverity severity, string message, Word w, string? fix = null) =>
        issues.Add(new TrackerIssue(code, severity, message, PlaceOf(text, w.Start, w.End), fix));

    /// <summary>Reports an error about a word.</summary>
    internal void Error(string code, string message, Word w, string? fix = null) => Put(code, TrackerSeverity.Error, message, w, fix);

    /// <summary>The place of a piece of a statement: its line from 0 and its columns from 1.</summary>
    internal static TrackerPlace PlaceOf(string text, int start, int end)
    {
        int line = Lexer.CountLines(text, 0, start), from = start == 0 ? -1 : text.LastIndexOf('\n', start - 1);
        return new TrackerPlace(line, start - from, Math.Max(end, start + 1) - from);
    }

    /// <summary>Skips the rest of the line, but no brace.</summary>
    internal void SkipLine()
    {
        if (!Done) at++;
        while (!Done && !Peek.First && Peek.Kind != WordKind.Open && Peek.Kind != WordKind.Close) at++;
    }

    /// <summary>Skips a block with everything in it.</summary>
    internal void SkipBlock()
    {
        int depth = 0;
        while (!Done)
        {
            Word w = Take();
            if (w.Kind == WordKind.Open) depth++;
            if (w.Kind == WordKind.Close) depth--;
            if (depth <= 0) return;
        }
    }

    /// <summary>Reports a word that the statement does not know.</summary>
    internal void Unknown(string place)
    {
        Word w = Take();
        List<string> names = [];
        foreach (TextWord known in TextWords.All)
        {
            if (known.Place == place) names.Add(known.Name);
        }

        string near = TextWords.Near(w.Value, [.. names]);
        string end = near.Length > 0 ? $"; {near} was meant?" : ".";
        string what = w.Kind == WordKind.Text ? "A text" : w.Value;
        string message = w.Kind == WordKind.Bad ? "This text has no closing quote." : $"{what} has no meaning here{end}";
        Error("AMP7007", message, w, near.Length > 0 ? $"write {near}" : null);
        if (w.Kind == WordKind.Open)
        {
            at--;
            SkipBlock();
        }
    }

    /// <summary>A whole number in a range; else it is reported and the other value is given.</summary>
    internal int Int(string what, int from, int to, int otherwise)
    {
        Word w = Peek;
        int v = w.Kind == WordKind.Word ? Num.Int(w.Value, int.MinValue) : int.MinValue;
        if (v == int.MinValue)
        {
            Error("AMP7003", $"{what} needs a whole number from {from} to {to}{Behind(w)}", w);
            if (w.Kind == WordKind.Word && w.Value.Length > 0 && !(w.Value[0] >= 'a' && w.Value[0] <= 'z')) at++;
            return otherwise;
        }

        at++;
        if (v >= from && v <= to) return v;
        Error("AMP7003", $"{what} is {from} to {to}, not {v}.", w);
        return otherwise;
    }

    private static string Behind(Word w) => w.Kind == WordKind.End ? "." : w.Kind == WordKind.Text ? ", not a text." : $", not {w.Value}.";

    /// <summary>A number with a point in a range.</summary>
    internal double Number(string what, double from, double to, double otherwise)
    {
        Word w = Peek;
        double v = w.Kind == WordKind.Word ? Num.Parse(w.Value) : double.NaN;
        if (double.IsNaN(v))
        {
            Error("AMP7003", $"{what} needs a number from {Num.Shortest(from)} to {Num.Shortest(to)}{Behind(w)}", w);
            if (w.Kind == WordKind.Word && w.Value.Length > 0 && !(w.Value[0] >= 'a' && w.Value[0] <= 'z')) at++;
            return otherwise;
        }

        at++;
        if (v >= from && v <= to) return v;
        Error("AMP7003", $"{what} is {Num.Shortest(from)} to {Num.Shortest(to)}, not {w.Value}.", w);
        return otherwise;
    }

    /// <summary>A tempo in 1/10000 beats per minute.</summary>
    internal int Tempo(string what, int otherwise) => (int)Math.Floor(Number(what, 1, 1000, otherwise / 10000.0) * 10000 + 0.5);

    /// <summary>A text in quotes.</summary>
    internal string Text(string what)
    {
        Word w = Peek;
        if (w.Kind == WordKind.Text)
        {
            at++;
            return w.Value;
        }

        Error("AMP7003", w.Kind == WordKind.Bad ? $"{what}: this text has no closing quote." : $"{what} needs a text in quotes{Behind(w)}", w);
        if (w.Kind == WordKind.Bad) at++;
        return "";
    }

    /// <summary>One of a list of words, by number; -1 and a report when it is none of them.</summary>
    internal int Choice(string what, string[] choices)
    {
        Word w = Peek;
        int found = w.Kind == WordKind.Word ? Array.IndexOf(choices, w.Value) : -1;
        if (found >= 0)
        {
            at++;
            return found;
        }

        string near = w.Kind == WordKind.Word ? TextWords.Near(w.Value, choices) : "";
        string all = string.Join(", ", choices);
        Error("AMP7007", $"{what} is one of: {all}{Behind(w)}", w, near.Length > 0 ? $"write {near}" : null);
        if (w.Kind == WordKind.Word) at++;
        return -1;
    }

    /// <summary>Two numbers with two points between them, as one number each; null and a report when it is no range.</summary>
    internal int[]? Range(string what, int most)
    {
        Word w = Peek;
        int dots = w.Kind == WordKind.Word ? w.Value.IndexOf("..", StringComparison.Ordinal) : -1;
        int from = dots > 0 ? Num.Int(w.Value.Substring(0, dots), -1) : -1, to = dots > 0 ? Num.Int(w.Value.Substring(dots + 2), -1) : -1;
        if (w.Kind == WordKind.Word) at++;
        if (from >= 0 && to >= from && to <= most) return [from, to];
        Error("AMP7003", $"{what} needs two numbers such as 0..{Math.Min(most, 100)}, the first not above the second and at most {most}{Behind(w)}", w);
        return null;
    }

    /// <summary>Six hex digits behind a hash sign; null and a report when it is none.</summary>
    internal int? Color()
    {
        Word w = Take();
        if (w.Kind == WordKind.Word && w.Value.Length == 7 && w.Value[0] == '#') return (int)Num.Hex(w.Value.Substring(1, 6));
        Error("AMP7003", $"A colour is a hash sign and six hex digits, such as #FF8800{Behind(w)}", w);
        return null;
    }

    /// <summary>Hex digits of a number of 64 behind an equals sign, in the lower case.</summary>
    internal string Hash()
    {
        Word w = Peek;
        if (TakeKind(WordKind.Equals))
        {
            w = Take();
            bool good = w.Kind == WordKind.Word && w.Value.Length == 64;
            for (int i = 0; i < w.Value.Length && good; i++) good = Lexer.IsHex(w.Value[i]);
            if (good) return w.Value.ToLowerInvariant();
        }

        Error("AMP7026", "A fingerprint is sha256= and 64 hex digits.", w);
        return "";
    }

    /// <summary>Weights with commas between them.</summary>
    internal uint[] Swing(string what)
    {
        Word w = Take();
        string[] parts = w.Value.Split(',');
        uint[] swing = new uint[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            double v = w.Kind == WordKind.Word ? Num.Parse(parts[i]) : double.NaN;
            if (!(v >= 0 && v <= uint.MaxValue && v == Math.Floor(v)) || parts.Length > ModelLimits.Rows)
            {
                Error("AMP7003", $"{what} is a row of whole numbers with commas, one for each row of a beat; 16777216 is even.", w);
                return [];
            }

            swing[i] = (uint)v;
        }

        return swing;
    }

    /// <summary>The opening brace of a block; without it the statement is reported.</summary>
    internal bool Open(string what)
    {
        if (TakeKind(WordKind.Open)) return true;
        Error("AMP7005", $"{what} needs a {{ here{Behind(Peek)}", Peek);
        return false;
    }

    /// <summary>Whether a block goes on; its closing brace is taken.</summary>
    internal bool Inside() => !Done && !TakeKind(WordKind.Close);

    /// <summary>The bytes in a block of base64, or those of a list of hex pairs.</summary>
    internal byte[] Base64(string what)
    {
        Word first = Peek;
        string all = "";
        if (!Open(what)) return [];
        while (Inside())
        {
            Word w = Take();
            all += w.Kind == WordKind.Equals ? "=" : w.Value;
        }

        byte[]? bytes = Base64Text.Read(all);
        if (bytes is not null) return bytes;
        Error("AMP7026", $"{what} holds characters that are no base64.", first);
        return [];
    }

    /// <summary>The hex pairs that stand next.</summary>
    internal byte[] Hex()
    {
        List<byte> bytes = [];
        while (Peek.Kind == WordKind.Word && Peek.Value.Length % 2 == 0 && Lexer.IsHex(Peek.Value[0]) && Num.Hex(Peek.Value.Substring(0, 2)) >= 0)
        {
            Word w = Peek;
            for (int i = 0; i < w.Value.Length; i += 2)
            {
                long v = Num.Hex(w.Value.Substring(i, 2));
                if (v < 0) return bytes.ToArray();
                bytes.Add((byte)v);
            }

            at++;
        }

        return bytes.ToArray();
    }

    /// <summary>What is left of a line that should have ended is reported.</summary>
    internal void Finish()
    {
        while (!Done)
        {
            Word w = Peek;
            if (w.Kind == WordKind.Close)
            {
                Error("AMP7000", "This brace closes nothing.", w);
                at++;
                continue;
            }

            Unknown(place);
        }
    }
}
