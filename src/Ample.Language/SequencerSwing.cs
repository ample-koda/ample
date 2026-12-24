namespace Ample.Language;

/// <summary>
/// The swing of a <c>sequencer</c>: <c>swing 30%</c> in the block for every channel, <c>swing=30</c> on a channel for that one. The word, the range (0 to 60 %) and the meaning are those of a
/// <c>drums</c> block, and so is the rule (<see cref="Swing"/>): the odd steps come later by a part of a step. A drum row and a strum swing on the steps they are written in, as a drum grid does;
/// notes swing on sixteenth notes, as <c>|> swing(30%, 1/16)</c> does. A loop and the controllers of an imported MIDI file stay where they are. Without the word nothing moves and nothing of a
/// take changes. Twin: web/lib/sequencer-swing.mjs; the cases of both are spec-tests/sequencer-swing/cases.json. @ample:swing
/// </summary>
public static class SequencerSwing
{
    /// <summary>The parameter of the block and the setting of a channel.</summary>
    public const string Word = "swing";

    /// <summary>A sixteenth note in millionths of a quarter note: the steps that notes swing on.</summary>
    public const long Sixteenth = NotePipeline.Beat / 4;

    /// <summary>The swing of a channel: its own, else that of the block.</summary>
    /// <param name="block">The value of the block, or null.</param>
    /// <param name="channel">The value of the channel, or empty.</param>
    /// <returns>Hundredths of a percent, 0 to <see cref="Swing.MaxHundredths"/>; null when the channel says something that is no number.</returns>
    public static int? Of(string? block, string? channel)
    {
        string own = Bare(channel);
        if (own.Length == 0) return Math.Clamp(Decibels.Hundredths(Bare(block), 0), 0, Swing.MaxHundredths);
        int read = Decibels.Hundredths(own, int.MinValue);
        return read == int.MinValue ? null : Math.Clamp(read, 0, Swing.MaxHundredths);
    }

    /// <summary>A note of a row with its swing. A piece that goes on over the bar line still ends there, so that the next piece follows it.</summary>
    /// <param name="note">The note, its place in its bar.</param>
    /// <param name="hundredths">The swing.</param>
    /// <param name="bar">The length of the bar, in millionths of a quarter note.</param>
    /// <returns>The note, the same one when it stays.</returns>
    public static StructuredMidiNote Note(StructuredMidiNote note, int hundredths, long bar)
    {
        ArgumentNullException.ThrowIfNull(note);
        long later = Swing.NoteOffset(note.BeatMicrobeats, Sixteenth, 1, hundredths);
        if (later == 0) return note;
        long length = note.TieId >= 0 && note.BeatMicrobeats + (long)note.LengthMicrobeats >= bar ? Math.Max(1, note.LengthMicrobeats - later) : note.LengthMicrobeats;
        long Ticks(long micro) => (micro * note.TicksPerQuarter) / NotePipeline.Beat;
        return note with
        {
            BeatMicrobeats = checked((int)(note.BeatMicrobeats + later)),
            LengthMicrobeats = (int)length,
            BeatTicks = note.BeatTicks + Ticks(later),
            LengthTicks = length == note.LengthMicrobeats ? note.LengthTicks : Math.Max(1, note.LengthTicks - Ticks(later)),
        };
    }

    private static string Bare(string? value) => Comments.WithoutTrailing(value ?? string.Empty).Trim().Trim('"').Trim().TrimEnd('%').Trim();
}
