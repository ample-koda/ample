using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Serendipity;

/// <summary>What the person chose for Claude, read again for every request.</summary>
/// <param name="Model">"sonnet", "opus" or "haiku".</param>
/// <param name="Effort">"low", "medium", "high" (not for haiku).</param>
/// <param name="Manual">The Studio answers each question of Claude (haiku has no auto mode, so it is always manual there).</param>
/// <param name="Accepted">The person accepted that Claude has no real sandbox. Without it nothing starts.</param>
/// <param name="ManualAccepted">The person accepted that the Studio approves for them in manual mode.</param>
/// <param name="Browser">The person lets Claude use their own Chrome (auto mode only).</param>
public sealed record ClaudeOptions(string Model = "sonnet", string Effort = "low", bool Manual = false, bool Accepted = false, bool ManualAccepted = false, bool Browser = false)
{
    /// <summary>Whether this request runs in manual mode.</summary>
    public bool UsesManual => Manual || Model == "haiku";
}

/// <summary>A running claude: what is written to it, what it says, and how to end it.</summary>
public sealed record ClaudeProcess(TextWriter Input, TextReader Output, Action Kill);

/// <summary>
/// Claude Code as the second assistant (R4): the person's own <c>claude</c> program, unmodified and with its own sign-in, started without a shell and spoken to over
/// pipes (stream-json). It works in a copy of the project and the change is a proposal, as with Codex. Claude has no sandbox of the operating system: it gets file tools
/// and AMPLE's tools only, runs with <c>--restricted</c> (files confined to the work folder), and every question it asks is answered by <see cref="MayUse"/>. The person
/// accepts that this is not a sandbox before the first use (finding 72). A conversation that can change files is kept by Claude Code itself
/// (<c>--resume</c>) and listed again after a restart; a question to explain is not kept.
/// </summary>
public sealed partial class ClaudeAssistantBackend : IAssistantBackend, IAssistantSessions, IAssistantTerminalSignIn, IAsyncDisposable
{
    private const string ReadTools = "mcp__ample__ample_check,mcp__ample__ample_block_types,mcp__ample__ample_docs,mcp__ample__ample_arrangement,mcp__ample__ample_analyse,mcp__ample__ample_lookup,"
        + "mcp__ample__ample_analyze_audio,mcp__ample__ample_arrangement_lint,mcp__ample__ample_assets,mcp__ample__ample_beats,"
        + "mcp__ample__ample_generate,mcp__ample__ample_mix_hints,mcp__ample__ample_random_seed,mcp__ample__ample_sample_sources,"
        + "mcp__ample__ample_memory_read,mcp__ample__ample_resolve_notes,mcp__ample__ample_find_patterns,"
        + "mcp__ample__ample_components,mcp__ample__ample_hum,mcp__ample__ample_changes_since,mcp__ample__ample_history,"
        + "mcp__ample__ample_revisions,mcp__ample__ample_faer_status,"
        + "mcp__ample__ample_project,mcp__ample__ample_song,mcp__ample__ample_block,mcp__ample__ample_file,mcp__ample__ample_batch,"
        + "mcp__ample__ample_offered,mcp__ample__ample_project_log,mcp__ample__ample_component_library,"
        + "mcp__ample__ample_revision,mcp__ample__ample_redux_search,"
        + "mcp__ample__ample_thinking,mcp__ample__ample_answer,mcp__ample__ample_skip_build,mcp__ample__ample_tracker";
    private const string WriteTools = "mcp__ample__ample_edit,mcp__ample__ample_build,mcp__ample__ample_open_url,"
        + "mcp__ample__ample_memory_write,mcp__ample__ample_import_score,mcp__ample__ample_copy_file,mcp__ample__ample_move_file,"
        + "mcp__ample__ample_fetch_sample,mcp__ample__ample_present,mcp__ample__ample_sample_set_add,mcp__ample__ample_move,"
        + "mcp__ample__ample_install_pack,mcp__ample__ample_findings,"
        + "mcp__ample__ample_obsolete_sample,mcp__ample__ample_write_outside,"
        + "mcp__ample__ample_listen,mcp__ample__ample_analyze,mcp__ample__ample_offer_variants,"
        + "mcp__ample__ample_fetch_url,mcp__ample__ample_request_asset,"
        + "mcp__ample__ample_request_access,mcp__ample__ample_import_tracker";
    private const string NoBrowserTools = "mcp__claude-in-chrome__file_upload,mcp__claude-in-chrome__upload_image";   // no file leaves through the browser

    private readonly string projectRoot;
    private readonly string workFolder;
    private readonly Func<ClaudeOptions> options;
    private readonly Func<string, string>? toolConfig;
    private readonly Func<IReadOnlyList<string>, string, ClaudeProcess>? start;
    private readonly ConcurrentDictionary<string, Run> runs = new(StringComparer.Ordinal);

    /// <summary>Makes the backend for a project.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="workFolder">Where the copies are made (outside the project).</param>
    /// <param name="options">The choices of the person.</param>
    /// <param name="toolConfig">The MCP configuration (JSON) that starts AMPLE's tools for a copy, or null for none.</param>
    /// <param name="start">Starts claude with arguments in a folder (the tests give a stand-in); null: the claude of the machine.</param>
    public ClaudeAssistantBackend(
        string projectRoot, string workFolder, Func<ClaudeOptions> options, Func<string, string>? toolConfig = null, Func<IReadOnlyList<string>, string, ClaudeProcess>? start = null)
    {
        this.projectRoot = Path.GetFullPath(projectRoot);
        this.workFolder = Path.GetFullPath(workFolder);
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.toolConfig = toolConfig;
        this.start = start;
        LoadSaved();
    }

    /// <inheritdoc/>
    public string Id => "claude";

    /// <inheritdoc/>
    public string Title => "Claude";

    /// <summary>The MCP configuration for AMPLE's tools: the program and the arguments are the Studio's own.</summary>
    public static string McpConfig(string exe, string copyRoot, string projectRoot) => new JsonObject
    {
        ["mcpServers"] = new JsonObject { ["ample"] = new JsonObject { ["command"] = exe, ["args"] = new JsonArray("--mcp", copyRoot, projectRoot), ["env"] = Home() } },
    }.ToJsonString();

    // the tools read the choices of this computer (source control) in the same folder as this Studio
    private static JsonObject Home() => new() { ["AMPLE_HOME"] = Ample.Audio.IO.AmpleHome.DefaultPath() };

    /// <summary>The arguments of a conversation. Never <c>--bare</c> (it would take away a way of signing in) and never a mode that skips the permissions.</summary>
    public static IReadOnlyList<string> Arguments(
        ClaudeOptions chosen, string kind, string? mcpConfig, string instructions, string? session = null, bool resume = false)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        bool readOnly = kind == "explain";
        List<string> args =
        [
            "--print", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--include-partial-messages", "--replay-user-messages",
            "--restricted", "--strict-mcp-config",
            "--tools", readOnly ? "Read,Glob,Grep,WebSearch,WebFetch" : "Read,Write,Edit,Glob,Grep,WebSearch,WebFetch",
            "--permission-mode", chosen.UsesManual ? "manual" : "auto",
            "--permission-prompt-tool", "stdio",
            "--model", chosen.Model,
            "--append-system-prompt", instructions,
        ];
        // a question is not kept; the rest can be resumed under the id the Studio chose
        if (readOnly || session is null) args.Add("--no-session-persistence");
        else args.AddRange([resume ? "--resume" : "--session-id", session]);
        if (chosen.Model != "haiku") args.AddRange(["--effort", chosen.Effort]);
        if (mcpConfig is not null)
        {
            args.AddRange(["--mcp-config", mcpConfig, "--allowedTools", readOnly ? ReadTools : ReadTools + "," + WriteTools]);
        }

        // the person's own Chrome, through Claude's extension: only when they allowed it, never for a question, and not in manual mode (the Studio would approve each click)
        bool browser = chosen.Browser && !readOnly && !chosen.UsesManual;
        if (browser) args.Add("--chrome");
        string refused = string.Join(",", ((string?[])[readOnly && mcpConfig is not null ? WriteTools : null, browser ? NoBrowserTools : null]).Where(r => r is not null));
        if (refused.Length > 0) args.AddRange(["--disallowedTools", refused]);

        return args;
    }

    /// <summary>
    /// The Studio's own answer to a question of Claude: AMPLE's tools and the file tools, a file only inside the work folder (resolved, no link on the way, none of the
    /// files that would steer Claude). A question to explain never writes. Everything else is refused.
    /// </summary>
    public static bool MayUse(string workRoot, string kind, string tool, JsonObject? input)
    {
        bool readOnly = kind == "explain";
        if (tool.StartsWith("mcp__ample__", StringComparison.Ordinal)) return !readOnly || WriteTools.Split(',').All(w => w != tool);
        if (tool == "WebSearch") return true;
        if (tool == "WebFetch") return IsPublicPage(Text(input, "url"));
        bool writes = tool is "Write" or "Edit";
        if (!writes && tool is not ("Read" or "Glob" or "Grep")) return false;
        if (writes && readOnly) return false;
        string? path = Text(input, tool is "Glob" or "Grep" ? "path" : "file_path");
        if (tool == "Glob" && Text(input, "pattern") is { } pattern && (Path.IsPathRooted(pattern) || pattern.Contains("..", StringComparison.Ordinal))) return false;
        if (path is null) return tool is "Glob" or "Grep";   // no path: the work folder itself
        try
        {
            string root = Path.GetFullPath(workRoot);
            string full = Path.GetFullPath(path, root);
            if (!AssistantGrants.IsUnder(root, full)) return false;
            string relative = Path.GetRelativePath(root, full).Replace('\\', '/');
            string at = root;
            foreach (string part in relative.Split('/').Where(p => p != "."))
            {
                if (part.Contains(':', StringComparison.Ordinal) || part.EndsWith('.') || part.EndsWith(' ') || part.Contains('~', StringComparison.Ordinal)) return false;
                if (writes && AssistantWorkspace.SteersAnAssistant(part)) return false;
                at = Path.Combine(at, part);
                if ((File.Exists(at) || Directory.Exists(at)) && (File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0) return false;
            }

            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Gets or sets how a host name is looked up (a test replaces it, so no test needs the network).</summary>
    internal static Func<string, IPAddress[]> Resolve { get; set; } = LookUp;

    // a page on the internet, not on this machine or the home network: the name must look public AND every address it leads to must be a public one (a name such as 127.0.0.1.nip.io
    // is a plain name that leads to this machine). Claude Code looks the name up again when it fetches, so this is a check of what the Studio can see, not a proof against a name that changes.
    private static bool IsPublicPage(string? url) =>
        AssistantTools.WebAddress(url) is { } address && address.HostNameType == UriHostNameType.Dns && address.Host.Contains('.', StringComparison.Ordinal)
        && !address.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && !address.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        && !address.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) && !address.Host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase)
        && LeadsOnlyToPublicAddresses(address.Host);

    private static bool LeadsOnlyToPublicAddresses(string host)
    {
        try
        {
            IPAddress[] found = Resolve(host);
            return found.Length > 0 && found.All(Ample.Audio.IO.PublicWeb.IsPublicAddress);
        }
        catch (Exception exception) when (exception is SocketException or TimeoutException or AggregateException or ArgumentException)
        {
            return false;   // a name that cannot be looked up is not fetched
        }
    }

    private static IPAddress[] LookUp(string host)
    {
        Task<IPAddress[]> lookup = Task.Run(() => Dns.GetHostAddresses(host));
        return lookup.Wait(TimeSpan.FromSeconds(5)) ? lookup.Result : throw new TimeoutException("The name could not be looked up in time.");
    }

    /// <summary>Gets what writes the list of conversations of the panel, or null for none.</summary>
    public AssistantJournalPen? Journal
    {
        get => journal;
        init
        {
            journal = value;
            if (value is not null) Adopted = Task.Run(() => value.Adopt(runs.Values.Where(r => r.Status == "interrupted").Select(Counted)));
        }
    }

    /// <summary>Gets the reading in of what was saved before (for a test).</summary>
    internal Task Adopted { get; private init; } = Task.CompletedTask;

    private readonly AssistantJournalPen? journal;

    private static AssistantRecord Counted(Run run)
    {
        run.Past.Proposed = run.Workspace?.Changes().Count ?? 0;
        return run.Record();
    }

    // the conversation as it is now, for the list
    private void Note(Run run)
    {
        lock (run.Past)   // taken and written as one step: an older state never lands after a newer one
        {
            if (run.Status == "ready") run.Past.Proposed = run.Workspace?.Changes().Count ?? 0;
            journal?.Write(run.Record());
        }
    }

    private void Persist(Run run)
    {
        Persist();
        Note(run);
    }

    /// <inheritdoc/>
    public async Task<AssistantStatus> StatusAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<string> models = ["sonnet", "opus", "haiku"];
        ClaudeOptions chosen = options();
        NeedsSignIn = false;
        if (!chosen.Accepted) return new AssistantStatus(true, false, "Claude has no real sandbox: accept that in Settings > Assistant and Koda before it starts.", models);
        string ready = $"Claude · no sandbox · {chosen.Model}" + (chosen.UsesManual ? ", the Studio approves for you" : string.Empty) + limit + lastUse;
        if (start is not null) return new AssistantStatus(true, true, ready, models);
        if (Find() is not { } exe) return new AssistantStatus(false, false, "Claude Code is not installed: install it from https://code.claude.com and run 'claude auth login'.", models);
        try
        {
            ProcessStartInfo info = Info(exe, ["auth", "status"], Path.GetTempPath());
            using Process process = Process.Start(info) ?? throw new AssistantException("Claude did not start.");
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            string said = await process.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            bool signedIn = process.ExitCode == 0 && !said.Replace(" ", string.Empty, StringComparison.Ordinal).Contains("\"loggedIn\":false", StringComparison.Ordinal);
            NeedsSignIn = !signedIn;
            return signedIn ? new AssistantStatus(true, true, ready, models)
                : new AssistantStatus(true, false, "Claude is not signed in: press Sign in, or run 'claude auth login' in a terminal.", models);
        }
        catch (Exception exception) when (exception is OperationCanceledException or System.ComponentModel.Win32Exception or IOException or AssistantException)
        {
            return new AssistantStatus(false, false, "Claude could not be started: " + exception.Message, models);
        }
    }

    /// <inheritdoc/>
    public Task<AssistantTask> StartAsync(AssistantRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ClaudeOptions chosen = options();
        if (!chosen.Accepted) throw new AssistantException("Claude has no real sandbox: accept that in Settings > Assistant and Koda first.");
        if (chosen.UsesManual && !chosen.ManualAccepted) throw new AssistantException("In manual mode the Studio approves for you: accept that in Settings > Assistant and Koda first.");
        if (string.IsNullOrWhiteSpace(request.Prompt)) throw new AssistantException("Write a message first.");
        if (request.Attachments is { Count: > 0 } attached && AssistantAttachments.Problem(attached) is { } problem) throw new AssistantException(problem);
        if (runs.Values.Any(r => r.Active)) throw new AssistantException("The assistant is busy with another task: stop it or wait for it.");
        Run run = new(Guid.NewGuid().ToString("N")[..12], request.Shown) { Kind = request.Kind, Past = new AssistantPast { Said = request.Said } };
        runs[run.Id] = run;
        run.Add("user", run.Prompt);
        run.SetStatus("preparing");
        Note(run);
        _ = Task.Run(() => RunAsync(run, request, chosen), CancellationToken.None);
        return Task.FromResult(run.Snapshot(0));
    }

    /// <inheritdoc/>
    public Task<AssistantTask> GetAsync(string id, long since, CancellationToken cancellationToken) => Task.FromResult(Find(id).Snapshot(since));

    /// <inheritdoc/>
    public async Task<AssistantTask> MessageAsync(string id, string text, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null, AssistantSaid? said = null)
    {
        Run run = Find(id);
        if (string.IsNullOrWhiteSpace(text)) throw new AssistantException("Write a message first.");
        TakeBack(run);
        if (run.Status == "interrupted") await ResumeAsync(id, cancellationToken).ConfigureAwait(false);
        if (run.Process is null || run.Status is not ("running" or "ready")) throw new AssistantException("This conversation has ended: start a new task.");
        AssistantRefresh news = editors is null || run.Status != "ready" || run.Workspace is null ? AssistantRefresh.None : run.Workspace.Refresh(editors);
        if (news.Lines.Length > 0) run.Add("info", news.Lines);
        run.Add("user", said?.Text ?? text.Trim());
        run.SetStatus("running");
        Interlocked.Increment(ref run.Sent);
        Persist(run);
        await SendAsync(run, User(run.Names.With(text.Trim() + news.NoteForModel))).ConfigureAwait(false);
        return run.Snapshot(long.MaxValue);
    }

    /// <summary>Stops every conversation that was started with a right the person took back since. One that is kept goes on without it when it is resumed.</summary>
    public void TakeBack()
    {
        foreach (Run run in runs.Values) TakeBack(run);
    }

    // a program holds what it was started with, so it has to end
    private void TakeBack(Run run)
    {
        if (run.Process is null || run.Given is not { } given) return;
        ClaudeOptions now = options();
        string? gone = !now.Accepted ? "Claude without a sandbox is not accepted any more"
            : given.UsesManual && !now.ManualAccepted ? "The approving by the Studio is not accepted any more"
            : given.Browser && !now.Browser ? "Claude may not use your Chrome any more" : null;
        if (gone is null) return;
        run.Given = given with { Browser = given.Browser && now.Browser };   // on again later does not give it back to this conversation
        bool kept = Resumable(run);
        run.SetStatus(kept ? "interrupted" : "cancelled");   // before the end: the reader does not call it a failure
        End(run);
        run.Add("info", gone + (kept ? ": the conversation stopped. It goes on without that at your next message." : ": the task stopped."));
        Persist(run);
    }

    /// <inheritdoc/>
    public Task<AssistantTask> AnswerAsync(string id, string approval, string decision, CancellationToken cancellationToken) =>
        throw new AssistantException("Claude has no open question.");

    /// <inheritdoc/>
    public Task<AssistantTask> StopAsync(string id, CancellationToken cancellationToken)
    {
        Run run = Find(id);
        run.Past.Ends(run.Status, "cancelled");
        if (run.Active || run.Status == "ready") run.SetStatus("cancelled");
        End(run);
        Persist();
        run.Add("info", "Stopped. Nothing in the project changed.");
        Note(run);
        return Task.FromResult(run.Snapshot(long.MaxValue));
    }

    /// <inheritdoc/>
    public Task<AssistantAccepted> AcceptAsync(
        string id, IReadOnlyList<AssistantChange> shown, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null)
    {
        Run run = Find(id);
        if (run.Status != "ready" || run.Workspace is null) throw new AssistantException("There is no proposal to accept.");
        IReadOnlyList<string> proposed = [.. run.Workspace.Changes().Select(c => c.Path)];
        IReadOnlyList<AssistantChange> chosen = [.. shown.Where(c => proposed.Contains(c.Path, StringComparer.Ordinal))];
        if (chosen.Count == 0) throw new AssistantException("There is nothing chosen to take over.");
        AssistantApplied applied = run.Workspace.Apply(chosen, editors);
        int left = run.Workspace.Changes().Count;
        AssistantAccepted done = AssistantAccepted.From(applied, left);
        run.Add(applied.Skipped.Count > 0 ? "error" : "info", done.Message);
        if (applied.Skipped.Count == 0 && left == 0)
        {
            run.SetStatus("accepted");
            End(run);
            run.Workspace.Delete();
        }

        Persist(run);
        return Task.FromResult(done);
    }

    /// <inheritdoc/>
    public Task<AssistantTask> RejectAsync(string id, CancellationToken cancellationToken)
    {
        Run run = Find(id);
        run.Past.Ends(run.Status, "rejected");
        run.SetStatus("rejected");
        End(run);
        run.Workspace?.Delete();
        Persist();
        if (run.Past.Outcome.Length == 0) run.Add("info", "Proposal thrown away. The project is as it was.");
        Note(run);
        return Task.FromResult(run.Snapshot(long.MaxValue));
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        Persist();
        foreach (Run run in runs.Values)
        {
            if (run.Status == "interrupted") continue;   // it waited already
            bool kept = Resumable(run);
            if (!kept) run.Past.Ends(run.Status, "cancelled");
            if (kept) run.SetStatus("interrupted");
            else if (run.Active || run.Status == "ready") run.SetStatus("cancelled");
            End(run);
            if (!kept) run.Workspace?.Delete();
            Note(run);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public IReadOnlyList<AssistantTask> Saved() => [.. runs.Values.Where(r => r.Status == "interrupted").Select(r => r.Snapshot(0))];

    /// <inheritdoc/>
    public Task<AssistantTask> ResumeAsync(string id, CancellationToken cancellationToken)
    {
        Run run = Find(id);
        ClaudeOptions chosen = options();
        chosen = chosen with { Browser = chosen.Browser && run.Given?.Browser == true };   // it can lose the browser, never get it later
        if (run.Status != "interrupted" || run.Workspace is null) throw new AssistantException("This conversation is not waiting to be resumed.");
        if (!chosen.Accepted || (chosen.UsesManual && !chosen.ManualAccepted)) throw new AssistantException("Accept Claude's risk in Settings > Assistant and Koda first.");
        if (runs.Values.Any(r => r.Active)) throw new AssistantException("The assistant is busy with another task: stop it or wait for it.");
        try
        {
            string? tools = toolConfig?.Invoke(run.Workspace.CopyRoot);
            string instructions = CodexAssistantBackend.InstructionsFor(run.Kind, tools is not null);
            run.Given = chosen;
            run.Process = (start ?? StartReal)(Arguments(chosen, run.Kind, tools, instructions, run.Session, resume: true), run.Workspace.Root);
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception)
        {
            throw new AssistantException("The conversation could not be resumed: " + exception.Message);
        }

        run.Sent = run.Taken = 0;
        run.SetStatus("ready");
        Note(run);
        int count = run.Workspace.Changes().Count;
        run.Add("info", "The conversation goes on." + (count > 0 ? $" {count} file(s) are still proposed." : string.Empty));
        _ = Task.Run(() => ReadAsync(run), CancellationToken.None);
        return Task.FromResult(run.Snapshot(0));
    }

    /// <inheritdoc/>
    public Task PauseAsync(string id)
    {
        Run run = Find(id);
        if (run.Status != "ready" || !Resumable(run)) return Task.CompletedTask;
        run.SetStatus("interrupted");   // before the end: the reader does not call it a failure
        End(run);
        Persist(run);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public IReadOnlyList<AssistantStanding> Standing() => [.. runs.Values.Select(r => new AssistantStanding(r.Id, r.Status, r.Past.Proposed))];

    private static bool Resumable(Run run) => run.Kind is "do" or "koda" && run.Workspace is not null && run.Status is "running" or "ready" or "interrupted";

    private void Persist()
    {
        try
        {
            AssistantSessionStore.Save(workFolder, runs.Values.Where(Resumable).Select(r => r.Saved(projectRoot)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // the conversation goes on; it is only not listed after a restart
        }
    }

    private void LoadSaved()
    {
        foreach (SavedAssistantSession s in AssistantSessionStore.Load(workFolder, projectRoot))
        {
            if (!Guid.TryParseExact(s.ThreadId, "D", out _) || s.ThreadId.Length != 36) continue;   // it goes to claude as an argument
            try
            {
                Run run = new(s.Id, s.Prompt)
                {
                    Kind = s.Kind,
                    Session = s.ThreadId,
                    Summary = s.Summary,
                    Given = new ClaudeOptions(Browser: s.Browser),
                    Workspace = AssistantWorkspace.Open(projectRoot, Path.Combine(workFolder, s.Id)),
                };
                run.Restore(s.Lines);
                run.Past.Created = run.Past.Updated = s.SavedUtc;
                run.Add("info", "The Studio was closed while this conversation was open. Resume goes on with it; its proposal is kept.");
                run.SetStatus("interrupted");
                runs[run.Id] = run;
            }
            catch (Exception exception) when (exception is AssistantException or IOException or UnauthorizedAccessException)
            {
                // a copy that is gone or not valid: that conversation is not offered
            }
        }

        AssistantSessionStore.RemoveLeftovers(workFolder, [.. runs.Keys]);
    }

    /// <summary>The claude of the machine: AMPLE_CLAUDE, the PATH, or the place of its installer. Only a program (.exe), never a script that needs a shell; never from a project.</summary>
    private static string? Find()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_CLAUDE") is { Length: > 0 } named) return Path.IsPathFullyQualified(named) && File.Exists(named) ? named : null;
        string file = OperatingSystem.IsWindows() ? "claude.exe" : "claude";
        IEnumerable<string> folders = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
        foreach (string folder in folders)
        {
            if (Path.IsPathFullyQualified(folder) && File.Exists(Path.Combine(folder, file))) return Path.Combine(folder, file);
        }

        return null;
    }

    private static ProcessStartInfo Info(string exe, IReadOnlyList<string> args, string folder)
    {
        ProcessStartInfo info = new(exe)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (string argument in args) info.ArgumentList.Add(argument);
        // marks of a Claude Code this Studio may have been started from; the person's way of signing in is left as it is
        info.Environment.Remove("CLAUDECODE");
        info.Environment.Remove("CLAUDE_CODE_ENTRYPOINT");
        info.Environment["MCP_TOOL_TIMEOUT"] = "600000";   // a build takes a while
        return info;
    }

    private static ClaudeProcess StartReal(IReadOnlyList<string> args, string folder)
    {
        string exe = Find() ?? throw new AssistantException("Claude Code is not installed.");
        Process process = Process.Start(Info(exe, args, folder)) ?? throw new AssistantException("Claude did not start.");
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        return new ClaudeProcess(process.StandardInput, process.StandardOutput, () =>
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // it ended by itself
            }
        });
    }

    private static string User(string text) =>
        new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = text } }.ToJsonString();

    private static string? Text(JsonObject? from, string key) => from?[key] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static async Task SendAsync(Run run, string line)
    {
        if (run.Process is not { } process) return;
        await run.Writing.WaitAsync().ConfigureAwait(false);
        try
        {
            await process.Input.WriteAsync(line + "\n").ConfigureAwait(false);
            await process.Input.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // the process ended: the reader says so
        }
        finally
        {
            run.Writing.Release();
        }
    }

    private static void End(Run run)
    {
        run.Process?.Kill();
        run.Process = null;
    }

    private Run Find(string id) => runs.TryGetValue(id, out Run? run) ? run : throw new AssistantException("That task is not here any more.");

    private async Task RunAsync(Run run, AssistantRequest request, ClaudeOptions chosen)
    {
        try
        {
            run.Workspace = AssistantWorkspace.Create(projectRoot, Path.Combine(workFolder, run.Id), request.Editors, request.Path);
            if (run.Workspace.Skipped > 0) run.Add("info", $"{run.Workspace.Skipped} file(s) are not in the copy (too big, binary or past the limits).");
            if (run.Workspace.Unsaved.Count > 0) run.Add("info", "With what is not saved yet: " + string.Join(", ", run.Workspace.Unsaved) + ".");
            if (run.Workspace.Omitted.Count > 0) run.Add("info", run.Workspace.OmittedForPerson());
            string attachedNote = string.Empty;
            if (request.Attachments is { Count: > 0 } files)
            {
                (IReadOnlyList<string> names, IReadOnlyList<string> pictures) = AssistantAttachments.Copy(files, run.Workspace.Root);
                attachedNote = AssistantAttachments.Note(names, pictures.Count);
                run.Add("info", $"Attached {names.Count} file(s): {string.Join(", ", names)}.");
            }

            string? tools = toolConfig?.Invoke(run.Workspace.CopyRoot);
            string instructions = CodexAssistantBackend.InstructionsFor(request.Kind, tools is not null);
            run.Given = chosen;
            run.Process = (start ?? StartReal)(Arguments(chosen, request.Kind, tools, instructions, run.Session), run.Workspace.Root);
            if (run.Status == "cancelled")
            {
                End(run);
                return;
            }

            run.SetStatus("running");
            TakeBack(run);   // it may have been taken back while the copy was made
            if (run.Status != "running") return;
            run.Add("info", "Claude started.");
            string where = string.IsNullOrWhiteSpace(request.Path) ? string.Empty : $"\n(The person is looking at ./project/{request.Path.Replace('\\', '/')}.)";
            Interlocked.Increment(ref run.Sent);
            await SendAsync(run, User(run.Names.With(request.Prompt.Trim() + where + run.Workspace.NoteForModel() + attachedNote))).ConfigureAwait(false);
            await ReadAsync(run).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is AssistantException or IOException or UnauthorizedAccessException or ObjectDisposedException or System.ComponentModel.Win32Exception)
        {
            if (run.Status is not ("cancelled" or "rejected" or "accepted")) Fail(run, exception.Message);
        }
    }

    // reads what claude says until it ends
    private async Task ReadAsync(Run run)
    {
        // the program this reader belongs to: a conversation that is resumed has another one, with a reader of its own
        ClaudeProcess? mine = run.Process;
        try
        {
            while (mine is not null && ReferenceEquals(run.Process, mine) && await mine.Output.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (ReferenceEquals(run.Process, mine)) await HandleAsync(run, line).ConfigureAwait(false);
            }

            if (run.Status == "running" && Last()) Fail(run, "Claude stopped before it was done.");
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            if (run.Status == "running" && Last()) Fail(run, exception.Message);
        }

        bool Last() => run.Process is null || ReferenceEquals(run.Process, mine);
    }

    private void Fail(Run run, string why)
    {
        run.Error = why;
        run.Add("error", why);
        run.SetStatus("failed");
        End(run);
        Note(run);
    }

    private async Task HandleAsync(Run run, string line)
    {
        JsonObject? message;
        try
        {
            message = JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            return;
        }

        switch (Text(message, "type"))
        {
            case "rate_limit_event" when message!["rate_limit_info"] is JsonObject window:
                limit = LimitText(window, DateTimeOffset.Now);
                break;
            case "stream_event" when message!["event"] is JsonObject happened && happened["delta"] is JsonObject delta && Text(delta, "type") == "text_delta":
                run.Write(Text(delta, "text") ?? string.Empty);
                break;
            case "user" when message!["isReplay"] is JsonValue replay && replay.TryGetValue(out bool taken) && taken:
                Interlocked.Increment(ref run.Taken);   // claude took one of our messages in
                break;
            case "user" when message!["message"] is JsonObject given && given["content"] is JsonArray answers:
                foreach (JsonObject back in answers.OfType<JsonObject>().Where(b => Text(b, "type") == "tool_result"))
                {
                    if (Text(back, "tool_use_id") is not { Length: > 0 } step) continue;
                    bool failed = back["is_error"] is JsonValue wrong && wrong.TryGetValue(out bool isWrong) && isWrong;
                    run.Add(AssistantSteps.Result, AssistantSteps.Ended(failed, 0), step, AssistantSteps.Answer(back["content"]));
                }

                break;
            case "control_request" when message!["request"] is JsonObject asked && Text(message, "request_id") is { } requestId:
                JsonObject input = asked["input"] as JsonObject ?? [];
                string tool = Text(asked, "tool_name") ?? string.Empty;
                bool allow = Text(asked, "subtype") == "can_use_tool" && run.Workspace is { } copy && MayUse(copy.Root, run.Kind, tool, input);
                if (!allow) run.Add("approval", $"Refused: Claude asked to use {tool} outside what the Studio allows.");
                JsonObject answer = allow
                    ? new JsonObject { ["behavior"] = "allow", ["updatedInput"] = input.DeepClone() }
                    : new JsonObject { ["behavior"] = "deny", ["message"] = "The Studio does not allow this." };
                await SendAsync(run, new JsonObject
                {
                    ["type"] = "control_response",
                    ["response"] = new JsonObject { ["subtype"] = "success", ["request_id"] = requestId, ["response"] = answer },
                }.ToJsonString()).ConfigureAwait(false);
                break;
            case "assistant" when (message!["message"] as JsonObject) is { } spoken && spoken["content"] is JsonArray content:
                foreach (JsonNode? part in content)
                {
                    JsonObject? block = part as JsonObject;
                    if (Text(block, "type") == "text" && Text(block, "text") is { Length: > 0 } said)
                    {
                        run.ClearLive();
                        run.Add("assistant", said);
                        run.Said = said;
                    }
                    else if (Text(block, "type") == "tool_use")
                    {
                        string called = (Text(block, "name") ?? "a tool").Replace("mcp__ample__", string.Empty, StringComparison.Ordinal);
                        (string Kind, string Text)? shown = AssistantTools.Line(called, block!["input"] as JsonObject);
                        if (shown is { } talk) run.Add(talk.Kind, talk.Text);
                        else run.Add("tool", called + ": running", Text(block, "id") ?? string.Empty, AssistantSteps.Asked(block!["input"] as JsonObject));
                    }
                    else if (Text(block, "type") == "thinking" && Text(block, "thinking") is { } thought && !string.IsNullOrWhiteSpace(thought))
                    {
                        run.Add("thinking", AssistantSteps.Clean(thought));
                    }
                }

                break;
            case "result":
                if (run.Status != "running") break;
                if (UseText(message!) is { Length: > 0 } used)
                {
                    lastUse = " · last task " + used;
                    run.Add("info", "Used: " + used + ".");
                }

                if (Text(message, "subtype") != "success" || message!["is_error"]?.GetValue<bool>() == true)
                {
                    Fail(run, "Claude stopped: " + (Text(message, "result") ?? Text(message, "subtype") ?? "unknown"));
                    break;
                }

                run.ClearLive();
                run.Summary = Text(message, "result") ?? run.Said;
                if (Volatile.Read(ref run.Taken) < Volatile.Read(ref run.Sent)) break;   // a message is still waiting: its turn follows
                run.SetStatus("ready");
                Persist();
                int count = run.Workspace?.Changes().Count ?? 0;
                run.Add("info", count == 0 ? "Claude has answered; no files changed." : $"Claude proposes changes to {count} file(s). Nothing is changed in the project before you accept.");
                Note(run);
                break;
        }
    }

    private sealed class Run(string id, string prompt)
    {
        private readonly object gate = new();
        private readonly List<AssistantLine> lines = [];
        private long seq;

        private readonly System.Text.StringBuilder live = new();

        public int Sent;

        public int Taken;

        public string Session { get; init; } = Guid.NewGuid().ToString("D");

        public string Id { get; } = id;

        public string Prompt { get; } = prompt;

        /// <summary>Gets what the list of conversations keeps of it.</summary>
        public AssistantPast Past { get; init; } = new();

        public AssistantNoteNames Names { get; } = new();

        public string Kind { get; set; } = "do";

        public string Status { get; private set; } = "queued";

        public string Summary { get; set; } = string.Empty;

        public string Said { get; set; } = string.Empty;

        public string Error { get; set; } = string.Empty;

        public AssistantWorkspace? Workspace { get; set; }

        public ClaudeProcess? Process { get; set; }

        public ClaudeOptions? Given { get; set; }   // what the program was started with

        public SemaphoreSlim Writing { get; } = new(1, 1);

        public void Write(string text)
        {
            lock (gate)
            {
                if (live.Length < AssistantSessionStore.MaxText) live.Append(text);
            }
        }

        public void ClearLive()
        {
            lock (gate) live.Clear();
        }

        public SavedAssistantSession Saved(string project)
        {
            lock (gate)
            {
                return new SavedAssistantSession(
                    Id, Prompt, Session, Kind == "koda" ? "koda" : "do", Summary, Past.Updated, [.. lines.TakeLast(AssistantSessionStore.MaxLines)],
                    Path.TrimEndingDirectorySeparator(project), Browser: Given?.Browser == true);
            }
        }

        public bool Active => Status is "queued" or "preparing" or "running";

        public void SetStatus(string status) => Status = status;

        public void Add(string kind, string text, string step = "", string detail = "")
        {
            lock (gate)
            {
                lines.Add(new AssistantLine(++seq, kind, text) { At = DateTime.UtcNow, Step = step, Detail = detail });
                Past.Heard(lines[^1]);
            }
        }

        public void Restore(IEnumerable<AssistantLine> saved)
        {
            lock (gate)
            {
                foreach (AssistantLine line in saved) lines.Add(line with { Seq = ++seq });
            }
        }

        public AssistantRecord Record()
        {
            lock (gate) return Past.Record(Id, Prompt, Status, [.. lines.TakeLast(AssistantSessionStore.MaxLines)]);
        }

        public AssistantTask Snapshot(long since)
        {
            string status = Status;
            IReadOnlyList<AssistantChange> changes = status is "ready" or "interrupted" && Workspace is { } copy ? copy.Changes() : [];
            lock (gate)
            {
                return new AssistantTask(
                    Id, status, Prompt, Summary, status == "ready" ? Summary : string.Empty, Error, status == "interrupted" || (Process is not null && status is "running" or "ready"),
                    [.. lines.Where(l => l.Seq > since)], changes, [], seq, status == "running" ? live.ToString() : string.Empty, Workspace is { } work ? AssistantClips.Read(work.Root) : null);
            }
        }
    }
}
