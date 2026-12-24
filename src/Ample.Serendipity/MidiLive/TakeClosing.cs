using System.Globalization;

namespace Ample.Serendipity.MidiLive;

/// <summary>A song that closes while a take that was played for it is not in a song yet: the person chooses, and whatever is chosen the notes are not lost.</summary>
internal static class TakeClosing
{
    /// <summary>Asks what to do with the take, when there is one. Called before the question about unsaved changes: a take that is kept is a change of the song.</summary>
    /// <param name="takes">The recorder.</param>
    /// <param name="song">The song that closes, or null for a take without a song (the Studio closes).</param>
    /// <param name="bendRange">The semitones of the wheel.</param>
    /// <param name="ask">Asks: the question and the answers; gives the index of the answer, the last one changes nothing.</param>
    /// <param name="copy">Puts a text on the clipboard.</param>
    /// <returns>False when the song has to stay open.</returns>
    public static bool Settle(TakeSession takes, SongDocument? song, double bendRange, Func<string, IReadOnlyList<string>, int> ask, Action<string> copy)
    {
        if (takes.IsOn && song is null) takes.Stop();
        if (song is not null ? !takes.WaitsFor(song) : takes.Pending is null) return true;
        if (takes.Pending is not { } take) return true;
        string notes = TakeWords.Content(take);
        string bars = take.Bars == 1 ? "1 bar" : take.Bars.ToString(CultureInfo.InvariantCulture) + " bars";
        string aside = takes.CanStore ? "Leave it in Takes" : "Copy it as a clip";   // without a project that can be written there is no next time
        string question = $"The last take ({bars}, {notes}) is not in {(song is null ? "a song" : System.IO.Path.GetFileName(song.Path))} yet.";
        string[] answers = song is null ? [aside, "Cancel"] : ["Keep in the song", aside, "Cancel"];
        int answer = ask(question, answers);
        if (answer < 0 || answer >= answers.Length - 1) return false;
        if (answers[answer] != aside)
        {
            if (takes.KeepIn(song!, bendRange) is not { } why) return true;
            ask($"The take was not kept: {why.TrimEnd('.')}. It is still here.", ["OK"]);
            return false;
        }

        if (!takes.CanStore) copy(AsClip(take, TakeEdit.Keep(take, new TakeChoice())));
        takes.PutAside();
        return true;
    }

    /// <summary>The notes of a take as a clip for the clipboard.</summary>
    /// <param name="take">The take.</param>
    /// <param name="parts">What of it.</param>
    /// <returns>The text of a midi-clip per part.</returns>
    public static string AsClip(Take take, IReadOnlyList<KeptPart> parts) => string.Join('\n', parts.Select(part =>
    {
        IReadOnlyList<ToolNote> notes = [.. part.Notes.Select(n => n.Drawn with { Start = n.Start - (part.InSong ? part.From : 0) })];
        return "midi-clip " + (part.Target == LiveTarget.Drums ? "drums-notes" : "played-notes") + " {\n  bars "
            + VirtualKeys.TakeBars(notes, take.BeatsPerBar).ToString(CultureInfo.InvariantCulture)
            + "\n  notes \"" + RollTools.WithNotes(string.Empty, take.BeatsPerBar, notes) + "\"\n}\n";
    }));
}
