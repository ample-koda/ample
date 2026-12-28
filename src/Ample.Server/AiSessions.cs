using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Server;

/// <summary>
/// The Codex process behind a conversation: whose it is, what it may do, and the messages that wait for it (findings 153 and 154). Everything a turn needs is looked at again
/// after the wait for the account and right before the turn, so a policy that was made stricter counts for every turn that starts after it.
/// </summary>
internal sealed partial class AiService
{
    /// <summary>How often a turn that runs is checked against the policy (a test makes it short).</summary>
    internal TimeSpan AccessLook { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>What the policy lets this task do now; its Codex home is the one it began with.</summary>
    internal static CodexAccess AccessOf(AiTask task, AiPolicy policy)
    {
        JsonObject mode = ModeParameters(task.Mode, task.Request.Kind == "explain", policy, task.Request.Strict);
        return new CodexAccess(
            task.CodexHome,
            // Koda is a small helper: it never gets the tools of the account
            OwnTools: policy.AllowOwnTools && task.Request.Kind != "koda",
            // what the policy lets a project inherit is the AGENTS.md files and the memories, never tools
            Inherit: task.Identity != "codex-server" || policy.AllowInheritance,
            mode["sandbox"]!.GetValue<string>(),
            mode["approvalPolicy"]!.GetValue<string>());
    }

    // one turn at a time on one account; whether tasks wait is read when the wait begins
    private static Task<IDisposable> AccountAsync(AiTask task, CancellationToken ct, Action? waiting = null) =>
        CodexGate.AcquireAsync(AmpleHome.DefaultPath(), task.Key, ct, waiting, AiPolicy.Read().SessionsTogether);

    // the word for the sign-in a task uses: only this word is kept in the project, never a path (a project must not choose a Codex home)
    private string LaneOf(string kind, string identity) => kind == "koda" && KodaLinked ? "koda" : identity == "codex-device" ? "project" : "user";

    private string? HomeOfLane(string lane) => lane switch { "koda" => KodaHome, "project" => DeviceHome, _ => null };

    // which sign-in sits in that home: linking again gives another one in the same folder
    private string LinkOf(string lane, AiProjectSettings settings) => lane switch
    {
        "project" => settings.LinkedAccount + "|" + settings.LinkedAt?.UtcDateTime.Ticks,
        "koda" => KodaLinked ? "linked" : string.Empty,
        _ => string.Empty,
    };

    /// <summary>
    /// The policy as it is now, when it still allows this conversation; throws when it does not, or when the project uses another Codex identity than the one the
    /// conversation began with. What the conversation may do becomes less when the policy did, and never more.
    /// </summary>
    private AiPolicy StillAllowed(AiTask task)
    {
        AiProjectSettings settings = Settings();
        AiPolicy policy = AiPolicy.Read();
        if (settings.Acknowledged is null || (task.Mode == "unsafe" && settings.UnsafeAcknowledged is null))
        {
            throw new AmpleException("AMP5451", "The risks of the AI assistant have not been acknowledged for this project on this computer.");
        }

        if (settings.Assistant != task.Identity || !policy.CodexEnabled || !policy.AllowsAssistant(task.Identity) || !policy.AllowsMode(task.Mode))
        {
            throw new AmpleException("AMP5450", "The current server policy or project identity no longer allows this assistant session.");
        }

        if ((task.Lane == "project" && settings.LinkedAccount is null) || (task.Lane == "koda" && !KodaLinked))
        {
            throw new AmpleException("AMP5452", "The Codex account of this conversation is no longer linked. Link it again in the project settings and ask again.");
        }

        string link = LinkOf(task.Lane, settings);
        task.Link ??= link;
        if (task.Link != link)
        {
            throw new AmpleException("AMP5450", "Codex was signed in again for this project after this conversation began. It stays with the sign-in it had: ask again to use the new one.");
        }

        CodexAccess now = AccessOf(task, policy);
        task.Access = task.Access?.Narrowed(now) ?? now;
        return policy;
    }

    // starts Codex for this conversation with what it may do now
    private async Task<CodexRpc> OpenAsync(AiTask task, AiPolicy policy, Action<string>? raw, CancellationToken ct)
    {
        ContextTokens[task.ContextToken] = task;
        return await ServerCodex.Host.OpenAsync(policy.CodexPath, task.Access!, task.Workspace, liveSearch: false, McpArguments(task), Made, raw, ct).ConfigureAwait(false);

        void Made(CodexRpc rpc)
        {
            task.Rpc = rpc;
            rpc.OnNotification = (method, p) => { if (task.Rpc == rpc) OnNotification(task, method, p); };
            rpc.OnServerRequest = (method, p) => ServerRequestAsync(task, method, p);
        }
    }

    /// <summary>
    /// Right before a turn: when the policy became stricter than the process of this conversation, the process is replaced by a stricter one and the thread is resumed in it.
    /// The working copy and the proposal are not touched. More being allowed changes nothing.
    /// </summary>
    private async Task<AiPolicy> RenewAsync(AiTask task, CancellationToken ct)
    {
        AiPolicy policy = StillAllowed(task);
        CodexRpc old = task.Rpc ?? throw new AmpleException("AMP5458", "The Codex session of this conversation has ended.");
        bool stricter = old.Access != task.Access;
        if (!stricter && !old.Exited) return policy;
        await old.DisposeAsync().ConfigureAwait(false);
        CodexRpc rpc = await OpenAsync(task, policy, null, ct).ConfigureAwait(false);
        task.ThreadId = await rpc.ThreadAsync("thread/resume", new JsonObject { ["threadId"] = task.ThreadId, ["cwd"] = task.Workspace }, ct).ConfigureAwait(false) ?? task.ThreadId;
        task.Add("info", stricter
            ? "The server policy became stricter: Codex was started again with less, and the conversation goes on. The proposal was kept."
            : "Codex had stopped: it was started again and the conversation goes on. The proposal was kept.");
        return policy;
    }

    /// <summary>How many tasks are before this one on the same account, for a task or a message that waits.</summary>
    private static int QueueAhead(AiTask task) => task.Status != "queued" ? 0
        : Live.Values.Count(x => x != task && x.Key == task.Key && (task.FollowUp is not null || x.Created < task.Created)
            && x.Status is "queued" or "preparing" or "running" or "waiting-approval" or "validating");

    // a turn AMPLE starts itself to repair the result: when it is not allowed any more, the proposal is shown as it is instead of being lost
    private async Task<string> RepairTurnAsync(AiTask task, string text)
    {
        try
        {
            await RenewAsync(task, task.Cancel.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is AmpleException or TimeoutException or IOException or System.ComponentModel.Win32Exception)
        {
            task.AccessStopped = true;
            task.Add("warn", "Codex could not be asked to repair this: " + ex.Message + " The proposal is shown as it is.");
            return string.Empty;
        }

        return await TurnAsync(task, text).ConfigureAwait(false);
    }

    // the turn that ran lost something it was started with: Codex is stopped, what it made stays in the working copy
    private static void StoppedByPolicy(AiTask task)
    {
        task.AccessStopped = true;
        CodexAccess now = AccessOf(task, AiPolicy.Read());
        task.Access = task.Access?.Narrowed(now) ?? now;
        foreach (AiApproval ask in task.Approvals.Values.Where(a => a.Answered is null)) ask.Decision.TrySetResult("cancel");
        task.Add("warn", "The server policy no longer allows the tools or the access this turn was using, so Codex was stopped. What it made so far is kept as the proposal. "
            + "Your next message goes on with the conversation, without them.");
    }

    // ---- messages and the turns they start ----

    /// <summary>
    /// Takes a message: it steers the turn that runs, or it is kept. A kept message starts a new turn at once when nothing is going on; else the turn that is waiting, or the
    /// one that is just ending, takes it along. The decision and the change of the status are one step, so two messages never start two turns.
    /// </summary>
    private void Take(AiTask task, string text, bool keep = false)
    {
        bool steer = false, start = false;
        lock (task.QueuedMessages)
        {
            if (!keep && task.TurnActive && task.TurnId.Length > 0 && task.Status is "running" or "waiting-approval") steer = true;
            else
            {
                task.QueuedMessages.Add(text);
                start = Claim(task);
            }
        }

        if (steer) _ = Task.Run(() => SteerAsync(task, text));   // fire-and-forget-ok: it ends in a line of the conversation or in a kept message
        else if (start) _ = Task.Run(() => FollowUpAsync(task));   // fire-and-forget-ok: it ends in a status and a line of the conversation
        else task.Add("info", "Codex is not working on a turn right now. Your message is kept and goes to Codex as soon as it can take it.");
        sessionStore.SaveTask(task);   // a restart before delivery keeps the message (issue 224)
        sessionStore.UpdateTask(task);
    }

    // under the lock of the messages: a conversation that is ready becomes one that waits for its turn
    private static bool Claim(AiTask task)
    {
        if (task.QueuedMessages.Count == 0 || task.Applied || task.Rpc is null || !task.TryMove("ready", "queued")) return false;
        task.FollowUp = CancellationTokenSource.CreateLinkedTokenSource(task.Cancel.Token);
        return true;
    }

    /// <summary>Sends the messages that arrived while AMPLE was checking and building, as one new turn, now that the proposal is ready.</summary>
    private void DeliverQueuedMessages(AiTask task)
    {
        task.PostTurn = false;
        bool start;
        lock (task.QueuedMessages) start = Claim(task);
        if (start) _ = Task.Run(() => FollowUpAsync(task));   // fire-and-forget-ok: it ends in a status and a line of the conversation
    }

    private static string TakeKept(AiTask task)
    {
        lock (task.QueuedMessages)
        {
            string all = string.Join("\n\n", task.QueuedMessages);
            task.QueuedMessages.Clear();
            return all;
        }
    }

    private async Task SteerAsync(AiTask task, string text)
    {
        string turn = task.TurnId;
        TaskCompletionSource<string>? done = task.TurnDone;
        JsonArray input = InputOf(task, text);
        string[] pictures = [.. input.Where(i => i?["path"] is not null).Select(i => i!["path"]!.GetValue<string>())];
        try
        {
            JsonObject steer = new() { ["threadId"] = task.ThreadId, ["expectedTurnId"] = turn, ["input"] = input };
            await task.Rpc!.RequestAsync("turn/steer", steer, TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
        }
        catch (AmpleException ex) when (ex.DiagnosticCode == "AMP5454" && task.Status is not ("cancelled" or "failed" or "rejected"))
        {
            // Codex refused it: the turn ended just now. A new turn starts only through the wait for the account, like every other turn
            task.Add("info", "Codex was between two turns: your message is kept and starts the next one.");
            lock (task.PendingImages) task.PendingImages.AddRange(pictures);
            Take(task, text, keep: true);
            // a turn that is gone without a word would leave the task waiting: when its end does not come, it counts as ended
            if (ex.Message.Contains("no active turn", StringComparison.OrdinalIgnoreCase) && done is not null)
            {
                await Task.WhenAny(done.Task, Task.Delay(LostTurn)).ConfigureAwait(false);
                if (task.TurnId == turn) done.TrySetResult(string.Empty);
            }
        }
        catch (Exception ex) when (ex is AmpleException or TimeoutException or IOException)
        {
            task.Add("warn", "Codex could not take the message while it works: " + ex.Message);
        }
    }

    /// <summary>How long the end of a turn that Codex no longer knows may still come in.</summary>
    internal TimeSpan LostTurn { get; set; } = TimeSpan.FromSeconds(10);

    // a turn on a conversation that was ready: waits for the account, looks at the policy again, and takes every message that came in until then
    private async Task FollowUpAsync(AiTask task)
    {
        CancellationTokenSource own = task.FollowUp!;
        Live[task.Id] = task;
        try
        {
            using IDisposable account = await AccountAsync(
                task, own.Token, () => task.Add("info", "Another task uses this Codex account: your message waits until it is done.")).ConfigureAwait(false);
            if (!task.TryMove("queued", "preparing")) return;   // rejected or ended while it waited
            await RenewAsync(task, own.Token).ConfigureAwait(false);
            own.Token.ThrowIfCancellationRequested();
            if (!task.TryMove("preparing", "running"))
            {
                EndSession(task);   // rejected while Codex was started again
                return;
            }

            task.FollowUp = null;
            await FollowUpTurnAsync(task).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!task.Cancel.IsCancellationRequested)
        {
            BackToReady(task, "info", "Stopped before Codex began: what you wrote was not sent. The proposal is as it was.");
        }
        catch (Exception ex) when (ex is AmpleException or TimeoutException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            BackToReady(task, "error", "Your message was not sent: " + ex.Message + " The proposal is as it was.");
        }
        finally
        {
            if (task.FollowUp == own) task.FollowUp = null;   // the end of this turn can have started the next one
            own.Dispose();
            if (task.Status is not ("queued" or "preparing" or "running" or "waiting-approval" or "validating")) Live.TryRemove(task.Id, out AiTask? _);
        }
    }

    private void BackToReady(AiTask task, string kind, string text)
    {
        lock (task.QueuedMessages)   // one step: a message that comes now is either taken back too, or starts a new wait
        {
            if (!task.TryMove("queued", "ready") && !task.TryMove("preparing", "ready")) return;
            _ = TakeKept(task);
        }

        task.Add(kind, text);
        if (task.Archived) EndSession(task);
        sessionStore.SaveTask(task);
        sessionStore.UpdateTask(task);
        ScheduleExpiry(task);
    }

    private async Task FollowUpTurnAsync(AiTask task)
    {
        task.BuildStatus = "none";
        task.SkipBuildRequested = false;
        task.SkipBuildReason = string.Empty;
        task.Thought = string.Empty;
        try
        {
            string asked = TakeKept(task);
            sessionStore.SaveTask(task);   // handed over: a restart does not send it again
            sessionStore.UpdateTask(task);
            string failure = await TurnAsync(task, "The user looks at your proposal as it is now (the files in ./project) and asks: " + asked).ConfigureAwait(false);
            if (failure.Length == 0) failure = await RepairAsync(task).ConfigureAwait(false);
            if (failure.Length > 0) throw new AmpleException("AMP5453", "Codex stopped: " + failure);
            task.Summary = Tidy(task, task.MessageText.ToString().Trim());
            RecordAssistantReply(task);
            await BuildProposalAsync(task).ConfigureAwait(false);
            RecordChanges(task);
            sessionStore.SaveTask(task);
            sessionStore.UpdateTask(task);
            ScheduleExpiry(task);
            DeliverQueuedMessages(task);
        }
        catch (OperationCanceledException)
        {
            task.Status = "cancelled";
            EndSession(task);
            sessionStore.SaveTask(task);
            sessionStore.UpdateTask(task);
        }
        catch (Exception ex) when (ex is AmpleException or TimeoutException or IOException or UnauthorizedAccessException)
        {
            task.Status = "failed";
            task.Error = ex.Message;
            task.Add("error", ex.Message);
            EndSession(task);
            sessionStore.SaveTask(task);
            sessionStore.UpdateTask(task);
        }
    }

    // a message that waits for its turn is taken back; the conversation and its proposal stay
    private static bool Withdraw(AiTask task)
    {
        if (task.Status is not ("queued" or "preparing") || task.FollowUp is not { } waiting) return false;
        try { waiting.Cancel(); }
        catch (ObjectDisposedException) { return false; }
        return true;
    }
}
