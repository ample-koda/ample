namespace Ample.Tracker;

/// <summary>Collects what is wrong, at most so many; the last one says that there is more.</summary>
internal sealed class IssueList
{
    private readonly int most;
    private readonly List<TrackerIssue> items = [];
    private int errors;

    /// <summary>A list of at most so many issues.</summary>
    internal IssueList(int most)
    {
        this.most = Math.Max(2, most);
    }

    /// <summary>What was found, in order.</summary>
    internal List<TrackerIssue> Items => items;

    /// <summary>How many of them are errors, those that were not kept as well.</summary>
    internal int Errors => errors;

    /// <summary>An issue that is made already.</summary>
    internal void Put(TrackerIssue issue)
    {
        if (issue.Severity == TrackerSeverity.Error) errors++;
        if (items.Count < most - 1) items.Add(issue);
        else if (items.Count == most - 1) items.Add(new TrackerIssue(issue.Code, issue.Severity, $"{issue.Message} (and more: the list ends here)", issue.Place, issue.Fix));
    }

    /// <summary>Something that stops the work.</summary>
    internal void Error(string code, string message, TrackerPlace place, string? fix = null) =>
        Put(new TrackerIssue(code, TrackerSeverity.Error, message, place, fix));

    /// <summary>Something that is different from what the maker meant.</summary>
    internal void Warn(string code, string message, TrackerPlace place, string? fix = null) =>
        Put(new TrackerIssue(code, TrackerSeverity.Warning, message, place, fix));

    /// <summary>Something good to know.</summary>
    internal void Note(string code, string message, TrackerPlace place, string? fix = null) =>
        Put(new TrackerIssue(code, TrackerSeverity.Info, message, place, fix));
}
