using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The edits of the song text whose rules are in <see cref="SongEdits"/> (docs/song-edits.md): the Studio only says what the person did.</summary>
public sealed partial class SongDocument
{
    /// <summary>Writes a turn of the wheel in the mixer that still waits for its rest.</summary>
    internal void LandTurns() => mixer.FlushWheel();

    /// <summary>Makes an edit of the song as it is now, as one change that Undo takes back and one step for Redux; a refusal goes to the status line, the same text is no change.</summary>
    /// <param name="edit">The edit, on the text and with a parser that has the model of that text already.</param>
    /// <param name="done">What the person did, for the status line and the history.</param>
    /// <returns>The result, with what is chosen after the edit; null when it was refused.</returns>
    internal SongEditResult? EditSong(Func<string, SongEditContext, SongEditResult> edit, string done)
    {
        SongEditResult? made = null;
        ApplyEdit(
            (doc, text) =>
            {
                made = edit(text, new SongEditContext(session.Spec, t => string.Equals(t, text, StringComparison.Ordinal) ? doc : session.Parse(t)));
                return (made.Text, made.Error);
            },
            done);
        return made is { Ok: true } ? made : null;
    }
}
