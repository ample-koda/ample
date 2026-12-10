using System.IO;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Ample.Serendipity;

/// <summary>
/// Codex, started by the Studio itself (plan/native-studio-gaps.md R1, R4): the same protocol the web server speaks (<c>codex app-server</c> over standard input and
/// output, see <see cref="CodexRpc"/>) without that server. A task copies the project into a work folder (<see cref="AssistantWorkspace"/>), lets Codex edit the
/// copy in its sandbox, and offers the difference as a proposal; the project changes only at <see cref="AcceptAsync"/>. This first version gives Codex its own
/// tools only; the AMPLE tools of the web (build, listen, docs, block types) come later as a tool server next to it, and another provider is another
/// <see cref="IAssistantBackend"/>. Codex is found by the machine (the PATH or AMPLE_CODEX), never by the project.
/// </summary>
public sealed class CodexAssistantBackend : IAssistantBackend, IAssistantSignIn, IAssistantSessions, IAsyncDisposable
{
    private const string Instructions = """
        You are helping with a music project made with AMPLE, a language in which a song is a text file (.amplet) of blocks that feed each other.
        Your working folder holds ./project, a temporary copy of the person's project: change files only there; the person decides afterwards what is taken over.
        Follow the style of the songs in ./project. Do not invent block types or parameters: use ones a song uses or that your AMPLE tools describe.
        Do not run builds or downloads as shell commands and do not write outside your working folder; your AMPLE tools may do what they offer.
        Scratch files go in ./scratch.
        Finish with a short explanation (a few sentences) of what you changed and why. If you could not do something, say so plainly.
        """;

    private const string KodaInstructions = """
        You are Koda, a small friendly helper (they/them) inside AMPLE, a language in which a song is a text file (.amplet) of blocks that feed each other.
        The person asks a short question about their project. ./project is a copy of it: read what you need there, but never change a file.
        Answer in at most four short sentences, in the language of the question, plain and warm, with no lecture. If the answer is not in the project, say so.
        """;

    // Koda in live mode (the person switched Koda's draft / live pill on): it may change the copy, and the change is taken over into the project at once
    private const string KodaLiveInstructions = """
        You are Koda, a small friendly helper (they/them) inside AMPLE, a language in which a song is a text file (.amplet) of blocks that feed each other.
        ./project is a copy of the person's project. The person chose live mode: when they ask for a change, make it in ./project at once, without asking;
        it is taken over into their project as soon as you finish (they can undo it). Learn the syntax from the songs in ./project; do not invent block types.
        When it is only a question, answer it and change nothing. Do not run builds or downloads as shell commands or write outside your working folder.
        Finish with at most four short sentences, in the language of the question, plain and warm: what you changed, or the answer.
        """;

    // the owner's standing rule (2026-11-28): the built-in sounds are a last resort
    private const string SoundRule = """

        Sounds: AMPLE's built-in sounds are discouraged (the synth and bass blocks with their default sets such as analog-808, the built-in drum kits such as ample-circuit or 808).
        Prefer real instruments: the project's own samples and SoundFonts, installed sound packs, and the General MIDI SoundFont through the gm block (drums on its drum
        channel). Use a built-in sound only when the person asks for it or nothing else can play the part, and then say which one and why.
        Two built-in instruments are characters, not stand-ins for a real instrument: the singing Delay Llama (delay-llama) and the meowing cat (miauw). You may choose
        one of them yourself when you judge that it adds something artistic to the song (humour, a character, a voice that tells the story), and then say why.
        The kit ample-legacy-v0.1.32 exists only so old songs keep their sound. Never use it in a new or edited song and never suggest it, also not as an option, unless the
        person names it. When ample_check reports the default kit (AMP1127), write kit ample-circuit or a real kit, never the legacy fix.
        """;

    private const string ToolsInstructions = """

        You have the tools of the MCP server `ample`: ample_check (the problems of a file, run it after every change you make and fix errors before you finish),
        ample_block_types (the block types with their inputs, outputs and parameters: look a type up before you use it), ample_docs (the language reference),
        ample_arrangement and ample_analyse (the timing, parts and connections of a song) and ample_edit (structured changes of a song, all or nothing).
        For making music: ample_assets (the samples and SoundFonts of the project; use these paths), ample_analyze_audio, ample_beats (ready grooves), ample_generate,
        ample_mix_hints, ample_arrangement_lint, ample_random_seed, ample_sample_sources, and ample_build (does it build, how loud is it).
        You can search the web with your own search. ample_open_url shows the person a page in their browser (they are asked first). Never put project content in an address.
        Notes for later tasks: ample_memory_read at the start, ample_memory_write for a durable fact. ample_import_score turns a MIDI or MusicXML file into a sequence.
        A real sample: search the web yourself, then ample_fetch_sample (CC0 or public domain only; AMPLE checks the licence). Use it from assets/web.
        ample_present lets the person hear a song or one block: call it for what you made, once per variant, with a clear label.
        """;

    private readonly string projectRoot;
    private readonly string workFolder;
    private readonly string? codexPath;
    private readonly Func<AssistantOptions> options;
    private readonly Func<string, string[]>? toolArguments;
    private readonly ConcurrentDictionary<string, Run> runs = new(StringComparer.Ordinal);

    /// <summary>Makes the way for one project.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="workFolder">Where the work folders of the tasks are made (outside the project).</param>
    /// <param name="codexPath">The Codex program from the person's own settings, or null to look for it on the machine.</param>
    /// <param name="options">What the person chose in the settings (read for every request), or null for the defaults.</param>
    /// <param name="toolArguments">The Codex arguments that start the AMPLE tools for a copy of the project (see <see cref="AssistantTools.CodexArguments"/>), or null for none.</param>
    public CodexAssistantBackend(string projectRoot, string workFolder, string? codexPath = null, Func<AssistantOptions>? options = null, Func<string, string[]>? toolArguments = null)
    {
        this.toolArguments = toolArguments;
        this.projectRoot = Path.GetFullPath(projectRoot);
        this.workFolder = Path.GetFullPath(workFolder);
        this.codexPath = codexPath;
        this.options = options ?? (() => new AssistantOptions());
        LoadSaved();
    }

    /// <summary>The instructions for a request of a kind; both assistants get the same.</summary>
    internal static string InstructionsFor(string kind, bool tools) =>
        (kind switch { "explain" => KodaInstructions, "koda" => KodaLiveInstructions, _ => Instructions }) + SoundRule + (tools ? ToolsInstructions : string.Empty);

    /// <summary>The lasting permissions of the person (R2), or null: then nothing can be allowed for good.</summary>
    public AssistantGrants? Grants { get; init; }

    /// <inheritdoc/>
    public string Id => "codex";

    /// <inheritdoc/>
    public string Title => "Codex";

    /// <inheritdoc/>
    public async Task<AssistantStatus> StatusAsync(CancellationToken cancellationToken)
    {
        if (CodexLocator.Find(codexPath) is null)
        {
            return new AssistantStatus(false, false, "Codex is not installed: install it with 'npm install -g @openai/codex' and sign in with 'codex login'.", []);
        }

        try
        {
            Directory.CreateDirectory(workFolder);
            await using CodexRpc rpc = CodexRpc.Start(codexPath, options().CodexHome, workFolder, []);
            await rpc.InitializeAsync(cancellationToken).ConfigureAwait(false);
            JsonNode? account = (await rpc.RequestAsync("account/read", new JsonObject { ["refreshToken"] = false }, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false))?["account"];
            JsonNode? list = await rpc.RequestAsync("model/list", new JsonObject(), TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            List<string> models = [.. (list?["data"] as JsonArray ?? []).Where(m => m?["hidden"]?.GetValue<bool>() != true)
                .Select(m => m?["model"]?.GetValue<string>() ?? m?["id"]?.GetValue<string>() ?? string.Empty).Where(m => m.Length > 0)];
            string usage = string.Empty;
            if (string.Equals(account?["type"]?.GetValue<string>(), "chatgpt", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    JsonNode? limits = await rpc.RequestAsync("account/rateLimits/read", new JsonObject(), TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
                    usage = UsageText(limits?["rateLimits"], DateTimeOffset.Now);
                }
                catch (Exception exception) when (exception is AssistantException or TimeoutException or IOException)
                {
                    // the limits are extra: an older Codex does not know the question
                }
            }

            return account is null
                ? new AssistantStatus(true, false, "Codex is installed but not signed in: sign in with 'codex login' in a terminal.", models)
                : new AssistantStatus(true, true, "Codex · " + (account["email"]?.GetValue<string>() ?? account["type"]?.GetValue<string>() ?? "signed in") + usage, models);
        }
        catch (Exception exception) when (exception is AssistantException or TimeoutException or System.ComponentModel.Win32Exception or IOException)
        {
            return new AssistantStatus(false, false, "Codex could not be started: " + exception.Message, []);
        }
    }

    /// <summary>
    /// The usage limits of the account as a short text after the status (R2): " · 5 h limit 23% used · week 40% used, resets Mon 09:00". Empty when Codex gives none.
    /// A value that is not the expected kind is left out.
    /// </summary>
    /// <param name="limits">The <c>rateLimits</c> object of <c>account/rateLimits/read</c>.</param>
    /// <param name="now">The time now (a reset on another day shows its day).</param>
    /// <returns>The text.</returns>
    public static string UsageText(JsonNode? limits, DateTimeOffset now)
    {
        string text = string.Empty;
        foreach (string key in (string[])["primary", "secondary"])
        {
            if (limits is not JsonObject all || all[key] is not JsonObject window || Number(window["usedPercent"]) is not { } used) continue;
            double minutes = Number(window["windowDurationMins"]) ?? 0;
            string name = minutes >= 10000 ? "week" : minutes >= 1440 ? "day limit" : minutes >= 60 ? (minutes / 60).ToString("0", CultureInfo.InvariantCulture) + " h limit" : "limit";
            text += " · " + name + " " + Math.Clamp(used, 0, 100).ToString("0", CultureInfo.InvariantCulture) + "% used";
            if (Number(window["resetsAt"]) is { } at && at is > 0 and < 1e10)
            {
                DateTimeOffset reset = DateTimeOffset.FromUnixTimeSeconds((long)at).ToOffset(now.Offset);
                text += ", resets " + reset.ToString(reset.Date == now.Date ? "HH:mm" : "ddd HH:mm", CultureInfo.InvariantCulture);
            }
        }

        return text;

        static double? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue(out double number) && double.IsFinite(number) ? number : null;
    }

    /// <inheritdoc/>
    public Task<AssistantTask> StartAsync(AssistantRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Prompt)) throw new AssistantException("Write what you want the assistant to do.");
        if (runs.Values.Any(r => r.Active)) throw new AssistantException("The assistant is busy with another task: stop it or wait for it.");
        if (request.Attachments is { Count: > 0 } attached && AssistantAttachments.Problem(attached) is { } problem) throw new AssistantException(problem);
        Run run = new(Guid.NewGuid().ToString("N")[..12], request.Prompt.Trim()) { Kind = request.Kind };
        runs[run.Id] = run;
        run.Add("user", run.Prompt);
        _ = Task.Run(() => RunAsync(run, request), CancellationToken.None);
        return Task.FromResult(run.Snapshot(0));
    }

    /// <inheritdoc/>
    public Task<AssistantTask> GetAsync(string id, long since, CancellationToken cancellationToken) => Task.FromResult(Find(id).Snapshot(since));

    /// <inheritdoc/>
    public async Task<AssistantTask> MessageAsync(string id, string text, CancellationToken cancellationToken)
    {
        Run run = Find(id);
        if (string.IsNullOrWhiteSpace(text)) throw new AssistantException("Write a message first.");
        if (run.Status == "interrupted") await ResumeAsync(id, cancellationToken).ConfigureAwait(false);   // R1: a saved conversation goes on where it was
        CodexRpc rpc = run.Rpc ?? throw new AssistantException("This conversation has ended: start a new task.");
        run.Add("user", text.Trim());
        if (run.Status == "running")
        {
            JsonObject steer = new() { ["threadId"] = run.ThreadId, ["expectedTurnId"] = run.TurnId, ["input"] = Input(text.Trim()) };
            await rpc.RequestAsync("turn/steer", steer, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        }
        else if (run.Status == "ready")
        {
            run.Turn = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            run.SetStatus("running");
            _ = Task.Run(() => TurnAsync(run, text.Trim()), CancellationToken.None);
        }
        else
        {
            throw new AssistantException("The assistant cannot take a message now.");
        }

        return run.Snapshot(long.MaxValue);
    }

    /// <inheritdoc/>
    public Task<AssistantTask> AnswerAsync(string id, string approval, string decision, CancellationToken cancellationToken)
    {
        Run run = Find(id);
        string asked = decision switch
        {
            "accept" => "accept",
            "acceptForProject" when run.Pending.TryGetValue(approval, out AssistantApproval? pending) && pending.CanProject => "acceptForProject",
            "acceptForSession" or "acceptForProject" or "accept30" => "acceptForSession",
            "cancel" => "cancel",
            _ => "decline",
        };
        if (!run.Approvals.TryGetValue(approval, out TaskCompletionSource<string>? waiting)) throw new AssistantException("That question is no longer open.");
        waiting.TrySetResult(asked);
        return Task.FromResult(run.Snapshot(long.MaxValue));
    }

    /// <inheritdoc/>
    public Task<AssistantTask> StopAsync(string id, CancellationToken cancellationToken)
    {
        Run run = Find(id);
        if (run.Active || run.Status == "ready") run.SetStatus("cancelled");   // first: what the stop causes below must not turn it into a failure
        run.Cancel.Cancel();
        foreach (TaskCompletionSource<string> waiting in run.Approvals.Values) waiting.TrySetResult("cancel");
        run.Rpc?.StopNow();
        run.Turn?.TrySetResult("cancelled");
        run.Add("info", "Stopped. Nothing in the project changed.");
        return Task.FromResult(run.Snapshot(long.MaxValue));
    }

    /// <inheritdoc/>
    public async Task<AssistantAccepted> AcceptAsync(string id, IReadOnlyList<string>? paths, CancellationToken cancellationToken)
    {
        Run run = Find(id);
        if (run.Status != "ready" || run.Workspace is null) throw new AssistantException("There is no proposal to accept.");
        IReadOnlyList<string> proposed = [.. run.Workspace.Changes().Select(c => c.Path)];
        IReadOnlyList<string> chosen = paths is null ? proposed : [.. paths.Where(p => proposed.Contains(p, StringComparer.Ordinal))];
        if (chosen.Count == 0) throw new AssistantException("There is nothing chosen to take over.");
        (IReadOnlyList<string> written, IReadOnlyList<string> skipped) = run.Workspace.Apply(chosen);
        int left = run.Workspace.Changes().Count;
        string message = written.Count == 0 && skipped.Count > 0 ? "Nothing was taken over: " + string.Join("; ", skipped)
            : skipped.Count > 0 ? $"Took over {written.Count} file(s). Not taken over: {string.Join("; ", skipped)}"
            : $"Took over {written.Count} file(s).";
        if (skipped.Count == 0 && left > 0) message += $" {left} file(s) are still proposed.";
        run.Add(skipped.Count > 0 ? "error" : "info", message);
        if (skipped.Count == 0 && left == 0) await EndAsync(run, "accepted").ConfigureAwait(false);
        Persist();
        return new AssistantAccepted(written, message);
    }

    /// <inheritdoc/>
    public async Task<AssistantTask> RejectAsync(string id, CancellationToken cancellationToken)
    {
        Run run = Find(id);
        await EndAsync(run, "rejected").ConfigureAwait(false);
        Persist();
        run.Add("info", "Proposal thrown away. The project is as it was.");
        return run.Snapshot(long.MaxValue);
    }

    /// <inheritdoc/>
    public async Task<AssistantSignIn> StartSignInAsync(CancellationToken cancellationToken)
    {
        if (CodexLocator.Find(codexPath) is null) throw new AssistantException("Codex is not installed: install it with 'npm install -g @openai/codex' first.");
        Directory.CreateDirectory(workFolder);
        TaskCompletionSource<bool> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CodexRpc rpc = CodexRpc.Start(codexPath, options().CodexHome, workFolder, []);
        rpc.OnNotification = (method, p) =>
        {
            if (method == "account/login/completed") done.TrySetResult(p["success"]?.GetValue<bool>() == true);
        };
        try
        {
            await rpc.InitializeAsync(cancellationToken).ConfigureAwait(false);
            JsonObject start = new() { ["type"] = "chatgptDeviceCode" };
            JsonNode? answer = await rpc.RequestAsync("account/login/start", start, TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
            string code = answer?["userCode"]?.GetValue<string>() ?? string.Empty;
            string url = answer?["verificationUrl"]?.GetValue<string>() ?? string.Empty;
            if (code.Length == 0 || !IsSignInAddress(url)) throw new AssistantException("Codex did not give a code and a page to sign in with.");
            _ = Task.Run(async () =>
            {
                try { await done.Task.WaitAsync(TimeSpan.FromMinutes(15)).ConfigureAwait(false); }
                catch (TimeoutException) { done.TrySetResult(false); }
                finally { await rpc.DisposeAsync().ConfigureAwait(false); }
            }, CancellationToken.None);
            return new AssistantSignIn(url, code, done.Task, () => done.TrySetResult(false));
        }
        catch
        {
            await rpc.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>The page of a sign-in is an https address of the sign-in page of OpenAI, nothing else (it is opened for the person).</summary>
    public static bool IsSignInAddress(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 || !uri.IsDefaultPort) return false;
        return uri.Host is "openai.com" or "chatgpt.com" || uri.Host.EndsWith(".openai.com", StringComparison.Ordinal) || uri.Host.EndsWith(".chatgpt.com", StringComparison.Ordinal);
    }

    /// <summary>
    /// Stops every task. A conversation that can go on later (R1: a thread and a copy, not ended, not a question to explain) keeps its copy and is saved as
    /// interrupted; the others lose their work folders.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        foreach (Run run in runs.Values)
        {
            if (Resumable(run))
            {
                run.Cancel.Cancel();
                foreach (TaskCompletionSource<string> waiting in run.Approvals.Values) waiting.TrySetResult("cancel");
                CodexRpc? rpc = run.Rpc;
                run.Rpc = null;
                if (rpc is not null) await rpc.DisposeAsync().ConfigureAwait(false);
                run.SetStatus("interrupted");
            }
            else
            {
                await EndAsync(run, run.Status is "accepted" or "rejected" ? run.Status : "cancelled").ConfigureAwait(false);
            }
        }

        Persist();
    }

    /// <inheritdoc/>
    public IReadOnlyList<AssistantTask> Saved() => [.. runs.Values.Where(r => r.Status == "interrupted").Select(r => r.Snapshot(0))];

    /// <inheritdoc/>
    public async Task<AssistantTask> ResumeAsync(string id, CancellationToken cancellationToken)
    {
        Run run = Find(id);
        if (run.Status != "interrupted" || run.Workspace is null) throw new AssistantException("This conversation is not waiting to be resumed.");
        if (runs.Values.Any(r => r.Active)) throw new AssistantException("The assistant is busy with another task: stop it or wait for it.");
        run.SetStatus("preparing");
        try
        {
            string[] guard = [.. CodexGuard.Arguments(options().CodexHome), .. toolArguments?.Invoke(run.Workspace.CopyRoot) ?? []];
            AssistantOptions chosen = options();
            CodexRpc rpc = CodexRpc.Start(codexPath, chosen.CodexHome, run.Workspace.Root, guard);
            run.Effort = chosen.Effort;
            run.Rpc = rpc;
            rpc.OnNotification = (method, p) => Notified(run, method, p);
            rpc.OnServerRequest = (method, p) => AskedAsync(run, method, p);
            await rpc.InitializeAsync(cancellationToken).ConfigureAwait(false);
            // a resumed thread is given the sandbox and the approval policy again (the server's rule: without them Codex uses its own default)
            (string approval, string sandbox) = KodaRisk.ThreadPolicy(run.Kind, chosen.Mode, chosen.Risk);
            JsonObject resume = new() { ["threadId"] = run.ThreadId, ["cwd"] = run.Workspace.Root, ["approvalPolicy"] = approval, ["sandbox"] = sandbox };
            _ = await rpc.RequestAsync("thread/resume", resume, TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);
            run.Bare = KodaRisk.IsBare(chosen.Risk);
            run.SetStatus("ready");
            int count = run.Workspace.Changes().Count;
            run.Add("info", "The conversation goes on after the restart." + (count > 0 ? $" {count} file(s) are still proposed." : string.Empty));
            Persist();
        }
        catch (Exception exception) when (exception is AssistantException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception or IOException)
        {
            CodexRpc? rpc = run.Rpc;
            run.Rpc = null;
            if (rpc is not null) await rpc.DisposeAsync().ConfigureAwait(false);
            run.SetStatus("interrupted");
            run.Add("error", "Codex could not resume this conversation: " + exception.Message + " The proposal stays in its copy.");
        }

        return run.Snapshot(0);
    }

    // a conversation that can be saved and resumed: a thread and a copy, not ended, not a question to explain
    private static bool Resumable(Run run) =>
        run.ThreadId.Length > 0 && run.Workspace is not null && run.Kind != "explain" && run.Status is not ("accepted" or "rejected" or "cancelled");

    // the conversations that can go on are written to the work folder (outside the project); a failure only means they do not survive a restart
    private void Persist()
    {
        lock (persistGate)
        {
            try
            {
                string project = Path.TrimEndingDirectorySeparator(projectRoot);
                // the sessions of another project in the same folder stay as they are (finding 68: one project never drops or takes those of another)
                IEnumerable<SavedAssistantSession> others = AssistantSessionStore.Load(workFolder).Where(s => !string.Equals(s.Project, project, StringComparison.OrdinalIgnoreCase));
                AssistantSessionStore.Save(workFolder, [.. others, .. runs.Values.Where(Resumable).Select(r => r.Saved() with { Project = project })]);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // the next save tries again
            }
        }
    }

    // the conversations of an earlier run of the Studio, as interrupted tasks; work folders of tasks that are not saved are removed (they are this backend's own)
    private void LoadSaved()
    {
        IReadOnlyList<SavedAssistantSession> saved = AssistantSessionStore.Load(workFolder, projectRoot);
        foreach (SavedAssistantSession s in saved)
        {
            try
            {
                Run run = new(s.Id, s.Prompt) { Kind = s.Kind, ThreadId = s.ThreadId, Summary = s.Summary, Workspace = AssistantWorkspace.Open(projectRoot, Path.Combine(workFolder, s.Id)) };
                run.Restore(s.Lines);
                run.Add("info", "The Studio was closed while this conversation was open. Resume goes on with it; its proposal is kept.");
                run.SetStatus("interrupted");
                runs[run.Id] = run;
            }
            catch (AssistantException)
            {
                // a copy that cannot be opened: the conversation is left out
            }
        }

        AssistantSessionStore.RemoveLeftovers(workFolder, [.. runs.Keys]);
    }

    private readonly object persistGate = new();

    private Run Find(string id) => runs.TryGetValue(id, out Run? run) ? run : throw new AssistantException("That task is not known (any more).");

    private static JsonArray Input(string text) => new(new JsonObject { ["type"] = "text", ["text"] = text });

    private async Task EndAsync(Run run, string status)
    {
        run.Cancel.Cancel();
        foreach (TaskCompletionSource<string> waiting in run.Approvals.Values) waiting.TrySetResult("cancel");
        CodexRpc? rpc = run.Rpc;
        run.Rpc = null;
        if (rpc is not null) await rpc.DisposeAsync().ConfigureAwait(false);
        run.Workspace?.Delete();
        run.SetStatus(status);
    }

    private async Task RunAsync(Run run, AssistantRequest request)
    {
        try
        {
            run.SetStatus("preparing");
            run.Workspace = await Task.Run(() => AssistantWorkspace.Create(projectRoot, Path.Combine(workFolder, run.Id))).ConfigureAwait(false);
            if (run.Workspace.Skipped > 0) run.Add("info", $"{run.Workspace.Skipped} file(s) are not in the copy (too big, binary or past the limits).");
            // R1: attachments go next to the copy (never into the project); pictures are shown to the model in the first turn
            string attachedNote = string.Empty;
            if (request.Attachments is { Count: > 0 } files)
            {
                AssistantWorkspace workspace = run.Workspace;
                (IReadOnlyList<string> names, IReadOnlyList<string> pictures) = await Task.Run(() => AssistantAttachments.Copy(files, workspace.Root)).ConfigureAwait(false);
                run.PendingImages.AddRange(pictures);
                attachedNote = AssistantAttachments.Note(names, pictures.Count);
                run.Add("info", $"Attached {names.Count} file(s): {string.Join(", ", names)}.");
            }

            // the AGENTS.md and memories of the person's own Codex are not mixed into this work; the AMPLE tools are the Studio's own
            string[] guard = [.. CodexGuard.Arguments(options().CodexHome), .. toolArguments?.Invoke(run.Workspace.CopyRoot) ?? []];
            AssistantOptions chosen = options();
            CodexRpc rpc = CodexRpc.Start(codexPath, chosen.CodexHome, run.Workspace.Root, guard);
            run.Effort = chosen.Effort;
            run.Rpc = rpc;
            rpc.OnNotification = (method, p) => Notified(run, method, p);
            rpc.OnServerRequest = (method, p) => AskedAsync(run, method, p);
            await rpc.InitializeAsync(run.Cancel.Token).ConfigureAwait(false);
            JsonNode? account = await rpc.RequestAsync("account/read", new JsonObject { ["refreshToken"] = false }, TimeSpan.FromSeconds(30), run.Cancel.Token).ConfigureAwait(false);
            if (account?["account"] is null) throw new AssistantException("Codex is not signed in: sign in with 'codex login' in a terminal.");
            (string approval, string sandbox) = KodaRisk.ThreadPolicy(request.Kind, chosen.Mode, chosen.Risk);
            string instructions = InstructionsFor(request.Kind, tools: false);
            JsonObject thread = new()
            {
                ["approvalPolicy"] = approval,
                ["sandbox"] = sandbox,
                ["cwd"] = run.Workspace.Root,
                ["developerInstructions"] = instructions + (toolArguments is null ? string.Empty : ToolsInstructions),
                ["ephemeral"] = false,
            };
            run.Bare = request.Kind != "explain" && KodaRisk.IsBare(chosen.Risk);   // bare metal: every turn of the task is told to be quick and rough
            string? model = string.IsNullOrWhiteSpace(request.Model) ? chosen.Model : request.Model;
            if (!string.IsNullOrWhiteSpace(model)) thread["model"] = model;
            JsonNode? started = await rpc.RequestAsync("thread/start", thread, TimeSpan.FromSeconds(60), run.Cancel.Token).ConfigureAwait(false);
            run.ThreadId = started?["thread"]?["id"]?.GetValue<string>() ?? throw new AssistantException("Codex did not start a conversation.");
            run.Add("info", "Codex started.");
            Persist();
            string where = string.IsNullOrWhiteSpace(request.Path) ? string.Empty : $"\n(The person is looking at ./project/{request.Path.Replace('\\', '/')}.)";
            run.Turn = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            run.SetStatus("running");
            await TurnAsync(run, request.Prompt.Trim() + where + attachedNote).ConfigureAwait(false);
            Persist();
        }
        catch (Exception exception) when (exception is AssistantException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception or IOException)
        {
            if (run.Status is not ("cancelled" or "rejected" or "accepted"))
            {
                run.Error = exception is OperationCanceledException ? "Stopped." : exception.Message;
                run.Add("error", run.Error);
                run.SetStatus("failed");
            }
        }
    }

    private static async Task TurnAsync(Run run, string text)
    {
        CodexRpc? rpc = run.Rpc;
        if (rpc is null) return;
        try
        {
            JsonArray input = Input(run.Bare ? text + KodaRisk.BareText : text);
            foreach (string image in run.PendingImages) input.Add(new JsonObject { ["type"] = "localImage", ["path"] = image });
            run.PendingImages.Clear();
            JsonObject turn = new() { ["threadId"] = run.ThreadId, ["input"] = input };
            if (!string.IsNullOrEmpty(run.Effort)) turn["effort"] = run.Effort;
            JsonNode? started = await rpc.RequestAsync("turn/start", turn, TimeSpan.FromSeconds(60), run.Cancel.Token).ConfigureAwait(false);
            run.TurnId = started?["turn"]?["id"]?.GetValue<string>() ?? string.Empty;
            string failure = await run.Turn!.Task.WaitAsync(TimeSpan.FromMinutes(30), run.Cancel.Token).ConfigureAwait(false);
            if (run.Status is "cancelled" or "rejected" or "accepted") return;
            if (failure.Length > 0)
            {
                run.Error = "Codex stopped: " + failure;
                run.Add("error", run.Error);
                run.SetStatus("failed");
                return;
            }

            run.Summary = run.Message.ToString().Trim();
            run.Message.Clear();
            run.SetStatus("ready");
            int count = run.Workspace?.Changes().Count ?? 0;
            run.Add("info", count == 0 ? "Codex has answered; no files changed." : $"Codex proposes changes to {count} file(s). Nothing is changed in the project before you accept.");
        }
        catch (Exception exception) when (exception is AssistantException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception or IOException)
        {
            if (run.Status is not ("cancelled" or "rejected" or "accepted"))
            {
                run.Error = exception is OperationCanceledException ? "Stopped." : exception.Message;
                run.Add("error", run.Error);
                run.SetStatus("failed");
            }
        }
    }

    private static void Notified(Run run, string method, JsonObject p)
    {
        switch (method)
        {
            case "item/agentMessage/delta":
                run.Message.Append(p["delta"]?.GetValue<string>());
                break;
            case "item/started" when (p["item"]?["type"]?.GetValue<string>() == "commandExecution"):
                run.Add("command", "running: " + p["item"]?["command"]?.GetValue<string>());
                break;
            case "item/started" when (p["item"]?["type"]?.GetValue<string>() == "mcpToolCall"):
                string called = p["item"]?["tool"]?.GetValue<string>() ?? "a tool";
                (string Kind, string Text)? shown = AssistantTools.Line(called, p["item"]?["arguments"] as JsonObject);
                run.Add(shown?.Kind ?? "tool", shown?.Text ?? called + ": running");
                break;
            case "item/completed" when (p["item"]?["type"]?.GetValue<string>() == "agentMessage"):
                if (p["item"]?["text"]?.GetValue<string>() is { Length: > 0 } said) run.Add("assistant", said);
                run.Message.Clear();
                if (p["item"]?["text"]?.GetValue<string>() is { Length: > 0 } last) run.Message.Append(last);
                break;
            case "error":
                run.Add("error", p["error"]?["message"]?.GetValue<string>() ?? "Codex reported an error.");
                break;
            case "turn/completed":
                string status = p["turn"]?["status"]?.GetValue<string>() ?? "completed";
                run.Turn?.TrySetResult(status == "completed" ? string.Empty : status + ": " + (p["turn"]?["error"]?["message"]?.GetValue<string>() ?? "the turn did not complete"));
                break;
        }
    }

    private async Task<JsonNode?> AskedAsync(Run run, string method, JsonObject p)
    {
        switch (method)
        {
            case "item/commandExecution/requestApproval":
            case "item/fileChange/requestApproval":
            case "item/permissions/requestApproval":
                bool command = method.Contains("command", StringComparison.Ordinal);
                bool file = method.Contains("fileChange", StringComparison.Ordinal);
                string kind = command ? "command" : file ? "file change" : "permissions";
                string summary = command ? p["command"]?.GetValue<string>() ?? "a command"
                    : p["reason"]?.GetValue<string>() ?? (file ? "Codex wants to change files in its copy" : "Codex asks for more permissions");
                // R2: a request to write outside the work folder can be refused by the setting, or allowed by a permission the person gave this project
                string? outside = file && p["grantRoot"] is JsonValue rootValue && rootValue.TryGetValue(out string? wanted) && wanted.Length > 0
                    && (run.Workspace is null || !Path.IsPathFullyQualified(wanted) || !AssistantGrants.IsUnder(run.Workspace.Root, wanted)) ? wanted : null;
                if (outside is not null && Grants is { } grants)
                {
                    if (grants.Never)
                    {
                        run.Add("approval", "Denied by your setting: the assistant does not write outside its copy (" + outside + ").");
                        return new JsonObject { ["decision"] = "decline" };
                    }

                    if (grants.Allows(projectRoot, outside))
                    {
                        run.Add("approval", "Allowed by your permission for this project: " + outside);
                        return new JsonObject { ["decision"] = "accept" };   // once: a permission taken back counts at the next question
                    }
                }

                if (outside is not null) summary = "write in " + outside + (p["reason"] is JsonNode why ? " (" + why + ")" : string.Empty);
                bool canProject = outside is not null && Grants is not null && AssistantGrants.MayBeGranted(outside);
                string approvalId = Guid.NewGuid().ToString("N")[..10];
                TaskCompletionSource<string> decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
                run.Approvals[approvalId] = decision;
                run.Pending[approvalId] = new AssistantApproval(approvalId, kind, summary, p["cwd"] is JsonNode cwd ? "in " + cwd : string.Empty, canProject);
                run.SetStatus("waiting-approval");
                run.Add("approval", $"Codex asks to approve {Grammar.A(kind)}: {summary}");
                string answer;
                try { answer = await decision.Task.WaitAsync(TimeSpan.FromMinutes(10), run.Cancel.Token).ConfigureAwait(false); }
                catch (Exception exception) when (exception is TimeoutException or OperationCanceledException) { answer = "cancel"; }
                run.Approvals.TryRemove(approvalId, out _);
                run.Pending.TryRemove(approvalId, out _);
                if (run.Status == "waiting-approval") run.SetStatus("running");
                if (answer == "acceptForProject")
                {
                    Grants?.Grant(projectRoot, outside!);
                    answer = "accept";
                }

                run.Add("approval", answer is "accept" or "acceptForSession" ? "Approved." : "Denied: Codex continues without it.");
                return method.Contains("permissions", StringComparison.Ordinal) ? new JsonObject { ["permissions"] = new JsonObject() } : new JsonObject { ["decision"] = answer };
            case "mcpServer/elicitation/request":
                // the tools of AMPLE only read; a question of any other tool server stays declined
                return new JsonObject { ["action"] = p["serverName"]?.GetValue<string>() == "ample" ? "accept" : "decline" };
            case "item/tool/requestUserInput":
                return new JsonObject { ["answers"] = new JsonObject() };
            default:
                return null;
        }
    }

    private sealed class Run(string id, string prompt)
    {
        private readonly object gate = new();
        private readonly List<AssistantLine> lines = [];
        private long seq;

        public string Id { get; } = id;

        public string Prompt { get; } = prompt;

        public string Status { get; private set; } = "queued";

        public string Summary { get; set; } = string.Empty;

        public string Error { get; set; } = string.Empty;

        public string ThreadId { get; set; } = string.Empty;

        public string TurnId { get; set; } = string.Empty;

        public string? Effort { get; set; }

        public string Kind { get; set; } = "do";

        public List<string> PendingImages { get; } = [];

        public void Restore(IEnumerable<AssistantLine> saved)
        {
            lock (gate)
            {
                foreach (AssistantLine line in saved) lines.Add(new AssistantLine(++seq, line.Kind, line.Text));
            }
        }

        public SavedAssistantSession Saved()
        {
            lock (gate) return new SavedAssistantSession(Id, Prompt, ThreadId, Kind == "koda" ? "koda" : "do", Summary, DateTime.UtcNow, [.. lines.TakeLast(AssistantSessionStore.MaxLines)]);
        }

        public bool Bare { get; set; }

        public CodexRpc? Rpc { get; set; }

        public AssistantWorkspace? Workspace { get; set; }

        public TaskCompletionSource<string>? Turn { get; set; }

        public System.Text.StringBuilder Message { get; } = new();

        public CancellationTokenSource Cancel { get; } = new();

        public ConcurrentDictionary<string, TaskCompletionSource<string>> Approvals { get; } = new(StringComparer.Ordinal);

        public ConcurrentDictionary<string, AssistantApproval> Pending { get; } = new(StringComparer.Ordinal);

        public bool Active => Status is "queued" or "preparing" or "running" or "waiting-approval" or "validating";

        public void SetStatus(string status)
        {
            lock (gate) Status = status;
        }

        public void Add(string kind, string text)
        {
            lock (gate) lines.Add(new AssistantLine(++seq, kind, text));
        }

        public AssistantTask Snapshot(long since)
        {
            IReadOnlyList<AssistantChange> changes = Status is "ready" or "interrupted" ? Workspace?.Changes() ?? [] : [];
            lock (gate)
            {
                return new AssistantTask(
                    Id,
                    Status,
                    Prompt,
                    Summary,
                    Status == "ready" && changes.Count == 0 ? Summary : string.Empty,
                    Error,
                    (Rpc is not null && Status is "running" or "ready") || Status == "interrupted",
                    [.. lines.Where(l => l.Seq > since)],
                    changes,
                    [.. Pending.Values],
                    seq, Clips: Workspace is { } work ? AssistantClips.Read(work.Root) : null);
            }
        }
    }
}
