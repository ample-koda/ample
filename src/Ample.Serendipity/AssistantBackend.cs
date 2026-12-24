namespace Ample.Serendipity;

/// <summary>
/// The way the Studio talks to an assistant (plan/native-studio-gaps.md R1, R2, R4). The panel only knows this interface, so another way (a Claude provider, an
/// assistant inside the Studio) can stand next to the first one (<see cref="ServerAssistantBackend"/>: Codex through the AMPLE server, as the web page does it)
/// without a change of the panel.
/// </summary>
public interface IAssistantBackend
{
    /// <summary>A stable id of the way, kept in the settings ("codex-server").</summary>
    string Id { get; }

    /// <summary>The name shown to the person ("Codex through the AMPLE server").</summary>
    string Title { get; }

    /// <summary>Where the assistant stands: reachable, installed, signed in, and the models it offers.</summary>
    Task<AssistantStatus> StatusAsync(CancellationToken cancellationToken);

    /// <summary>Asks for a proposal; the project is not changed before <see cref="AcceptAsync"/>.</summary>
    Task<AssistantTask> StartAsync(AssistantRequest request, CancellationToken cancellationToken);

    /// <summary>The task as it is now; <paramref name="since"/> is the number of the last log line already seen.</summary>
    Task<AssistantTask> GetAsync(string id, long since, CancellationToken cancellationToken);

    /// <summary>Goes on in the conversation: steers a running task or asks for a change on top of the proposal.</summary>
    Task<AssistantTask> MessageAsync(string id, string text, CancellationToken cancellationToken);

    /// <summary>Answers an approval the assistant waits for ("accept", "acceptForSession", "decline", "cancel", and so on).</summary>
    Task<AssistantTask> AnswerAsync(string id, string approval, string decision, CancellationToken cancellationToken);

    /// <summary>Stops the task. Nothing in the project changes.</summary>
    Task<AssistantTask> StopAsync(string id, CancellationToken cancellationToken);

    /// <summary>Applies the proposal to the project: the files in <paramref name="paths"/>, or every proposed file when null. What is left stays proposed.</summary>
    Task<AssistantAccepted> AcceptAsync(string id, IReadOnlyList<string>? paths, CancellationToken cancellationToken);

    /// <summary>Throws the proposal away.</summary>
    Task<AssistantTask> RejectAsync(string id, CancellationToken cancellationToken);
}

/// <summary>What the person chose in the settings, read again for every request (a change applies to the next one).</summary>
/// <param name="Mode">"manual" (ask before every command) or "auto" (ask when it goes beyond its copy).</param>
/// <param name="Model">A model, or null for the one Codex chooses.</param>
/// <param name="Effort">"low", "medium", "high", or null for the model's own.</param>
/// <param name="CodexHome">A Codex home of AMPLE's own (another sign-in), or null for the Codex of the user.</param>
/// <param name="Risk">Draft, live or bare metal (<see cref="KodaRisk"/>): live never asks, bare metal also tells the model to be quick and rough.</param>
/// <param name="OwnTools">Whether the tools of the person's own Codex stay on in this project (<see cref="Ample.Audio.IO.SystemUserSettings.CodexOwnTools"/>).</param>
/// <param name="Together">Whether a request starts at once while another one uses the same Codex account.</param>
public sealed record AssistantOptions(string Mode = "auto", string? Model = null, string? Effort = null, string? CodexHome = null, string Risk = KodaRisk.Safe,
    bool OwnTools = false, bool Together = true);

/// <summary>A sign-in that is waiting for the person: they open the page and type the code there.</summary>
/// <param name="Url">The page where the code is typed (https).</param>
/// <param name="Code">The code to type.</param>
/// <param name="Completed">Ends with true when the person signed in, false when it failed or was cancelled.</param>
/// <param name="Cancel">Stops the sign-in that waits.</param>
public sealed record AssistantSignIn(string Url, string Code, Task<bool> Completed, Action Cancel);

/// <summary>An assistant the person can sign in to from the Studio (the device flow of Codex).</summary>
public interface IAssistantSignIn
{
    /// <summary>Starts a sign-in and returns what the person has to do.</summary>
    Task<AssistantSignIn> StartSignInAsync(CancellationToken cancellationToken);
}

/// <summary>What the person asks for.</summary>
/// <param name="Prompt">The request in the person's words.</param>
/// <param name="Path">The file in view (relative to the project), or empty.</param>
/// <param name="Scope">"file" or "project".</param>
/// <param name="Model">A model, or null for the one of the settings.</param>
/// <param name="Kind">"do" (a proposal that can change files), "explain" (only an answer: the assistant cannot write at all) or "koda" (Koda in live mode: it may
/// change its copy, and the change is taken over at once).</param>
/// <param name="Attachments">R1: the full paths of files the person attached (copied next to the copy of the project, never into it), or null.</param>
public sealed record AssistantRequest(string Prompt, string Path, string Scope = "file", string? Model = null, string Kind = "do", IReadOnlyList<string>? Attachments = null);

/// <summary>Where an assistant stands.</summary>
/// <param name="Reachable">The way can be reached at all (for the server: a server of this project runs).</param>
/// <param name="Ready">A request can be sent now (installed and signed in).</param>
/// <param name="Message">One line for the person: what is missing and what to do, or who is signed in.</param>
/// <param name="Models">The models on offer.</param>
public sealed record AssistantStatus(bool Reachable, bool Ready, string Message, IReadOnlyList<string> Models);

/// <summary>A line of the conversation or of what the assistant does.</summary>
/// <param name="Seq">The number of the line; later lines have higher numbers.</param>
/// <param name="Kind">What it is: "user", "assistant", "tool", "info", "error" (what the backend sends is passed on).</param>
public sealed record AssistantLine(long Seq, string Kind, string Text);

/// <summary>A change the assistant proposes.</summary>
/// <param name="Path">The file, relative to the project.</param>
/// <param name="Status">"added", "modified" or "deleted".</param>
/// <param name="Text">The whole proposed text (null for a deleted file): Koda's draft shows it in the source and as ghosts on the board (R3).</param>
public sealed record AssistantChange(string Path, string Status, int Added, int Removed, string Why, string Diff, string? Text = null);

/// <summary>A question of the assistant that waits for the person (run a command, write outside the project).</summary>
public sealed record AssistantApproval(string Id, string Kind, string Summary, string Detail, bool CanProject = false);

/// <summary>A task as the panel shows it.</summary>
/// <param name="Status">"queued", "preparing", "running", "waiting-approval", "validating", "ready", "accepted", "rejected", "cancelled", "failed", "interrupted".</param>
/// <param name="Answer">What the assistant said to the person, when it only answered.</param>
public sealed record AssistantTask(
    string Id,
    string Status,
    string Prompt,
    string Summary,
    string Answer,
    string Error,
    bool CanMessage,
    IReadOnlyList<AssistantLine> Lines,
    IReadOnlyList<AssistantChange> Changes,
    IReadOnlyList<AssistantApproval> Approvals,
    long LogSeq,
    string Live = "",   // the text that is being written now, before it is a line
    IReadOnlyList<AssistantClip>? Clips = null)   // the sounds presented to the person
{
    /// <summary>The assistant works (or waits for the person), so the panel keeps asking.</summary>
    public bool Active => Status is "queued" or "preparing" or "running" or "waiting-approval" or "validating";

    /// <summary>A proposal with changes that can be accepted.</summary>
    public bool CanAccept => Status == "ready" && Changes.Count > 0;
}

/// <summary>What an accepted proposal did: the files that changed in the project.</summary>
public sealed record AssistantAccepted(IReadOnlyList<string> Paths, string Message);

/// <summary>An assistant call that did not work, with a sentence for the person.</summary>
public sealed class AssistantException(string message) : Exception(message);
