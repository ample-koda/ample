namespace Ample.Tracker.Text;

/// <summary>Cuts a text into statements; those that did not change since an earlier reading are taken over.</summary>
internal static class TextSplit
{
    /// <summary>How many characters at the start of two texts are the same.</summary>
    //js: // How many characters at the start of two texts are the same.
    //js: export function textSplitSameHead(a, b) {
    //js:   const most = Math.min(a.length, b.length);
    //js:   let at = 0;
    //js:   for (let step = 4096; step > 0; step = Math.trunc(step / 16)) {
    //js:     while (at + step <= most && a.slice(at, at + step) === b.slice(at, at + step)) at += step;
    //js:   }
    //js:   return at;
    //js: }
    //js-skip
    internal static int SameHead(string a, string b) => a.AsSpan().CommonPrefixLength(b);

    /// <summary>How many characters at the end of two texts are the same, at most a number.</summary>
    //js:
    //js: // How many characters at the end of two texts are the same, at most a number.
    //js: export function textSplitSameTail(a, b, most) {
    //js:   let at = 0;
    //js:   for (let step = 4096; step > 0; step = Math.trunc(step / 16)) {
    //js:     while (at + step <= most && a.slice(a.length - at - step, a.length - at) === b.slice(b.length - at - step, b.length - at)) at += step;
    //js:   }
    //js:   return at;
    //js: }
    //js-skip
    internal static int SameTail(string a, string b, int most)
    {
        int at = 0;
        while (at + 256 <= most && a.AsSpan(a.Length - at - 256, 256).SequenceEqual(b.AsSpan(b.Length - at - 256, 256))) at += 256;
        while (at < most && a[a.Length - at - 1] == b[b.Length - at - 1]) at++;
        return at;
    }

    /// <summary>The statements of a text.</summary>
    internal static List<TextSection> Cut(string text, TrackerTextMap? before)
    {
        List<TextSection> found = [];
        if (before is null)
        {
            Lexer.Sections(text, 0, 1, [], found);
            return found;
        }

        string old = before.Text;
        List<TextSection> sections = before.Sections;
        int head = SameHead(old, text), tail = SameTail(old, text, Math.Min(old.Length, text.Length) - head), from = 0, line = 1, next = 0;
        while (next < sections.Count && sections[next].Closed && Lexer.LineEnd(old, sections[next].End) < head) next++;
        if (next > 0)
        {
            TextSection last = sections[next - 1];
            from = Math.Min(Lexer.LineEnd(text, last.End) + 1, text.Length);
            line = last.Line + last.Lines;
            for (int i = 0; i < next; i++) found.Add(sections[i]);
        }

        // A statement that starts in the part that is the same at the end can be taken over, when the reading comes to the start of its line
        // with no brace open.
        int by = text.Length - old.Length, first = sections.Count;
        while (first > next && LineStart(old, sections[first - 1].Start) > old.Length - tail) first--;
        int[] stops = new int[sections.Count - first];
        for (int i = 0; i < stops.Length; i++) stops[i] = LineStart(old, sections[first + i].Start) + by;
        int stop = Lexer.Sections(text, from, line, stops, found);
        if (stop < 0) return found;
        int kept = first + Array.IndexOf(stops, stop), nowLine = LineOf(text, found, stop);
        for (int i = kept; i < sections.Count; i++) found.Add(sections[i].Moved(by, nowLine - sections[kept].Line));
        return found;
    }

    private static int LineStart(string text, int at) => at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;

    // The line of a place behind the last statement that was found.
    private static int LineOf(string text, List<TextSection> found, int at)
    {
        if (found.Count == 0) return 1 + Lexer.CountLines(text, 0, at);
        TextSection last = found[found.Count - 1];
        return last.Line + Lexer.CountLines(text, last.Start, at);
    }
}
