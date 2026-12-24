using System.Diagnostics;
using System.Text;

namespace Ample.Assistant.Codex;

/// <summary>What went wrong with Codex; each host turns it into its own kind of error.</summary>
public enum CodexProblem
{
    /// <summary>No Codex program was found, or the one that was named may not be started.</summary>
    NotFound,

    /// <summary>The program was found and did not start.</summary>
    NotStarted,

    /// <summary>The process ended while a request was open.</summary>
    Stopped,

    /// <summary>Codex answered a request with an error.</summary>
    Refused,

    /// <summary>The configuration of Codex cannot be checked, so its own tools cannot be switched off.</summary>
    Configuration,

    /// <summary>Codex gave no usable code and page to sign in with.</summary>
    SignIn,
}

/// <summary>
/// The program that uses Codex (the AMPLE server or Serendipity): where a person names the Codex program, and the kind of error its callers catch.
/// Everything that starts Codex goes through here, so both hosts follow the same rules for the program and its arguments.
/// </summary>
/// <param name="pathSetting">Where the person names the Codex program, as text for a message ("the server policy (codexPath)").</param>
/// <param name="error">Makes the exception of this host from the problem and its message.</param>
public sealed class CodexHost(string pathSetting, Func<CodexProblem, string, Exception> error)
{
    /// <summary>The exception of this host.</summary>
    /// <param name="problem">What went wrong.</param>
    /// <param name="message">The text for the person.</param>
    /// <returns>The exception to throw.</returns>
    public Exception Error(CodexProblem problem, string message) => error(problem, message);

    /// <summary>
    /// The command line to run Codex. Codex is started directly (never through a shell, so no argument is ever re-interpreted): the executable itself, or <c>node</c> with the
    /// <c>codex.js</c> of the npm install that the <c>codex.cmd</c> shim on the path belongs to.
    /// </summary>
    /// <param name="binary">The Codex program the person named, or null to look for it on the machine.</param>
    /// <param name="args">The arguments of Codex, each one separate.</param>
    /// <returns>The start information, with its streams not redirected yet.</returns>
    public ProcessStartInfo Command(string? binary, IEnumerable<string> args)
    {
        (string file, string[] prefix) = CodexLocator.Find(binary) ?? throw Error(
            CodexProblem.NotFound,
            "Codex was not found. Install it (npm install -g @openai/codex) or give the full path of its program (not a .cmd or another script) in " + pathSetting + ".");
        ProcessStartInfo info = new(file) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in prefix.Concat(args))
        {
            info.ArgumentList.Add(a);
        }

        return info;
    }

    /// <summary>
    /// Starts Codex for a conversation: the only way to get a connection that can start or resume a thread. Unless the person chose their own tools, Codex is asked what is on;
    /// what is not AMPLE's is switched off in another start, and when anything stays on the conversation is refused (<see cref="CodexGuard"/>).
    /// </summary>
    /// <param name="binary">The Codex program the person named, or null to look for it on the machine.</param>
    /// <param name="access">What the conversation may do, and with which Codex home.</param>
    /// <param name="workingDirectory">The folder of the conversation.</param>
    /// <param name="liveSearch">Whether Codex's own web search is switched on.</param>
    /// <param name="ampleServer">The arguments that give AMPLE's own tool server, or none.</param>
    /// <param name="made">Gets the connection before anything is sent (its handlers, and a way to stop it); called again when Codex had to be started again.</param>
    /// <param name="raw">A recorder of the raw messages, or null.</param>
    /// <param name="ct">Stops the start.</param>
    /// <returns>The connection, after the handshake.</returns>
    public async Task<CodexRpc> OpenAsync(
        string? binary, CodexAccess access, string workingDirectory, bool liveSearch, IReadOnlyList<string> ampleServer, Action<CodexRpc> made, Action<string>? raw, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(ampleServer);
        ArgumentNullException.ThrowIfNull(made);
        IReadOnlyList<string> servers = [];
        bool alone = !access.Inherit;
        while (true)
        {
            string[] arguments = [.. CodexGuard.Arguments(access, liveSearch, workingDirectory, alone, servers), .. ampleServer];
            CodexRpc rpc = Start(binary, access.CodexHome, workingDirectory, arguments, raw);
            try
            {
                made(rpc);
                await rpc.InitializeAsync(ct).ConfigureAwait(false);
                CodexFound found = await CodexGuard.LookAsync(this, rpc, workingDirectory, ampleServer.Count > 0, access.OwnTools, ct).ConfigureAwait(false);
                if (found.HasProject && !alone)
                {
                    alone = true;   // a project above the folder has a configuration: Codex is started again without a view of it
                }
                else
                {
                    if (found.ProjectCounts) throw CodexGuard.ProjectCounts(this);
                    if (found.Servers.Count == 0)
                    {
                        rpc.Opened(access, ampleServer.Count > 0);
                        return rpc;
                    }

                    if (servers.Count > 0) throw CodexGuard.StillOn(this, found.Servers);
                    servers = found.Servers;
                }
            }
            catch
            {
                await rpc.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            await rpc.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Starts Codex as an app server, for a question about the account or the models; a conversation needs <see cref="OpenAsync"/>.</summary>
    /// <param name="binary">The Codex program the person named, or null to look for it on the machine.</param>
    /// <param name="codexHome">The Codex home (another folder is another identity), or null for the one of the user this program runs as.</param>
    /// <param name="workingDirectory">The folder Codex starts in.</param>
    /// <param name="extraArgs">More arguments, such as those of <see cref="CodexGuard"/>.</param>
    /// <param name="raw">A recorder of the raw messages, or null.</param>
    /// <returns>The connection; <see cref="CodexRpc.InitializeAsync"/> comes first.</returns>
    public CodexRpc Start(string? binary, string? codexHome, string workingDirectory, IEnumerable<string> extraArgs, Action<string>? raw = null)
    {
        ProcessStartInfo info = Command(binary, ["app-server", "--listen", "stdio://", .. extraArgs]);
        info.WorkingDirectory = workingDirectory;
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
        info.StandardOutputEncoding = info.StandardErrorEncoding = new UTF8Encoding(false);
        if (codexHome is not null)
        {
            Directory.CreateDirectory(codexHome);
            info.Environment["CODEX_HOME"] = codexHome;
        }

        Process process = Process.Start(info) ?? throw Error(CodexProblem.NotStarted, "Codex could not be started.");
        return new CodexRpc(this, process, raw);
    }
}
