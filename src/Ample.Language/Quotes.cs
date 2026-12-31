namespace Ample.Language;

/// <summary>
/// The one rule for a backslash in a text between quotes, for everything that walks over a line of the song language: inside quotes a backslash takes
/// the next character along, always. So <c>\"</c> does not end the text and <c>\\</c> is one character. Nothing looks at what follows a quote.
/// The parser reads a statement, a header word and a value by this function, and every other reader of song text does too; the web has the same
/// rule in web/lib/quotes.mjs, and spec-tests/quotes/cases.json holds both to it. The note language, a sequence and the lists of a tracker block
/// have no escapes: their readers do not ask this.
/// </summary>
public static class Quotes
{
    /// <summary>
    /// Steps over an escaped character: <paramref name="i"/> goes to it, and the loop goes on after it. A line break is never stepped over, so a
    /// reader of several lines still sees every line end; a text that ends in a backslash is not closed on its line.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="i">The place; moved to the escaped character.</param>
    /// <param name="quoted">Whether the place is between quotes.</param>
    /// <returns>True when a character was stepped over: the caller goes on with the next one.</returns>
    public static bool Escape(ReadOnlySpan<char> text, ref int i, bool quoted)
    {
        if (!quoted || text[i] != '\\' || i + 1 >= text.Length || text[i + 1] == '\n') return false;
        i++;
        return true;
    }

    // A song or a component file that says ample 1 to ample 3 is read as it was read before the one rule, in every reader that did not step over an
    // escaped character then: such a song must sound as it did. Those readers ask EscapeFrom4 and Turns. The rule holds only where the version is
    // known to be ample 4 or later: the parse of a song, the read of a component file and the build of an audio graph say it (For), and a reader
    // of a whole text asks the text (ForText, ForLines). A reader of one line that nobody told a version reads as before ample 4, whatever the
    // song: that is what it did, for every song. One thread: the three places that say a version are not async and start no work on another thread.
    [ThreadStatic]
    private static sbyte told;   // 0: nobody said, 1: before ample 4, 2: ample 4 or later

    /// <summary>Gets a value indicating whether the text that is read now is read as before the one rule (<see cref="AmpleVersions.QuoteRuleFrom"/>).</summary>
    public static bool Old => told != 2;

    /// <summary>Says for the work inside the scope which version the text has; the reading before it comes back when the scope ends.</summary>
    /// <param name="version">The ample version of the song or the file; null keeps the reading of the work around it.</param>
    /// <returns>The scope.</returns>
    public static Scope For(int? version)
    {
        Scope scope = new(told);
        if (version is { } stated) told = stated < AmpleVersions.QuoteRuleFrom ? (sbyte)1 : (sbyte)2;
        return scope;
    }

    /// <summary>
    /// As <see cref="For"/> for a reader of a whole text that nobody told a version: the text says it, a module or component file on its own ample line
    /// (a text that says none is ample 1).
    /// </summary>
    /// <param name="text">The whole text.</param>
    /// <returns>The scope.</returns>
    public static Scope ForText(string text) => For(told == 0 ? AmpleVersions.OfLines(text.Split('\n')) : null);

    /// <summary>As <see cref="ForText"/> for the lines of a whole song.</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The scope.</returns>
    public static Scope ForLines(IReadOnlyList<string> lines) => For(told == 0 ? AmpleVersions.OfLines(lines) : null);

    /// <summary>As <see cref="Escape"/> where the text is known to be of ample 4 or later; never otherwise: these readers did not step over a character before.</summary>
    /// <param name="text">The text.</param>
    /// <param name="i">The place; moved to the escaped character.</param>
    /// <param name="quoted">Whether the place is between quotes.</param>
    /// <returns>True when a character was stepped over.</returns>
    public static bool EscapeFrom4(ReadOnlySpan<char> text, ref int i, bool quoted) => told == 2 && Escape(text, ref i, quoted);

    /// <summary>
    /// Whether the character opens or closes a text. In a text of ample 4 every quote that <see cref="EscapeFrom4"/> did not step over does. Before
    /// it these readers asked whether a backslash stands right before the quote, also outside a text and also after two backslashes.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="i">The place.</param>
    /// <returns>True for a quote that turns the reading.</returns>
    // quotes-ok: this is the reading itself; its callers ask EscapeFrom4 first
    public static bool Turns(ReadOnlySpan<char> text, int i) => text[i] == '"' && !(told != 2 && i > 0 && text[i - 1] == '\\');

    /// <summary>The reading of the work around a scope, put back when the scope ends.</summary>
    public readonly struct Scope : IDisposable, IEquatable<Scope>
    {
        private readonly sbyte before;

        internal Scope(sbyte before) => this.before = before;

        /// <inheritdoc/>
        public void Dispose() => told = before;

        /// <inheritdoc/>
        public bool Equals(Scope other) => before == other.before;

        /// <inheritdoc/>
        public override bool Equals(object? obj) => obj is Scope other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => before;

        /// <summary>Whether two scopes put the same reading back.</summary>
        public static bool operator ==(Scope left, Scope right) => left.Equals(right);

        /// <summary>Whether two scopes put another reading back.</summary>
        public static bool operator !=(Scope left, Scope right) => !left.Equals(right);
    }
}
