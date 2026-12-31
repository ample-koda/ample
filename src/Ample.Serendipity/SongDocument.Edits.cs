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
    // what a split needs to write a clip that begins again at every placement (TimelineClipEdits.Split): the parser, with the song as it is already read
    private SongEditContext SplitContext(AmpleDocument doc, string text) => new(session.Spec, t => string.Equals(t, text, StringComparison.Ordinal) ? doc : session.Parse(t), session.NoteOptions);

    internal SongEditResult? EditSong(Func<string, SongEditContext, SongEditResult> edit, string done)
    {
        SongEditResult? made = null;
        ApplyEdit(
            (doc, text) =>
            {
                // the rules work with the lines of a block, as SongEdits.Run gives them to the web: a block on one line is written over several lines for them, and
                // goes back to its line when the edit left it as it was
                SongEditContext context = new(session.Spec, t => string.Equals(t, text, StringComparison.Ordinal) ? doc : session.Parse(t), session.NoteOptions);
                made = SpreadText.Around(text, session.Spec, song => edit(song, context));
                return (made.Text, made.Error);
            },
            done);
        return made is { Ok: true } ? made : null;
    }

    // an edit of clips: the status line says what was done and, behind it, what the other clips could not keep
    private void EditClips(Func<string, SongEditContext, SongEditResult> edit, string done)
    {
        if (EditSong(edit, done)?.Summary is { } note) Say($"{done} {note}");
    }

    private void MoveClip(string block, int part, int at, int length, bool moved) =>
        EditClips((t, context) => ArrangedClips.With(t, context, block, [new ClipBarsWish(part, at, length, moved)]), $"{block} now plays from bar {at} for {length} bar(s).");

    private void RemoveClip(string block, int part) =>
        EditClips((t, context) => ArrangedClips.Without(t, context, block, [part]), $"Removed clip {part + 1} of {block}.");
}
