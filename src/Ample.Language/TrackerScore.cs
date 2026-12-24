using Ample.Tracker;

namespace Ample.Language;

/// <summary>How a tracker block plays its module, for the help of an editor.</summary>
/// <param name="Options">What the block gives the player.</param>
/// <param name="FirstTempo">The tempo of the first row as the block plays it, in beats per minute.</param>
public sealed record TrackerPlay(TrackerPlayOptions Options, string FirstTempo);

/// <summary>The music of a tracker block as an editor needs it: the module, and for a text where everything stands in it.</summary>
/// <param name="Module">The module. Of a text with errors: what could be read.</param>
/// <param name="Text">The text as it is written, or null for a module file.</param>
/// <param name="Map">Where everything stands in <paramref name="Text"/>, or null for a module file.</param>
/// <param name="File">The file in the project, or null for music that is kept in the song.</param>
public sealed record TrackerScore(TrackerModule Module, string? Text, TrackerTextMap? Map, string? File)
{
    /// <summary>Gets what works out how the block plays, or null when that is not known here. It takes the blocks as they are written.</summary>
    public Func<TrackerPlay?>? Play { get; init; }

    /// <summary>Gets the names of the channels.</summary>
    public IReadOnlyList<string> Channels => [.. Module.Channels.Select(c => c.Name)];

    /// <summary>Gets the names of the instruments, or of the samples of a module without instruments.</summary>
    public IReadOnlyList<string> Instruments => Module.ByInstruments ? [.. Module.Instruments.Select(i => i.Name)] : [.. Module.Samples.Select(s => s.Name)];

    /// <summary>
    /// Reads a text for its names and places. The sounds are not looked at, and a fill line stays what it is: its notes have no place in the text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="file">The file it comes from, or null.</param>
    /// <returns>The music.</returns>
    public static TrackerScore OfText(string text, string? file)
    {
        ArgumentNullException.ThrowIfNull(text);
        TrackerParse parse = TrackerText.Parse(text, _ => TrackerLanguage.Silent, TrackerLimits.Default, CancellationToken.None);
        return new TrackerScore(parse.Module ?? new TrackerModule(), text, parse.Map, file);
    }

    /// <summary>The name of a statement (<c>channel 3 "Lead"</c>) with its quotes, in the text, or null when it has none.</summary>
    /// <param name="text">The text.</param>
    /// <param name="statement">The span of the statement.</param>
    /// <returns>The span of the name.</returns>
    internal static TextSpan? NameIn(string text, TextSpan? statement)
    {
        if (statement is not { } span) return null;
        int end = text.IndexOf('\n', span.Start);
        if (end < 0 || end > span.Start + span.Length) end = span.Start + span.Length;
        int at = span.Start;
        while (at < end && text[at] is not (' ' or '\t')) at++;
        while (at < end && text[at] is ' ' or '\t') at++;
        while (at < end && char.IsAsciiDigit(text[at])) at++;
        while (at < end && text[at] is ' ' or '\t') at++;
        if (at >= end || text[at] != '"') return null;
        int close = at + 1;
        while (close < end && text[close] != '"') close += text[close] == '\\' ? 2 : 1;
        return close < end ? new TextSpan(at, close + 1 - at) : null;
    }
}
