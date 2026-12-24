namespace Ample.Language;

/// <summary>
/// What an assistant is told about the names of the notes on the person's screen (the behaviour <c>notes.names</c>): with C5 for middle C, "play a C5" means another note than in the
/// song text. With the names of the language there is nothing to tell. Both Studios send these words.
/// </summary>
public static class SpokenNoteNames
{
    /// <summary>Middle C is C4, as in the song text.</summary>
    public const string C4 = "c4";

    /// <summary>Middle C is C5 on the screen of the person.</summary>
    public const string C5 = "c5";

    /// <summary>Holds a value to a known one.</summary>
    /// <param name="style">The value of a request.</param>
    /// <returns><see cref="C5"/>, or <see cref="C4"/> for everything else.</returns>
    public static string Known(string? style) => style == C5 ? C5 : C4;

    /// <summary>Gives the words for the assistant, or nothing when it knows already.</summary>
    /// <param name="style">How the person sees the names now.</param>
    /// <param name="told">What the assistant was told last in this conversation, or null.</param>
    /// <returns>One paragraph, or an empty text.</returns>
    public static string Note(string? style, string? told = null)
    {
        string now = Known(style);
        if (now == Known(told)) return string.Empty;
        return now == C5
            ? "Note names: the screen of the person calls middle C (MIDI 60) C5. The song text and every tool call it C4 (c4), and that does not change. "
                + "So a note name the person says is one octave lower in the song: their C5 is c4, their A3 is a2. Text they quote from the song keeps the names of the song. "
                + "When you name a note to the person, use their names; in the song and in tool calls always use the names of the song."
            : "Note names: the screen of the person calls middle C (MIDI 60) C4 again, the same as the song text. Use those names.";
    }
}
