namespace Ample.Serendipity;

/// <summary>Tracks which dispatcher-owned asynchronous request may publish its result.</summary>
internal sealed class VersionGate
{
    private long version;

    /// <summary>Invalidates older requests and returns the current request's ticket.</summary>
    public long Next() => ++version;

    /// <summary>Returns whether the request still owns the result.</summary>
    public bool Owns(long ticket) => version == ticket;
}
