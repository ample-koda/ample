namespace Ample.Serendipity;

/// <summary>Codex as Serendipity starts it: the shared client (Ample.Assistant.Codex) with the Studio's place for the program and its kind of error.</summary>
internal static class StudioCodex
{
    /// <summary>The one way the Studio starts Codex.</summary>
    public static CodexHost Host { get; } = new("the assistant settings", (_, message) => new AssistantException(message));
}
