namespace Ample.Serendipity;

/// <summary>What a backend keeps of a task for the list of conversations: its times, what it proposes and how it ended. The same for Codex and Claude.</summary>
internal sealed class AssistantPast
{
    /// <summary>Gets or sets when it began.</summary>
    public DateTime Created { get; set; } = DateTime.UtcNow;

    /// <summary>Gets or sets when the person or the assistant last said something.</summary>
    public DateTime Updated { get; set; } = DateTime.UtcNow;

    /// <summary>Gets or sets how many files it proposed when that was last counted.</summary>
    public int Proposed { get; set; }

    /// <summary>Gets what the person said it goes on with and looked at.</summary>
    public AssistantSaid? Said { get; init; }

    /// <summary>Gets how it really ended, when the status of the task does not say it (a question that is let go of after its answer).</summary>
    public string Outcome { get; private set; } = string.Empty;

    /// <summary>A line was added.</summary>
    /// <param name="line">The line.</param>
    public void Heard(AssistantLine line)
    {
        if (line.Kind is "user" or "assistant") Updated = line.At;
    }

    /// <summary>The task ends: throwing away nothing is the end of an answered question, and a failure stays a failure.</summary>
    /// <param name="was">The status until now.</param>
    /// <param name="now">The status it gets.</param>
    public void Ends(string was, string now)
    {
        if (Outcome.Length > 0 || now == "accepted") return;
        Outcome = was switch
        {
            "accepted" or "failed" or "cancelled" => was,
            "ready" or "interrupted" => Proposed == 0 ? "answered" : string.Empty,
            "rejected" => string.Empty,
            _ => "cancelled",
        };
    }

    /// <summary>The task as the list keeps it.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="title">What was asked first.</param>
    /// <param name="status">Its status.</param>
    /// <param name="lines">Its lines.</param>
    public AssistantRecord Record(string id, string title, string status, IReadOnlyList<AssistantLine> lines) => new()
    {
        Id = id,
        Title = AssistantJournal.OneLine(title),
        State = Outcome.Length > 0 ? Outcome : status,
        Proposed = status is "ready" or "interrupted" ? Proposed : 0,
        Created = Created,
        Updated = Updated,
        From = Said?.From ?? string.Empty,
        Looked = Said?.Looked ?? [],
        Lines = lines,
    };
}
