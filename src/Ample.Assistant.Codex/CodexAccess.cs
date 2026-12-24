namespace Ample.Assistant.Codex;

/// <summary>
/// What a Codex process of a conversation was started with: whose Codex it is and what it may do. A process keeps what it was started with, so both hosts compare this with what
/// is allowed now before every turn (<see cref="Tightened"/>) and while a turn runs (<see cref="MustStop"/>). A conversation never gets more than it was started with.
/// </summary>
/// <param name="CodexHome">The Codex home (the identity), or null for the one of the user. It stays the same for the whole conversation: its thread is kept there.</param>
/// <param name="OwnTools">Whether the tools of that Codex stay on.</param>
/// <param name="Inherit">Whether the AGENTS.md files and the memories of Codex count.</param>
/// <param name="Sandbox">The sandbox of its threads (<c>read-only</c>, <c>workspace-write</c>, <c>danger-full-access</c>).</param>
/// <param name="Approval">When Codex asks (<c>untrusted</c>, <c>on-request</c>, <c>never</c>).</param>
public sealed record CodexAccess(string? CodexHome, bool OwnTools, bool Inherit, string Sandbox, string Approval)
{
    private const string FullAccess = "danger-full-access";
    private static readonly string[] Sandboxes = ["read-only", "workspace-write", FullAccess];
    private static readonly string[] Approvals = ["untrusted", "on-request", "never"];

    /// <summary>The name of the account for <see cref="CodexGate"/>.</summary>
    public string Key => CodexGate.KeyOf(CodexHome);

    /// <summary>Whether this process has something that is not allowed any more: it has to be replaced by a stricter one before its next turn.</summary>
    /// <param name="now">What is allowed now.</param>
    /// <returns>Whether something was taken away; more being allowed is not a reason.</returns>
    public bool Tightened(CodexAccess now) => Narrowed(now) != this;

    /// <summary>
    /// Whether a turn that runs has to be stopped: the tools of the person's own Codex, or access to the whole computer, were taken away. A process cannot give those up
    /// while it runs. Anything else that was taken away counts from the next turn on.
    /// </summary>
    /// <param name="now">What is allowed now.</param>
    /// <returns>Whether the turn may not go on.</returns>
    public bool MustStop(CodexAccess now) => (OwnTools && !now.OwnTools) || (Sandbox == FullAccess && now.Sandbox != FullAccess);

    /// <summary>What both this and <paramref name="now"/> allow, for the same Codex home. This is how a conversation goes on: with less, never with more.</summary>
    /// <param name="now">What is allowed now.</param>
    /// <returns>The access of the next process of this conversation.</returns>
    public CodexAccess Narrowed(CodexAccess now)
    {
        ArgumentNullException.ThrowIfNull(now);
        return this with
        {
            OwnTools = OwnTools && now.OwnTools,
            Inherit = Inherit && now.Inherit,
            Sandbox = Stricter(Sandboxes, Sandbox, now.Sandbox),
            Approval = Stricter(Approvals, Approval, now.Approval),
        };
    }

    // a word that is not known counts as the strictest one
    private static string Stricter(string[] fromStrict, string a, string b) => fromStrict[Math.Max(0, Math.Min(Array.IndexOf(fromStrict, a), Array.IndexOf(fromStrict, b)))];
}

/// <summary>How the wait for a turn ended (<see cref="CodexRpc.WaitTurnAsync"/>).</summary>
public enum CodexTurnEnd
{
    /// <summary>The turn is done.</summary>
    Done,

    /// <summary>The time was up and the turn still runs.</summary>
    Waiting,

    /// <summary>Something the process has was taken away (<see cref="CodexAccess.MustStop"/>): the turn was interrupted and the process is stopped.</summary>
    Revoked,
}
