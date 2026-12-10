using System.Globalization;
using System.IO;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The notes of a MIDI file of the project (all tracks or one), paired as the engine pairs them, in ticks of the file.</summary>
/// <param name="Notes">The notes.</param>
/// <param name="Ppq">The ticks per quarter note of the file.</param>
/// <param name="Truncated">Whether the file had more notes than are read.</param>
public sealed record MidiFileNotes(IReadOnlyList<MidiNoteSpan> Notes, int Ppq, bool Truncated)
{
    /// <summary>The most notes that are read (the read-only roll and a copy are bounded).</summary>
    public const int MaxNotes = 100_000;

    /// <summary>
    /// Reads the notes of the MIDI file of a <c>midi</c> block (its <c>file</c> and <c>track</c> parameters), the way the server route <c>/api/midi/notes</c> does: a path inside the
    /// project only (a link that leads out is refused), the size limit of the engine, the notes paired with sustain and note resets.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The midi block.</param>
    /// <returns>The notes.</returns>
    /// <exception cref="AmpleException">The block names no MIDI file of the project, or the file does not read (AMP5501).</exception>
    public static MidiFileNotes Read(string projectRoot, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string full = BuiltInRenderers.MidiFile(projectRoot, block) ?? throw new AmpleException("AMP5501", "The MIDI file must be a project-contained .mid or .midi file.");
        SmfFile file;
        try
        {
            file = SmfReader.Parse(BuiltInRenderers.ReadMidiFile(full), SmfLimits.Standard);
        }
        catch (SmfFormatException ex)
        {
            throw new AmpleException("AMP5501", ex.Message);
        }

        string selected = block.Parameters.LastOrDefault(p => p.Name == "track")?.Value.Trim().Trim('"') ?? "all";
        int[] tracks = selected.Length == 0 || selected == "all"
            ? [.. Enumerable.Range(0, file.Tracks.Count)]
            : int.TryParse(selected, NumberStyles.None, CultureInfo.InvariantCulture, out int one) && one >= 0 && one < file.Tracks.Count ? [one] : [];
        List<MidiNoteSpan> notes = [];
        bool truncated = false;
        foreach (int index in tracks)
        {
            foreach (MidiNoteSpan note in MidiNotePairer.Pair(file.Tracks[index], index).Notes)
            {
                if (notes.Count >= MaxNotes) { truncated = true; break; }
                notes.Add(note);
            }
        }

        return new MidiFileNotes([.. notes.OrderBy(n => n.StartTick).ThenBy(n => n.Pitch)], Math.Max(1, file.TicksPerQuarter), truncated);
    }

    /// <summary>
    /// Writes the notes as the compact notes text of a midi-clip in bars and beats (<c>bar:beat:length:pitch:velocity</c>, the form the native roll edits), so a note over a bar line stays
    /// one note; channel, bank and program follow as three more fields only when one of them is not 0 (the roll keeps such an entry as it is).
    /// </summary>
    /// <param name="beatsPerBar">The beats of a bar of the song.</param>
    /// <param name="plain">Leave channel, bank and program out: the text the roll shows (it draws only plain notes; the copy keeps them).</param>
    /// <returns>The text, without quotes.</returns>
    public string ToNotesText(double beatsPerBar, bool plain = false)
    {
        double bar = beatsPerBar > 0 ? beatsPerBar : 4;
        StringBuilder sb = new();
        foreach (MidiNoteSpan n in Notes)
        {
            double start = n.StartTick / (double)Ppq, length = Math.Max(1, n.EndTick - n.StartTick) / (double)Ppq;
            int barIndex = (int)Math.Floor(start / bar);
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(barIndex + 1).Append(':').Append(NotesText.Number(start - (barIndex * bar))).Append(':').Append(NotesText.Number(length)).Append(':')
                .Append(n.Pitch).Append(':').Append(Math.Clamp(n.Velocity, 1, 127));
            if (!plain && (n.Channel != 0 || n.Bank != 0 || n.Program != 0))
            {
                sb.Append(':').Append(n.Channel).Append(':').Append(n.Bank).Append(':').Append(n.Program);
            }
        }

        return sb.ToString();
    }

    /// <summary>The notes as a take in beats (for the review of the bars to keep), each with its channel, bank and program when one of them is not 0.</summary>
    /// <returns>The notes.</returns>
    public IReadOnlyList<ToolNote> ToTake() =>
    [
        .. Notes.Select(n => new ToolNote(
            n.StartTick / (double)Ppq,
            Math.Max(1, n.EndTick - n.StartTick) / (double)Ppq,
            n.Pitch,
            Math.Clamp(n.Velocity, 1, 127),
            n.Channel != 0 || n.Bank != 0 || n.Program != 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $":{n.Channel}:{n.Bank}:{n.Program}") : string.Empty)),
    ];
}
