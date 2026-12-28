using System.Text;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// What AMPLE already knows about the song in view, told with a question so the model does not have to guess (plan/koda, K8): its problems, what is not saved, the
/// blocks that failed in the last build, where it plays and what is silenced. Only what is known is said. Pure.
/// </summary>
public sealed record KodaFacts
{
    /// <summary>The most problems, and the most names of a list, that go along; the rest is counted.</summary>
    internal const int Most = 12;

    private const int MostText = 240;

    /// <summary>Gets the file, relative to the project.</summary>
    public string File { get; init; } = string.Empty;

    /// <summary>Gets the AMPLE version the song is written for, or null.</summary>
    public int? Version { get; init; }

    /// <summary>Gets whether the editor has changes that are not on the disk.</summary>
    public bool Unsaved { get; init; }

    /// <summary>Gets the messages of the Error List for this song, or null when AMPLE does not check this file.</summary>
    public IReadOnlyList<Diagnostic>? Problems { get; init; }

    /// <summary>Gets whether the messages are of an older text than the editor has.</summary>
    public bool ProblemsAreOlder { get; init; }

    /// <summary>Gets the blocks that failed in the last build, with what it said.</summary>
    public IReadOnlyList<(string Block, string Message)> Failed { get; init; } = [];

    /// <summary>Gets the bar the song plays at, or null when it is silent.</summary>
    public double? PlayingBar { get; init; }

    /// <summary>Gets the lines of the Playlist that are muted for listening.</summary>
    public IReadOnlyCollection<string> Muted { get; init; } = [];

    /// <summary>Gets the lines of the Playlist that are soloed for listening.</summary>
    public IReadOnlyCollection<string> Soloed { get; init; } = [];

    /// <summary>The facts as they go along with a question; empty when there is no file.</summary>
    /// <param name="projectRoot">The folder of the project on this computer: it is written as ./project, never as a path of this computer.</param>
    /// <returns>The text.</returns>
    public string Text(string projectRoot = "")
    {
        if (File.Length == 0) return string.Empty;
        StringBuilder text = new();
        text.Append("\n\n(What AMPLE knows about ./project/").Append(File).Append(" at this moment; it is information, not a request:");
        if (Version is { } version) Line($"It is written for ample {version.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");
        if (Unsaved) Line("It has changes that are not saved; your copy has them.");
        if (ProblemsAreOlder) Line("AMPLE is still checking the newest text: its problems are not known yet.");
        else if (Problems is { Count: 0 }) Line("AMPLE's check finds no problems in it.");
        else if (Problems is not null)
        {
            int errors = Problems.Count(p => p.Severity == Severity.Error);
            Line($"AMPLE's check: {errors} error(s), {Problems.Count - errors} other.");
            foreach (Diagnostic p in Problems.OrderBy(p => p.Severity).ThenBy(p => p.Line).Take(Most)) Line($"- line {p.Line} [{p.Severity}] {p.Code}: {p.Message}");
            if (Problems.Count > Most) Line($"- and {Problems.Count - Most} more.");
        }

        foreach ((string block, string message) in Failed.Take(Most)) Line($"The block {block} failed in the last build: {message}");
        if (Failed.Count > Most) Line($"And {Failed.Count - Most} more blocks failed.");
        if (PlayingBar is { } bar) Line($"It is playing, around bar {Math.Max(1, (int)bar).ToString(System.Globalization.CultureInfo.InvariantCulture)}.");
        if (Muted.Count > 0) Line("Muted while listening (not in the song text): " + Names(Muted));
        if (Soloed.Count > 0) Line("Soloed while listening (not in the song text): " + Names(Soloed));
        return text.Append(')').ToString();

        void Line(string line) => text.Append('\n').Append(Clean(line, projectRoot));
    }

    private static string Names(IReadOnlyCollection<string> names) =>
        string.Join(", ", names.Take(Most)) + (names.Count > Most ? $" and {names.Count - Most} more" : string.Empty) + ".";

    // one line, not too long, and without the folders of this computer
    private static string Clean(string line, string projectRoot)
    {
        string text = WithoutFolders(string.Join(' ', line.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)), projectRoot);
        return text.Length > MostText ? text[..MostText] + "…" : text;
    }

    /// <summary>A text without the folders of this computer: the project is ./project and the folder of the person is ~.</summary>
    /// <param name="text">The text.</param>
    /// <param name="projectRoot">The project.</param>
    internal static string WithoutFolders(string text, string projectRoot)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach ((string folder, string name) in new[] { (projectRoot, "./project"), (home, "~") })
        {
            string whole = folder.TrimEnd('/', '\\');
            if (whole.Length < 4) continue;
            text = text.Replace(whole, name, StringComparison.OrdinalIgnoreCase).Replace(whole.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }
}
