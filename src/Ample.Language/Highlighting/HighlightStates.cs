namespace Ample.Language.Highlighting;

/// <summary>
/// What each line of a document starts in, kept while a person types: a change tokenizes from its first line until a line starts in the state it had before, so a key
/// in a long song costs one line. AMPLE Studio and the Visual Studio extension both keep their lines with it.
/// </summary>
public sealed class HighlightStates
{
    private readonly List<HighlightPiece> scratch = new();
    private HighlightState[] starts = new HighlightState[2];   // per line, from 1

    /// <summary>Gets the lines tokenized so far (for the tests and the measurements).</summary>
    public long LinesTokenized { get; private set; }

    /// <summary>Gets the lines the states are for.</summary>
    public int LineCount => starts.Length - 1;

    /// <summary>What a line starts in.</summary>
    /// <param name="line">The line, from 1.</param>
    /// <returns>The state, or the default outside the document.</returns>
    public HighlightState StateAt(int line) => line >= 1 && line < starts.Length ? starts[line] : default;

    /// <summary>Works out the states of a whole document.</summary>
    /// <param name="lineCount">How many lines it has.</param>
    /// <param name="text">The text of a line (from 1), without its line break.</param>
    /// <returns>True when a line starts in another state than before.</returns>
    public bool Reset(int lineCount, Func<int, string> text)
    {
        HighlightState[] old = starts;
        starts = new HighlightState[lineCount + 1];
        for (int line = 1; line < lineCount; line++) starts[line + 1] = Tokenize(text(line), starts[line]);
        if (lineCount > 0) Tokenize(text(lineCount), starts[lineCount]);
        if (old.Length != starts.Length) return old.Concat(starts).Any(s => s != default);
        return !old.SequenceEqual(starts);
    }

    /// <summary>
    /// Works out the states after a change: the lines before it keep theirs (a state depends only on the text above), the lines from the changed one on are tokenized
    /// until a line after the change starts in the state it had before, and the rest move with the line count.
    /// </summary>
    /// <param name="first">The first changed line, from 1.</param>
    /// <param name="last">The last line of the new text of the change.</param>
    /// <param name="lineCount">How many lines the document has now.</param>
    /// <param name="text">The text of a line (from 1), without its line break.</param>
    /// <returns>The last line whose colours can differ: <paramref name="last"/>, or a later line that starts in another state now.</returns>
    public int Change(int first, int last, int lineCount, Func<int, string> text)
    {
        HighlightState[] old = starts;
        int delta = lineCount - LineCount;
        starts = new HighlightState[lineCount + 1];
        Array.Copy(old, starts, first + 1);
        int differs = last;
        for (int line = first; line <= lineCount; line++)
        {
            HighlightState state = Tokenize(text(line), starts[line]);
            int below = line + 1;
            if (below > lineCount) break;
            starts[below] = state;
            if (below <= last) continue;
            if (old[below - delta] == state)
            {
                Array.Copy(old, below - delta, starts, below, old.Length - (below - delta));   // from here on every line is as before, moved by the change
                break;
            }

            differs = below;
        }

        return differs;
    }

    private HighlightState Tokenize(string text, HighlightState state)
    {
        LinesTokenized++;
        return AmpleHighlighter.TokenizeLine(text, state, scratch);
    }
}
