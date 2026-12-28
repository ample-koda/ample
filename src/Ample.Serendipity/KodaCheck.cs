using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What AMPLE's own check says about a proposal: never what the model says about it (plan/koda, K7). Pure.</summary>
/// <param name="Text">The sentence for the person.</param>
/// <param name="Good">Whether the proposal brings no new error.</param>
public sealed record KodaCheck(string Text, bool Good)
{
    private const int Most = 3;

    /// <summary>Checks the songs and components of a proposal against the same files as they are now.</summary>
    /// <param name="changes">The proposal.</param>
    /// <param name="now">The text of a file as the person has it, or null when there is none.</param>
    /// <param name="check">The messages of AMPLE for a text of a file, or null for a file it does not check.</param>
    /// <returns>The result, or null when there is nothing AMPLE can check.</returns>
    public static KodaCheck? Of(
        IReadOnlyList<AssistantChange> changes, Func<string, string?> now, Func<string, string, IReadOnlyList<Diagnostic>?> check)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(check);
        List<string> found = [];
        int files = 0, errors = 0, warnings = 0;
        foreach (AssistantChange change in changes)
        {
            if (change.Text is not { } text || check(change.Path, text) is not { } after) continue;
            files++;
            Dictionary<(string, string), int> had = [];
            foreach (Diagnostic d in (now(change.Path) is { } old ? check(change.Path, old) : null) ?? [])
            {
                had[(d.Code, d.Message)] = had.GetValueOrDefault((d.Code, d.Message)) + 1;
            }

            foreach (Diagnostic d in after.OrderBy(d => d.Severity).ThenBy(d => d.Line))
            {
                if (had.TryGetValue((d.Code, d.Message), out int left) && left > 0)   // it was there already, maybe on another line
                {
                    had[(d.Code, d.Message)] = left - 1;
                    continue;
                }

                if (d.Severity == Severity.Error) errors++;
                else if (d.Severity == Severity.Warning) warnings++;
                else continue;
                found.Add($"{change.Path} line {d.Line}: {d.Message}");
            }
        }

        if (files == 0) return null;
        // a file that the song needs may be in the same proposal and is not in the project yet
        string alone = changes.Count > 1 ? " Each file was checked without the other files of this draft." : string.Empty;
        if (found.Count == 0) return new KodaCheck("AMPLE checked it: no new errors or warnings." + alone, true);
        string rest = found.Count > Most ? $"\n…and {found.Count - Most} more." : string.Empty;
        return new KodaCheck($"AMPLE checked it: {errors} new error(s), {warnings} new warning(s).{alone}\n{string.Join('\n', found.Take(Most))}{rest}", errors == 0);
    }
}
