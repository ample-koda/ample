using System.Text.Json.Nodes;

namespace Ample.Assistant.Codex;

/// <summary>How a sign-in with a device code ended.</summary>
/// <param name="Linked">Whether the person signed in.</param>
/// <param name="Cancelled">Whether it was stopped from this side.</param>
/// <param name="Problem">Why it failed, or null.</param>
public sealed record CodexSignInResult(bool Linked, bool Cancelled, string? Problem);

/// <summary>
/// The sign-in of Codex with a device code: Codex gives a page and a code, the person types the code there, Codex tells when it is done. The login lands in the Codex
/// home it was started for and is never seen here. The sign-in ends by itself: when Codex says so, when Codex stops, when it is cancelled, or when the time is up.
/// </summary>
public sealed class CodexSignIn : IAsyncDisposable
{
    /// <summary>How long a code waits for the person.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(15);

    private readonly CodexHost host;
    private readonly TaskCompletionSource<CodexSignInResult> done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Starts Codex for a sign-in; <see cref="BeginAsync"/> asks it for the page and the code.</summary>
    /// <param name="host">The program that starts Codex.</param>
    /// <param name="binary">The Codex program the person named, or null.</param>
    /// <param name="codexHome">The Codex home the login is for, or null for the one of the user.</param>
    /// <param name="workingDirectory">The folder Codex starts in.</param>
    public CodexSignIn(CodexHost host, string? binary, string? codexHome, string workingDirectory)
    {
        this.host = host;
        Rpc = host.Start(binary, codexHome, workingDirectory, []);
        Rpc.OnNotification = (method, p) =>
        {
            if (method != "account/login/completed")
            {
                return;
            }

            bool linked = p["success"] is JsonValue success && success.TryGetValue(out bool yes) && yes;
            string? problem = p["error"] is JsonValue error && error.TryGetValue(out string? text) ? text : null;
            done.TrySetResult(new CodexSignInResult(linked, false, linked ? null : problem ?? "The sign-in failed."));
        };
    }

    /// <summary>The connection, open until this is disposed (to ask which account was linked).</summary>
    public CodexRpc Rpc { get; }

    /// <summary>The page where the code is typed; empty until <see cref="BeginAsync"/> has checked it.</summary>
    public string Address { get; private set; } = string.Empty;

    /// <summary>The code to type; empty until <see cref="BeginAsync"/> is done.</summary>
    public string Code { get; private set; } = string.Empty;

    /// <summary>Asks Codex for the page and the code. A page that is not a sign-in page of OpenAI is refused.</summary>
    /// <param name="ct">Ends the wait.</param>
    /// <returns>When <see cref="Address"/> and <see cref="Code"/> are set.</returns>
    public async Task BeginAsync(CancellationToken ct)
    {
        await Rpc.InitializeAsync(ct).ConfigureAwait(false);
        JsonObject start = new() { ["type"] = "chatgptDeviceCode" };
        JsonNode? answer = await Rpc.RequestAsync("account/login/start", start, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        string code = answer?["userCode"]?.GetValue<string>() ?? string.Empty;
        string address = answer?["verificationUrl"]?.GetValue<string>() ?? string.Empty;
        if (code.Length == 0 || address.Length == 0)
        {
            throw host.Error(CodexProblem.SignIn, "Codex did not give a code and a page to sign in with.");
        }

        if (!IsSignInAddress(address))
        {
            throw host.Error(CodexProblem.SignIn, "Codex gave a page to sign in with that is not a page of OpenAI, so it is not shown.");
        }

        (Code, Address) = (code, address);
    }

    /// <summary>Waits until the sign-in has ended, in any way; it never waits longer than the limit.</summary>
    /// <param name="limit">The time the person has (<see cref="Limit"/>).</param>
    /// <returns>How it ended.</returns>
    public async Task<CodexSignInResult> WaitAsync(TimeSpan limit)
    {
        Task first = await Task.WhenAny(done.Task, Rpc.Ended, Task.Delay(limit)).ConfigureAwait(false);
        if (first != done.Task)
        {
            string why = first == Rpc.Ended ? "Codex stopped before the sign-in was done." : "The code was not used in time. Start the sign-in again for a new one.";
            done.TrySetResult(new CodexSignInResult(false, false, why));
        }

        return await done.Task.ConfigureAwait(false);
    }

    /// <summary>Stops a sign-in that waits.</summary>
    public void Cancel() => done.TrySetResult(new CodexSignInResult(false, true, null));

    /// <summary>The page of a sign-in is an https address of the sign-in page of OpenAI, nothing else (it is shown to the person as a link, or opened for them).</summary>
    /// <param name="url">The address Codex gave.</param>
    /// <returns>Whether it may be shown.</returns>
    public static bool IsSignInAddress(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 || !uri.IsDefaultPort)
        {
            return false;
        }

        return uri.Host is "openai.com" or "chatgpt.com"
            || uri.Host.EndsWith(".openai.com", StringComparison.Ordinal)
            || uri.Host.EndsWith(".chatgpt.com", StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Cancel();   // whoever still waits is let go
        return Rpc.DisposeAsync();
    }
}
