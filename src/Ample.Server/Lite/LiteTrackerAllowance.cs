using Ample.Tracker;

namespace Ample.Server.Lite;

/// <summary>
/// What all tracker modules and tracker texts of one Remix project may cost together (security finding 168). Each one is read with what the ones before it left, so a project of many
/// files that each fit costs no more than one. Made for one check or one build and used by one thread at a time.
/// </summary>
/// <param name="whole">The limits of the whole project.</param>
public sealed class LiteTrackerAllowance(TrackerLimits whole)
{
    private long fileBytes = whole.MaxFileBytes;
    private long sampleBytes = whole.MaxSampleBytes;
    private long cells = whole.MaxCells;
    private bool used;

    /// <summary>Gets what is left, as the limits of the next read.</summary>
    internal TrackerLimits Left => whole with { MaxFileBytes = Math.Max(0, fileBytes), MaxSampleBytes = Math.Max(0, sampleBytes), MaxCells = Math.Max(0, cells) };

    /// <summary>The allowance of one project: the limits of the server for one module.</summary>
    /// <returns>A new allowance.</returns>
    public static LiteTrackerAllowance ForProject() => new(TrackerLimits.Server);

    /// <summary>Counts what was read, or refuses the project when the read met the end of the allowance after an earlier file had used some of it.</summary>
    /// <param name="shown">The file or block, for the message.</param>
    /// <param name="length">The bytes of the file or the characters of the text.</param>
    /// <param name="given">The limits it was read with (<see cref="Left"/> before the read).</param>
    /// <param name="module">The module, or null when it could not be read.</param>
    /// <param name="issues">What the read said.</param>
    /// <exception cref="LiteRejectedException">The modules together are too much (AMPL906).</exception>
    internal void Spend(string shown, long length, TrackerLimits given, TrackerModule? module, IReadOnlyList<TrackerIssue> issues)
    {
        if (used && issues.Any(i => Met(i, given)))
        {
            string most = $"{whole.MaxSampleBytes >> 20} MB of samples and {whole.MaxCells} pattern cells";
            throw new LiteRejectedException("AMPL906", 413, $"\"{shown}\" is too much with the other tracker files of the project: Remix reads at most {most} for all of them together.");
        }

        used = true;
        fileBytes -= length;
        if (module is null) return;
        foreach (TrackerPattern pattern in module.Patterns) cells -= pattern.Cells.Length;
        foreach (TrackerSample sample in module.Samples) sampleBytes -= sample.Data.Length * 2L;
    }

    // the codes also stand for limits that no other file has a part in; those sentences name another number
    private static bool Met(TrackerIssue issue, TrackerLimits given) => issue.Code is "AMP7030" or "AMP7047" or "AMP7052"
        && (Names(issue.Message, given.MaxFileBytes) || Names(issue.Message, given.MaxSampleBytes) || Names(issue.Message, given.MaxCells));

    private static bool Names(string message, long most)
    {
        string number = "at most " + most.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int at = message.IndexOf(number, StringComparison.Ordinal);
        return at >= 0 && (at + number.Length == message.Length || !char.IsAsciiDigit(message[at + number.Length]));
    }
}
