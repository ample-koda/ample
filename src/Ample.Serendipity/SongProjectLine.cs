using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Writes the tempo and the meter of a song into its composition line (plan/native-studio-gaps.md F3): the Properties panel edits them while no block is selected. The line
/// is read and written by <see cref="CompositionLine"/> (the usual order: ample, tempo, meter, master-seed), so the other settings of the line stay as they are.
/// </summary>
public static class SongProjectLine
{
    /// <summary>The song text with a new tempo, or the reason it was refused.</summary>
    /// <param name="document">The parsed song.</param>
    /// <param name="spec">The spec (its tempo range).</param>
    /// <param name="text">The song text.</param>
    /// <param name="typed">The tempo as typed (a number, "BPM" may follow).</param>
    public static (string? Text, string? Error) WithTempo(AmpleDocument document, SpecData spec, string text, string typed)
    {
        ArgumentNullException.ThrowIfNull(spec);
        string bare = (typed ?? string.Empty).Trim();
        if (bare.EndsWith("bpm", StringComparison.OrdinalIgnoreCase)) bare = bare[..^3].Trim();
        if (!double.TryParse(bare, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double tempo) || double.IsNaN(tempo))
        {
            return (null, $"The tempo is a number of beats per minute (found \"{typed}\").");
        }

        if (tempo < spec.MinTempo || tempo > spec.MaxTempo)
        {
            return (null, string.Create(CultureInfo.InvariantCulture, $"The tempo must be between {spec.MinTempo:0.##} and {spec.MaxTempo:0.##} BPM."));
        }

        string written = Math.Round(tempo, 2).ToString("0.##", CultureInfo.InvariantCulture);
        return Rewrite(document, text, parts => parts with { Tempo = written });
    }

    /// <summary>The song text with a new meter (4/4 takes the meter away, as a song without one is in 4/4), or the reason it was refused.</summary>
    /// <param name="document">The parsed song.</param>
    /// <param name="text">The song text.</param>
    /// <param name="typed">The meter as typed: top/bottom, the top 1 to 16 and the bottom 2, 4, 8 or 16.</param>
    public static (string? Text, string? Error) WithMeter(AmpleDocument document, string text, string typed)
    {
        string[] pieces = (typed ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).Split('/');
        if (pieces.Length != 2
            || !int.TryParse(pieces[0], NumberStyles.None, CultureInfo.InvariantCulture, out int top)
            || !int.TryParse(pieces[1], NumberStyles.None, CultureInfo.InvariantCulture, out int bottom)
            || top is < 1 or > 16
            || bottom is not (2 or 4 or 8 or 16))
        {
            return (null, $"The meter is written as 3/4: the top number 1 to 16, the bottom number 2, 4, 8 or 16 (found \"{typed}\").");
        }

        bool plain = top == 4 && bottom == 4;
        return Rewrite(document, text, parts => parts with
        {
            MeterTop = plain ? null : top.ToString(CultureInfo.InvariantCulture),
            MeterBottom = plain ? null : bottom.ToString(CultureInfo.InvariantCulture),
        });
    }

    private static (string? Text, string? Error) Rewrite(AmpleDocument document, string text, Func<CompositionLine.Parts, CompositionLine.Parts> change)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(text);
        if (document.Project is not { } project) return (null, "The song has no composition line to write it in.");
        string[] lines = text.Split('\n');
        if (project.Line < 0 || project.Line >= lines.Length) return (null, "The composition line was not found.");
        string line = lines[project.Line];
        bool cr = line.EndsWith('\r');
        string body = cr ? line[..^1] : line;
        string indent = body[..(body.Length - body.TrimStart().Length)];
        if (CompositionLine.Read(body.Trim()) is not { } parts) return (null, "The composition line could not be read; fix it in the source first.");
        string next = indent + CompositionLine.Format(change(parts)) + (cr ? "\r" : string.Empty);
        if (next == line) return (text, null);
        lines[project.Line] = next;
        return (string.Join('\n', lines), null);
    }
}
