using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity;

/// <summary>
/// The turns of a conversation: whose Codex it uses, what it may do, and the messages that wait (findings 153 and 154). What a conversation may do is a <see cref="CodexAccess"/>
/// of the shared library: it is looked at again after the wait for the account, before every turn and while a turn runs, and it only ever becomes less.
/// </summary>
public sealed partial class CodexAssistantBackend
{
    /// <summary>How often a turn that runs is checked against the settings (a test makes it short).</summary>
    internal TimeSpan AccessLook { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long the end of a turn that Codex no longer knows may still come in.</summary>
    internal TimeSpan LostTurn { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>What a request of a kind may do with the settings as they are.</summary>
    internal static CodexAccess AccessFor(AssistantOptions chosen, string kind)
    {
        (string approval, string sandbox) = KodaRisk.ThreadPolicy(kind, chosen.Mode, chosen.Risk);
        // only a request that can change files gets the person's own tools, and only when they chose that for this project; a question to Koda never does.
        // The AGENTS.md and memories of the person's own Codex are not mixed into this work
        return new CodexAccess(chosen.CodexHome, OwnTools: chosen.OwnTools && kind == "do", Inherit: false, sandbox, approval);
    }

    // the settings read once: what the conversation may do becomes less when they did, and never more; its Codex home stays the one it began with
    private AssistantOptions Look(Run run)
    {
        AssistantOptions now = options();
        CodexAccess allowed = AccessFor(now, run.Kind);
        run.Access = run.Access?.Narrowed(allowed) ?? allowed with { CodexHome = run.Home };
        run.Bare &= KodaRisk.IsBare(now.Risk);
        if (CodexGate.KeyOf(now.CodexHome) != run.Access.Key && !run.ToldHome)
        {
            run.ToldHome = true;
            run.Add("info", "Another Codex account is chosen in the settings now. This conversation stays with the account it began with; a new task uses the other one.");
        }

        return now;
    }

    // when the person chose to wait: one Codex account does one task at a time, here and in every AMPLE server of this machine
    private Task<IDisposable> AccountAsync(Run run, CancellationToken cancellationToken) => CodexGate.AcquireAsync(
        LockHome,
        CodexGate.KeyOf(run.Home),
        cancellationToken,
        () => run.Add("info", "Another task uses this Codex account: this one waits until it is done."),
        options().Together);

    private Task<CodexRpc> OpenAsync(Run run, CancellationToken cancellationToken)
    {
        AssistantWorkspace workspace = run.Workspace ?? throw new AssistantException("The copy of this conversation is gone.");
        return StudioCodex.Host.OpenAsync(
            codexPath, run.Access!, workspace.Root, liveSearch: true, toolArguments?.Invoke(workspace.CopyRoot) ?? [], Made, null, cancellationToken);

        void Made(CodexRpc rpc)
        {
            run.Rpc = rpc;
            rpc.OnNotification = (method, p) => { if (run.Rpc == rpc) Notified(run, method, p); };
            rpc.OnServerRequest = (method, p) => AskedAsync(run, method, p);
        }
    }

    // before a turn of a conversation that has a process: a process that has more than is allowed now is replaced by a stricter one, and the thread is resumed in it
    private async Task RenewAsync(Run run, CancellationToken cancellationToken)
    {
        _ = Look(run);
        CodexRpc old = run.Rpc ?? throw new AssistantException("This conversation has ended: start a new task.");
        bool stricter = old.Access != run.Access;
        if (!stricter && !old.Exited) return;
        await old.DisposeAsync().ConfigureAwait(false);
        CodexRpc rpc = await OpenAsync(run, cancellationToken).ConfigureAwait(false);
        await ResumeThreadAsync(run, rpc, cancellationToken).ConfigureAwait(false);
        run.Add("info", stricter
            ? "Your settings became stricter: Codex was started again with less, and the conversation goes on. The proposal was kept."
            : "Codex had stopped: it was started again and the conversation goes on. The proposal was kept.");
    }

    private static async Task ResumeThreadAsync(Run run, CodexRpc rpc, CancellationToken cancellationToken)
    {
        JsonObject resume = new() { ["threadId"] = run.ThreadId, ["cwd"] = run.Workspace!.Root };
        run.ThreadId = await rpc.ThreadAsync("thread/resume", resume, cancellationToken).ConfigureAwait(false) ?? run.ThreadId;
    }

    /// <summary>
    /// Takes a message: it steers the turn that runs, or it is kept. A kept message starts a new turn when nothing is going on; else the turn that waits, or the one that is
    /// just beginning or ending, takes it along. The decision and the change of the status are one step, so two messages never start two turns.
    /// </summary>
    private async Task TakeAsync(Run run, string text, string shown, string news, CancellationToken cancellationToken)
    {
        bool steer, start;
        lock (run.Kept)
        {
            bool waits = run.Status is "queued" or "preparing" && run.FollowUp is not null;
            if (run.Status is not ("running" or "ready") && !waits) throw new AssistantException("The assistant cannot take a message now.");
            if (run.Rpc is null) throw new AssistantException("This conversation has ended: start a new task.");
            run.Add("user", shown);
            text = run.Names.With(text + news);
            steer = run.Status == "running" && run.TurnId.Length > 0;
            if (!steer) run.Kept.Add(text);
            start = !steer && Claim(run);
        }

        if (steer) await SteerAsync(run, text, cancellationToken).ConfigureAwait(false);
        // fire-and-forget-ok: FollowUpAsync ends in a status and a line the panel shows, also when it fails
        else if (start) _ = Task.Run(() => FollowUpAsync(run), CancellationToken.None);
        Note(run);
    }

    // under the lock of the kept messages: a conversation that is ready becomes one that waits for its turn
    private static bool Claim(Run run)
    {
        if (run.Kept.Count == 0 || !run.TryMove("ready", "queued")) return false;
        run.FollowUp = CancellationTokenSource.CreateLinkedTokenSource(run.Cancel.Token);
        return true;
    }

    private static string TakeKept(Run run)
    {
        lock (run.Kept)
        {
            string all = string.Join("\n\n", run.Kept);
            run.Kept.Clear();
            return all;
        }
    }

    private async Task SteerAsync(Run run, string text, CancellationToken cancellationToken)
    {
        string turn = run.TurnId;
        TaskCompletionSource<string>? done = run.Turn;
        try
        {
            JsonObject steer = new() { ["threadId"] = run.ThreadId, ["expectedTurnId"] = turn, ["input"] = Input(text) };
            await run.Rpc!.RequestAsync("turn/steer", steer, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        }
        catch (AssistantException exception) when (run.Active || run.Status == "ready")
        {
            // Codex refused it: the turn ended just now. A new turn starts only through the wait for the account, like every other turn
            run.Add("info", "Codex was between two turns: your message is kept and starts the next one.");
            bool start;
            lock (run.Kept)
            {
                run.Kept.Add(text);
                start = Claim(run);
            }

            if (start) _ = Task.Run(() => FollowUpAsync(run), CancellationToken.None);   // fire-and-forget-ok: it ends in a status and a line the panel shows
            else if (done is not null && exception.Message.Contains("no active turn", StringComparison.OrdinalIgnoreCase)) _ = LostAsync(run, turn, done);
        }
    }

    // a turn that is gone without a word would leave the conversation waiting: when its end does not come, it counts as ended
    private async Task LostAsync(Run run, string turn, TaskCompletionSource<string> done)
    {
        await Task.WhenAny(done.Task, Task.Delay(LostTurn)).ConfigureAwait(false);
        if (run.TurnId == turn) done.TrySetResult(string.Empty);
    }

    // a turn on a conversation that was ready: waits for the account, looks at the settings again, and takes every message that came in until then
    private async Task FollowUpAsync(Run run)
    {
        CancellationTokenSource own = run.FollowUp!;
        try
        {
            using IDisposable account = await AccountAsync(run, own.Token).ConfigureAwait(false);
            if (!run.TryMove("queued", "preparing")) return;   // ended while it waited
            await RenewAsync(run, own.Token).ConfigureAwait(false);
            own.Token.ThrowIfCancellationRequested();
            if (!run.TryMove("preparing", "running")) throw new OperationCanceledException(own.Token);
            run.FollowUp = null;
            await TurnAsync(run, TakeKept(run)).ConfigureAwait(false);
            Persist(run);
        }
        catch (Exception exception) when (exception is AssistantException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception or IOException
            or UnauthorizedAccessException)
        {
            if (run.Cancel.IsCancellationRequested)
            {
                run.Rpc?.StopNow();   // ended while Codex was started again
                return;
            }

            lock (run.Kept)   // one step: a message that comes now is either taken back too, or starts a new wait
            {
                if (!run.TryMove("queued", "ready") && !run.TryMove("preparing", "ready")) return;
                run.Kept.Clear();
            }

            if (exception is OperationCanceledException) run.Add("info", "Stopped before Codex began: what you wrote was not sent. The proposal is as it was.");
            else run.Add("error", "Your message was not sent: " + exception.Message + " The proposal is as it was.");
        }
        finally
        {
            if (run.FollowUp == own) run.FollowUp = null;   // the end of this turn can have started the next one
            own.Dispose();
        }
    }

    // a message that waits for its turn is taken back; the conversation and its proposal stay
    private static bool Withdraw(Run run)
    {
        if (run.Status is not ("queued" or "preparing") || run.FollowUp is not { } waiting) return false;
        try { waiting.Cancel(); }
        catch (ObjectDisposedException) { return false; }
        return true;
    }

    // the status is "running" when this begins: a message is kept until Codex says which turn it began
    private async Task TurnAsync(Run run, string text)
    {
        CodexRpc? rpc = run.Rpc;
        if (rpc is null) return;
        try
        {
            TaskCompletionSource<string> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
            run.Turn = ended;
            JsonArray input = Input(run.Bare ? text + KodaRisk.BareText : text);
            foreach (string image in run.PendingImages) input.Add(new JsonObject { ["type"] = "localImage", ["path"] = image });
            run.PendingImages.Clear();
            JsonObject turn = new() { ["threadId"] = run.ThreadId, ["input"] = input, ["summary"] = "auto" };   // it says what it is thinking about
            if (!string.IsNullOrEmpty(run.Effort)) turn["effort"] = run.Effort;
            JsonNode? started = await rpc.RequestAsync("turn/start", turn, TimeSpan.FromSeconds(60), run.Cancel.Token).ConfigureAwait(false);
            string kept;
            lock (run.Kept)
            {
                run.TurnId = started?["turn"]?["id"]?.GetValue<string>() ?? string.Empty;
                kept = run.TurnId.Length > 0 ? TakeKept(run) : string.Empty;
            }

            if (kept.Length > 0) await SteerAsync(run, kept, run.Cancel.Token).ConfigureAwait(false);
            CodexTurnEnd end = await rpc.WaitTurnAsync(
                ended.Task, () => AccessFor(options(), run.Kind), AccessLook, TimeSpan.FromMinutes(30), (run.ThreadId, run.TurnId), run.Cancel.Token).ConfigureAwait(false);
            if (run.Status is "cancelled" or "rejected" or "accepted") return;
            if (end == CodexTurnEnd.Waiting) throw new TimeoutException("Codex did not finish within half an hour.");
            string failure = end == CodexTurnEnd.Done ? await ended.Task.ConfigureAwait(false) : string.Empty;
            if (failure.Length > 0)
            {
                run.Error = "Codex stopped: " + failure;
                run.Add("error", run.Error);
                run.SetStatus("failed");
                return;
            }

            if (end == CodexTurnEnd.Revoked)
            {
                _ = Look(run);
                foreach (TaskCompletionSource<string> waiting in run.Approvals.Values) waiting.TrySetResult("cancel");
                run.Add("error", "Your settings no longer allow the tools or the access this turn was using, so Codex was stopped. What it made so far is kept as the proposal. "
                    + "Your next message goes on with the conversation, without them.");
            }

            run.Summary = run.Message.ToString().Trim();
            run.Message.Clear();
            int count = run.Workspace?.Changes().Count ?? 0;
            run.Add("info", count == 0 ? "Codex has answered; no files changed." : $"Codex proposes changes to {count} file(s). Nothing is changed in the project before you accept.");
            bool next;
            lock (run.Kept)
            {
                run.TurnId = string.Empty;
                run.SetStatus("ready");
                next = Claim(run);
            }

            if (next) _ = Task.Run(() => FollowUpAsync(run), CancellationToken.None);   // fire-and-forget-ok: it ends in a status and a line the panel shows
        }
        catch (Exception exception) when (exception is AssistantException or TimeoutException or OperationCanceledException or System.ComponentModel.Win32Exception or IOException)
        {
            Failed(run, exception);
        }
    }
}
