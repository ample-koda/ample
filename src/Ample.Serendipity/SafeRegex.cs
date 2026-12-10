using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>
/// Runs a regular expression over text that comes from outside (a song, a project file, an answer of the assistant, a help text) and treats a match timeout
/// as "nothing found": the text is left as it is and the caller carries on. A timeout never grants anything (no match), never reaches the window as an exception.
/// </summary>
internal static class SafeRegex
{
    /// <summary>Whether the expression matches; false when it takes too long.</summary>
    internal static bool IsMatch(Regex regex, string input)
    {
        try { return regex.IsMatch(input); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    /// <summary>The first match; an empty match (<see cref="Match.Empty"/>, not a success) when there is none or it takes too long.</summary>
    internal static Match Match(Regex regex, string input)
    {
        try { return regex.Match(input); }
        catch (RegexMatchTimeoutException) { return System.Text.RegularExpressions.Match.Empty; }
    }

    /// <summary>All matches; the ones found before a timeout are kept, the rest is dropped.</summary>
    internal static List<Match> Matches(Regex regex, string input)
    {
        List<Match> found = [];
        try
        {
            for (Match m = regex.Match(input); m.Success; m = m.NextMatch()) found.Add(m);
        }
        catch (RegexMatchTimeoutException)
        {
            // the matches found so far stay; the text after the slow spot is not read
        }

        return found;
    }

    /// <summary>The text with every match replaced; the text unchanged when it takes too long.</summary>
    internal static string Replace(Regex regex, string input, string replacement)
    {
        try { return regex.Replace(input, replacement); }
        catch (RegexMatchTimeoutException) { return input; }
    }

    /// <summary>The text split at the matches; the whole text as one piece when it takes too long.</summary>
    internal static string[] Split(Regex regex, string input)
    {
        try { return regex.Split(input); }
        catch (RegexMatchTimeoutException) { return [input]; }
    }
}
