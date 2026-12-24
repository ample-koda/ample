namespace Ample.Tracker.Formats;

/// <summary>One kind of thing that is lost, while it is being counted.</summary>
internal sealed class LossEntry
{
    /// <summary>Makes it.</summary>
    internal LossEntry(string what, TrackerPlace first, bool sound)
    {
        What = what;
        First = first;
        Sound = sound;
    }

    /// <summary>What it is, for a person.</summary>
    internal string What { get; }

    /// <summary>Where it is first.</summary>
    internal TrackerPlace First { get; }

    /// <summary>Whether it can be heard.</summary>
    internal bool Sound { get; }

    /// <summary>How often.</summary>
    internal int Count { get; set; }
}

/// <summary>What another format does not keep, one entry for each kind of thing, in the order in which it was found.</summary>
internal sealed class LossList
{
    private readonly List<LossEntry> entries = [];
    private readonly List<TrackerIssue> refusals = [];

    /// <summary>What does not fit at all.</summary>
    internal IReadOnlyList<TrackerIssue> Refusals => refusals;

    /// <summary>Counts something that is lost.</summary>
    internal void Add(string what, TrackerPlace place, bool sound)
    {
        foreach (LossEntry e in entries)
        {
            if (e.What != what) continue;
            e.Count++;
            return;
        }

        entries.Add(new LossEntry(what, place, sound) { Count = 1 });
    }

    /// <summary>Counts something of the whole song.</summary>
    internal void Song(string what, bool sound) => Add(what, TrackerPlace.None, sound);

    /// <summary>Something that a file of the format cannot have, so that there is no file.</summary>
    internal void Refuse(string what, TrackerPlace place)
    {
        if (refusals.Count < 100) refusals.Add(new TrackerIssue("AMP7071", TrackerSeverity.Error, what, place));
    }

    /// <summary>The losses.</summary>
    internal List<TrackerLoss> Losses()
    {
        List<TrackerLoss> all = [];
        foreach (LossEntry e in entries) all.Add(new TrackerLoss("AMP7070", e.What, e.Count, e.First, e.Sound));
        return all;
    }

    /// <summary>The losses as issues, for the edit that changes the format.</summary>
    internal List<TrackerIssue> Issues()
    {
        List<TrackerIssue> all = [];
        foreach (LossEntry e in entries)
        {
            string times = e.Count == 1 ? "" : $" ({e.Count} times)";
            all.Add(new TrackerIssue("AMP7070", e.Sound ? TrackerSeverity.Warning : TrackerSeverity.Info, $"{e.What}{times}", e.First));
        }

        return all;
    }
}
