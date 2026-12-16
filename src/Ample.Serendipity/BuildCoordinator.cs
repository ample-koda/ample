namespace Ample.Serendipity;

/// <summary>The source of a build request; separate kinds never cancel one another implicitly.</summary>
internal enum BuildKind { Manual, Live, Debug }

/// <summary>A build's owner and cancellation lifetime. It is disposed only after its build has returned.</summary>
internal sealed class BuildTicket(BuildKind kind, object owner, long sequence) : IDisposable
{
    private readonly CancellationTokenSource cancellation = new();

    public BuildKind Kind { get; } = kind;
    public object Owner { get; } = owner;
    public long Sequence { get; } = sequence;
    public CancellationToken Token => cancellation.Token;
    public void Cancel() => cancellation.Cancel();
    public void Dispose() => cancellation.Dispose();
}

/// <summary>Coordinates dispatcher-owned build requests and rejects obsolete playback results.</summary>
internal sealed class BuildCoordinator
{
    private BuildTicket? manual;
    private BuildTicket? live;
    private long sequence;

    public bool ManualBusy => manual is not null;

    /// <summary>True while a Debug build holds the manual slot: no other build may cancel it (Z122).</summary>
    public bool DebugBusy => manual?.Kind == BuildKind.Debug;

    /// <summary>Starts the latest request of a kind; a live request waits for an active manual build.</summary>
    public BuildTicket? Start(BuildKind kind, object owner)
    {
        if (kind == BuildKind.Live && manual is not null) return null;
        if (kind == BuildKind.Manual && DebugBusy) return null;   // a Debug build ends only by Stop, never by another build
        if (kind == BuildKind.Debug && DebugBusy) return null;
        BuildTicket? previous = kind == BuildKind.Live ? live : manual;
        previous?.Cancel();
        BuildTicket next = new(kind, owner, ++sequence);
        if (kind == BuildKind.Live) live = next;
        else manual = next;
        return next;
    }

    /// <summary>True only for the latest uncancelled request whose result may own playback.</summary>
    public bool Owns(BuildTicket ticket) =>
        ticket.Sequence == sequence && ReferenceEquals(ticket.Kind == BuildKind.Live ? live : manual, ticket)
        && !ticket.Token.IsCancellationRequested;

    /// <summary>Cancels only requests belonging to a closing document.</summary>
    public void CancelFor(object owner)
    {
        if (ReferenceEquals(manual?.Owner, owner)) manual.Cancel();
        if (ReferenceEquals(live?.Owner, owner)) live.Cancel();
    }

    /// <summary>Cancels every request on explicit Stop, project switch or window close.</summary>
    public void CancelAll()
    {
        manual?.Cancel();
        live?.Cancel();
    }

    /// <summary>Releases a completed request without clearing a newer request of the same kind.</summary>
    public void Finish(BuildTicket ticket)
    {
        if (ReferenceEquals(manual, ticket)) manual = null;
        if (ReferenceEquals(live, ticket)) live = null;
        ticket.Dispose();
    }
}
