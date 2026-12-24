using Ample.Core.Abstractions;

namespace Ample.Server;

/// <summary>Codex as the server starts it: the shared client (Ample.Assistant.Codex) with the server's place for the program and its error codes.</summary>
internal static class ServerCodex
{
    /// <summary>The one way this server starts Codex.</summary>
    public static CodexHost Host { get; } = new(
        "the server policy (codexPath)",
        (problem, message) => new AmpleException(problem == CodexProblem.Refused ? "AMP5454" : "AMP5453", message));
}
