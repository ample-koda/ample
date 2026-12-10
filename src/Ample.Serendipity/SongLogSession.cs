using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The rules of the song log's session switches and its "CLI output" (Z10, as the web's song log and source view): the two options a person can set for this
/// session, the choices each offers ("" is "as the song"), and what <c>ample check</c> would print for the song.
/// </summary>
public static class SongLogSession
{
    /// <summary>The option that switches the assert statements on or off.</summary>
    public const string Assertions = "diagnostics.assertions";

    /// <summary>The option that sets which log, debug and trace events are kept.</summary>
    public const string Level = "logging.level";

    /// <summary>The choices of the assertions switch: value and label ("" keeps what the song says).</summary>
    public static IReadOnlyList<(string Value, string Label)> AssertionChoices { get; } = [("", "as the song"), ("on", "on"), ("off", "off")];

    /// <summary>The choices of the log level: value and label.</summary>
    public static IReadOnlyList<(string Value, string Label)> LevelChoices { get; } =
        [("", "as the song"), ("off", "off"), ("warning", "warning"), ("info", "info"), ("debug", "debug"), ("trace", "trace")];

    /// <summary>
    /// The session values after one choice: "" takes the option away (the song decides again), any other value is checked by the language's own rule first.
    /// Gives the new values (a new dictionary: the one in use is never changed under a running check) or the reason it was refused.
    /// </summary>
    /// <param name="current">The values now.</param>
    /// <param name="key">The option.</param>
    /// <param name="value">The chosen value.</param>
    public static (IReadOnlyDictionary<string, string>? Values, string? Error) With(IReadOnlyDictionary<string, string> current, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(key);
        if (key is not (Assertions or Level) || !ObservationConfig.IsOption(key)) return (null, $"{key} is not a switch of the song log.");
        Dictionary<string, string> next = new(current, StringComparer.Ordinal);
        if (string.IsNullOrEmpty(value))
        {
            next.Remove(key);
            return (next, null);
        }

        if (ObservationConfig.Validate(key, value) is { } problem) return (null, problem);
        next[key] = value;
        return (next, null);
    }

    /// <summary>The sentence the status line says after a choice.</summary>
    /// <param name="key">The option.</param>
    /// <param name="value">The value ("" for as the song).</param>
    public static string Said(string key, string value)
    {
        string what = key == Assertions ? "Assertions" : "Log level";
        string how = string.IsNullOrEmpty(value) ? "as the song says" : value;
        return $"{what}: {how}, for this session only (the song is not changed). Build again to see the events.";
    }

    /// <summary>
    /// What <c>ample check</c> prints for the song (the web's "CLI output"): one line per problem, <c>file:line:column: severity code message</c> with the first line
    /// of the message, or <c>file: no problems</c>.
    /// </summary>
    /// <param name="file">The song's path inside the project.</param>
    /// <param name="problems">The problems of the song.</param>
    public static string CliText(string file, IReadOnlyList<Diagnostic> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        if (problems.Count == 0) return $"{file}: no problems";
        return string.Join("\n", problems.Select(d =>
            string.Create(CultureInfo.InvariantCulture, $"{file}:{d.Line}:{d.Col}: {Word(d.Severity)} {d.Code} {d.Message.Split('\n')[0]}")));
    }

    private static string Word(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "info",
    };
}
