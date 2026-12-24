
namespace Ample.Tracker.Text;

/// <summary>What a text gave: the module as far as it could be read, also when there are errors.</summary>
internal sealed class TextReading
{
    /// <summary>Makes it.</summary>
    internal TextReading(TrackerModule module, TrackerTextMap map, IssueList issues)
    {
        Module = module;
        Map = map;
        Issues = issues;
    }

    /// <summary>The module.</summary>
    internal TrackerModule Module { get; }

    /// <summary>Where everything stands.</summary>
    internal TrackerTextMap Map { get; }

    /// <summary>What is wrong.</summary>
    internal IssueList Issues { get; }
}

/// <summary>Reads a whole text: cuts it into statements, reads those that are new, and makes a module of them.</summary>
internal static class TextParser
{
    /// <summary>Reads a text; with an earlier reading only what changed is read again.</summary>
    internal static TextReading Read(string text, TrackerTextMap? before, TrackerSampleSource samples, TrackerLimits limits, CancellationToken token)
    {
        IssueList issues = new IssueList(limits.MaxIssues);
        if (text.Length > limits.MaxFileBytes)
        {
            issues.Error("AMP7030", $"The text has {text.Length} characters; AMPLE reads at most {limits.MaxFileBytes}.", new TrackerPlace(1, 1));
            return new TextReading(new TrackerModule(), new TrackerTextMap(text, [], TrackerFormat.Mptm), issues);
        }

        List<TextSection> sections = TextSplit.Cut(text, before);
        TrackerFormat format = FormatOf(sections);
        foreach (TextSection s in sections)
        {
            if (s.Result is not null && (s.Keyword != "pattern" || s.ReadAs == (int)format)) continue;
            token.ThrowIfCancellationRequested();
            s.Result = SectionParser.Read(s, format);
            s.ReadAs = (int)format;
        }

        TrackerTextMap map = new TrackerTextMap(text, sections, format);
        TextAssembler made = new TextAssembler(sections, format, samples, limits, issues);
        TrackerModule module = made.Make(token);
        return new TextReading(module, map, issues);
    }

    /// <summary>The format that the statements of a text name; that of the profile without one, and MPTM without both.</summary>
    internal static TrackerFormat FormatOf(List<TextSection> sections)
    {
        TrackerFormat? byProfile = null;
        foreach (TextSection s in sections)
        {
            if (s.Keyword != "format" && s.Keyword != "profile") continue;
            s.Result ??= SectionParser.Read(s, TrackerFormat.Mptm);
            if (s.Result.Number < 0) continue;
            if (s.Keyword == "format") return (TrackerFormat)s.Result.Number;
            if (s.Keyword == "profile" && byProfile is null) byProfile = Profiles.FormatOf(Profiles.Names[s.Result.Number]);
        }

        return byProfile ?? TrackerFormat.Mptm;
    }
}
