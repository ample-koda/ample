using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the on-screen keyboard (todo K1) needs of a song: the block it plays, the sound of its notes, and a take written into the chosen clip.</summary>
public sealed partial class SongDocument
{
    /// <summary>Gets the General MIDI sounds of the project (the own sound of the keyboard, as the piano roll plays its keys).</summary>
    public GmNoteSounds NoteSounds => session.NoteSounds;

    /// <summary>Gets the block chosen on the board, or null.</summary>
    public string? ChosenBlock => board.SelectedBlock;

    /// <summary>
    /// Writes the notes of a take into a clip as one change that Undo takes back: into the chosen block when it is a midi-clip (the notes are added to the ones it
    /// has, from its first beat), else into a new clip (as the notes played while Fuse plays).
    /// </summary>
    /// <param name="notes">The notes, in beats from the start of the take.</param>
    /// <returns>The clip they went into.</returns>
    public string WritePlayedNotes(IReadOnlyList<ToolNote> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (notes.Count == 0) return string.Empty;
        double beats = Parsed?.Project?.BeatsPerBar ?? 4;
        int bars = Math.Max(1, (int)Math.Ceiling(notes.Max(n => n.Start + n.Length) / beats));
        if (ChosenBlock is not { } clip || Parsed?.Blocks.FirstOrDefault(b => b.Name == clip) is not { Type: "midi-clip" })
        {
            KeepPlayedNotes(notes, bars);
            return board.SelectedBlock ?? string.Empty;
        }

        ApplyEdit(
            (doc, text) =>
            {
                BlockNode? block = doc.Blocks.FirstOrDefault(b => b.Name == clip);
                if (block is null) return (null, $"The clip {clip} is not in the song any more.");
                string had = block.Parameters.LastOrDefault(p => p.Name == "notes")?.Value.Trim().Trim('"') ?? string.Empty;
                string written = "\"" + RollTools.WithNotes(had, beats, notes) + "\"";
                EditResult set = Edits.SetParameter(doc, clip, "notes", written);
                if (!set.Ok) return (null, set.Error);
                string withNotes = Edits.Apply(text, set.Edits);
                int length = int.TryParse(Ample.Language.UnitValues.Bare(block.Parameters.LastOrDefault(p => p.Name == "bars")?.Value.Trim() ?? string.Empty, "bars"),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
                if (length >= bars) return (withNotes, null);
                // D4: the notes and the longer length from the one model; a length that cannot be written leaves the notes, as before
                (string? both, _) = Edits.WithParameters(doc, text, clip, [("notes", written), ("bars", bars.ToString(CultureInfo.InvariantCulture))], session.Parse);
                return (both ?? withNotes, null);
            },
            $"Recorded {notes.Count} notes from the keyboard into {clip}.");
        return clip;
    }
}
