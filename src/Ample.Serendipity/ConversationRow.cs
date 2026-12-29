namespace Ample.Serendipity;

/// <summary>How a row of the list of conversations is painted.</summary>
internal enum ConversationTone
{
    /// <summary>It rests or it ended.</summary>
    Quiet,

    /// <summary>It works now.</summary>
    Works,

    /// <summary>It waits for the person.</summary>
    Asks,

    /// <summary>It has a proposal.</summary>
    Proposes,

    /// <summary>It failed.</summary>
    Failed,
}

/// <summary>One conversation as the list shows it (pure, tested as a table).</summary>
/// <param name="Id">The task id.</param>
/// <param name="Title">Its title.</param>
/// <param name="Koda">Whether Koda had it.</param>
/// <param name="Provider">"codex" or "claude".</param>
/// <param name="Status">Its status now.</param>
/// <param name="Proposed">How many files wait for a decision.</param>
/// <param name="Held">Whether the assistant that is in use holds it, so it can go on.</param>
/// <param name="Mine">Whether it is of the assistant that is in use.</param>
/// <param name="When">Its time in words.</param>
/// <param name="Exact">Its date and time.</param>
internal sealed record ConversationRow(string Id, string Title, bool Koda, string Provider, string Status, int Proposed, bool Held, bool Mine, string When, string Exact)
{
    /// <summary>Gets whether it works or waits for an answer.</summary>
    public bool Works => Status is "queued" or "preparing" or "running" or "waiting-approval" or "validating";

    /// <summary>Gets whether the panel can go on with it as it is.</summary>
    public bool CanResume => !Koda && Held && Status == "interrupted";

    /// <summary>Gets whether a proposal waits for the person.</summary>
    public bool Undecided => Proposed > 0 && Status is "ready" or "interrupted";

    /// <summary>Gets the state in words.</summary>
    public string Word
    {
        get
        {
            string files = $"{Proposed} {(Proposed == 1 ? "file" : "files")} proposed";
            return Status switch
            {
                "waiting-approval" => "waits for your answer",
                "ready" => Undecided ? files : "answered",
                "interrupted" => Undecided ? "paused · " + files : "paused",
                "accepted" or "rejected" or "failed" or "answered" => Status,
                "cancelled" => "stopped",
                _ => "working",
            };
        }
    }

    /// <summary>Gets the second line of the row.</summary>
    public string Detail => string.Join(" · ", new[] { Word, Koda ? "Koda" : null, Mine ? null : NameOf(Provider), When }.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>Gets how it is painted.</summary>
    public ConversationTone Tone => Status == "waiting-approval" ? ConversationTone.Asks : Works ? ConversationTone.Works
        : Undecided ? ConversationTone.Proposes : Status == "failed" ? ConversationTone.Failed : ConversationTone.Quiet;

    /// <summary>The name of an assistant.</summary>
    /// <param name="provider">"codex" or "claude".</param>
    public static string NameOf(string provider) => provider == "claude" ? "Claude" : "Codex";

    /// <summary>The row of a conversation.</summary>
    /// <param name="record">What was kept of it.</param>
    /// <param name="standing">How the conversations stand that are held now, of the panel and of Koda.</param>
    /// <param name="inUse">The assistant that is in use.</param>
    /// <param name="now">The time now, on the clock of the person.</param>
    public static ConversationRow Of(AssistantRecord record, IReadOnlyList<AssistantStanding> standing, string inUse, DateTime now)
    {
        bool mine = record.Provider == inUse;
        AssistantStanding? live = mine ? standing.FirstOrDefault(s => s.Id == record.Id) : null;
        string status = record.State;
        int proposed = record.Proposed;
        bool goes = live is { Status: "queued" or "preparing" or "running" or "waiting-approval" or "validating" or "ready" or "interrupted" };
        if (goes)
        {
            status = live!.Status;
            if (status == "ready") proposed = live.Proposed;
        }
        else if (status is "queued" or "preparing" or "running" or "waiting-approval" or "validating")
        {
            (status, proposed) = ("cancelled", 0);   // the Studio ended while it worked
        }
        else if (mine && status is "ready" or "interrupted")
        {
            (status, proposed) = ("answered", 0);   // its copy is not kept any more
        }

        DateTime at = record.Updated.ToLocalTime();
        return new ConversationRow(
            record.Id, record.Title, record.Koda, record.Provider, status, proposed, goes, mine, AssistantContinue.When(at, now),
            at.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The rows in their order: what works or waits first, then the newest.</summary>
    /// <param name="records">What was kept.</param>
    /// <param name="standing">How the conversations stand that are held now.</param>
    /// <param name="inUse">The assistant that is in use.</param>
    /// <param name="now">The time now, on the clock of the person.</param>
    public static IReadOnlyList<ConversationRow> All(IReadOnlyList<AssistantRecord> records, IReadOnlyList<AssistantStanding> standing, string inUse, DateTime now) =>
        [.. records.OrderByDescending(r => r.Updated).Select(r => Of(r, standing, inUse, now)).OrderByDescending(r => r.Works)];
}

/// <summary>What the list of conversations needs of the window: the journal of the project, and Koda, which keeps its own conversations.</summary>
public sealed class AssistantConversationHost
{
    /// <summary>Gets the conversations of the project.</summary>
    public required AssistantJournal Journal { get; init; }

    /// <summary>Gets how the conversations of Koda stand.</summary>
    public Func<IReadOnlyList<AssistantStanding>> Koda { get; init; } = () => [];

    /// <summary>Gets the way back to a draft of Koda: Koda offers it again. The answer is why not, or null.</summary>
    public Func<string, Task<string?>>? ShowInKoda { get; init; }

    /// <summary>Gets what ends a conversation of Koda and throws its draft away.</summary>
    public Func<string, Task>? DropInKoda { get; init; }

    /// <summary>Gets what lets Koda go on with a conversation. The answer is why not, or null.</summary>
    public Func<AssistantRecord, string?>? ContinueInKoda { get; init; }

    /// <summary>Gets what removes a conversation of an assistant that is not in use. The answer is what went wrong, or null.</summary>
    public Func<AssistantRecord, string?>? Forget { get; init; }
}
