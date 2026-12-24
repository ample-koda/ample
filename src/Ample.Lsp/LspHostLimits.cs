namespace Ample.Lsp;

/// <summary>What a host that serves strangers asks of the language server; without it (an editor on the own computer) nothing is limited.</summary>
/// <param name="Turn">Waits until the server may compute; asked before every message that computes, and given back before the answer is sent.</param>
/// <param name="Allowance">Makes what one message may spend on evaluations (<see cref="Ample.Language.EvaluationAllowance"/>), or null.</param>
/// <param name="MaxQueued">How many messages may wait to be handled; further ones stay unread in the connection.</param>
/// <param name="MaxTextLength">The longest document that is checked, in characters.</param>
/// <param name="MaxOpenText">The characters of all open documents together; a document that does not fit is not checked.</param>
/// <param name="TooLongCode">The code of the problem that says so.</param>
public sealed record LspHostLimits(
    Func<CancellationToken, Task<IDisposable>> Turn,
    Func<Ample.Language.EvaluationAllowance>? Allowance,
    int MaxQueued,
    long MaxTextLength,
    long MaxOpenText,
    string TooLongCode);
