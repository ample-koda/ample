using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// Whether the rows of a sequencer hold a bent note over a bar line (<see cref="TiedBends"/>). It reads what the build reads, in the same way: the sequence in the song, else
/// the file by the path rules of <see cref="EngineFiles.Resolve"/>, with <see cref="SequenceFile"/> and <see cref="SequenceRows"/>. The migration asks it for a sequence that is
/// in a file, the build for the identity of a take.
/// </summary>
public static class SequencerBends
{
    /// <summary>Gives what a host that knows the project says about the notes of a sequencer (<see cref="SongFacts.SequenceBends"/>).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The answers: true or false, or null when the sequence is missing or cannot be read.</returns>
    public static SequenceAnswers Resolver(string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        return new SequenceAnswers(
            (block, song) => InBothBars(song, (tempo, bar) => Has(projectRoot, block, tempo, bar, AmpleVersions.Current)),
            (block, song) => InBothBars(song, (tempo, bar) => SequencerTies.Differ(projectRoot, block, tempo, bar, AmpleVersions.Current)));

        static bool? InBothBars(SongFacts song, Func<string, (long, long), bool?> has)
        {
            // the rows count in the bar of the song or in four quarters (SequencerMeter): a note that is one over the bar line in either of them counts
            string tempo = song.Tempo.ToString("0.###", CultureInfo.InvariantCulture);
            bool? own = has(tempo, MidiMeter.Fraction(song.BeatsPerBar));
            bool? four = song.FourBeats ? own : has(tempo, (4, 1));
            return own == true || four == true ? true : own is null || four is null ? null : false;
        }
    }

    /// <summary>Whether a row of the sequence has a bent note over a bar line.</summary>
    /// <param name="projectRoot">The project folder, or null when there is none.</param>
    /// <param name="block">The sequencer.</param>
    /// <param name="tempo">The tempo of the song, for a formula row.</param>
    /// <param name="bar">The quarters of a bar of the rows as a fraction.</param>
    /// <param name="version">The version the block is read as.</param>
    /// <returns>True or false, or null when the sequence is missing or cannot be read.</returns>
    public static bool? Has(string? projectRoot, BlockNode block, string tempo, (long Quarters, long Over) bar, int version)
    {
        ArgumentNullException.ThrowIfNull(block);
        try
        {
            if (TextOf(projectRoot, block) is not { } text) return null;
            if (!text.Contains("bend", StringComparison.Ordinal)) return false;
            SequenceFile seq = SequenceFile.Parse(text);
            bool unread = false;
            foreach (SeqChannel channel in seq.Channels.Where(c => c.Type is "notes" or "bass" or "piano" or "llama" or "gm"))
            {
                int ppq = int.TryParse(channel.Get("ppq"), NumberStyles.None, CultureInfo.InvariantCulture, out int own) && own is >= 1 and <= 1_000_000 ? own : 1_000_000;
                foreach (SeqPattern pattern in seq.Patterns)
                {
                    string row = seq.RowsOf(pattern).GetValueOrDefault(channel.Name, string.Empty);
                    if (!row.Contains("bend", StringComparison.Ordinal)) continue;
                    if (!SequenceRows.TryRead(row, ppq, tempo, (decimal)bar.Quarters / bar.Over, out IReadOnlyList<StructuredMidiNote> notes, out _, version)) unread = true;
                    else if (TiedBends.Parts(notes, b => (b - 1) * bar.Quarters * 1_000_000L / bar.Over).Count > 0) return true;
                }
            }

            return unread ? null : false;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // a sequence in the song itself is used before a file, as the renderer does
    internal static string? TextOf(string? projectRoot, BlockNode block)
    {
        string? embedded = block.Parameters.FirstOrDefault(p => p.Name == "sequence")?.Value;
        if (!string.IsNullOrWhiteSpace(embedded)) return embedded;
        string file = block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty;
        if (file.Length == 0 || projectRoot is null) return null;
        string path = EngineFiles.Resolve(projectRoot, file);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }
}
