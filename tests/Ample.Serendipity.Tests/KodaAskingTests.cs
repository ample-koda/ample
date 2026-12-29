namespace Ample.Serendipity.Tests;

/// <summary>A question to Koda from the first word to the end of the conversation (plan/koda, KP-20 to KP-37), with a stand-in that answers when the test says so.</summary>
public sealed class KodaAskingTests
{
    private static readonly KodaSubject Song = new("song.amplet", string.Empty, string.Empty);

    private static AssistantTask Task(string id, string status, string answer = "", IReadOnlyList<AssistantChange>? changes = null, IReadOnlyList<AssistantApproval>? asks = null) =>
        new(id, status, "prompt", string.Empty, answer, string.Empty, status is "ready" or "running", [], changes ?? [], asks ?? [], 0);

    internal static AssistantChange Change(string path) => new(path, "modified", 1, 0, "+x", "x", "hash");

    private static (KodaLayer Koda, Stand Way) Made(string risk = KodaRisk.Safe)
    {
        Stand way = new();
        KodaLayer koda = new() { Backend = way, Subject = () => Song, ProjectRoot = () => System.IO.Path.GetTempPath() };
        koda.SetRisk(risk);
        koda.SetShown(true);
        koda.Open();
        return (koda, way);
    }

    // the shared thread of the checks has no context of its own: what comes after an await must land on it, as in the Studio
    private static void OnTheWindow(Action check) => WpfThread.Run(() =>
    {
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try { check(); }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    });

    private static void Wait(System.Threading.Tasks.Task task)
    {
        WpfThread.PumpUntil(() => task.IsCompleted, leastMs: 0);
        task.GetAwaiter().GetResult();
    }

    private static System.Threading.Tasks.Task Say(KodaLayer koda, string text)
    {
        koda.QuestionText = text;
        return koda.SendAsync();
    }

    private static void Answered(KodaLayer koda, Stand way, AssistantTask task)
    {
        way.Now = task;
        Wait(koda.PollAsync());
    }

    [Fact]
    public void The_bubble_shows_the_question_and_the_last_steps_while_Koda_works() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        Wait(Say(koda, "make it a cowboy song"));
        Assert.Contains("make it a cowboy song", koda.WorkSays.Asked, StringComparison.Ordinal);
        Assert.Contains("Reads the question", koda.WorkSays.Steps, StringComparison.Ordinal);
        Assert.StartsWith("0:0", koda.WorkSays.Time, StringComparison.Ordinal);
        way.Now = Task("t1", "running") with
        {
            Lines = [new(1, "tool", "ample_check: running"), new(2, "thinking", "A slower **shuffle**"), new(3, "tool", "ample_edit: running"), new(4, "tool", "ample_build: running")],
        };
        Wait(koda.PollAsync());
        Assert.Equal("✓ A slower shuffle\n✓ Changes the song\n› Builds the song", koda.WorkSays.Steps);
        Answered(koda, way, Task("t1", "ready", "yes"));
        Assert.False(koda.WorkShown);
        Assert.Equal("yes", koda.AnswerShown);
    });

    [Fact]
    public void After_a_change_that_was_taken_over_at_once_Koda_can_be_asked_again() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made(KodaRisk.Unsafe);
        way.EndsWhenAccepted = true;
        Wait(Say(koda, "add three singers"));
        Answered(koda, way, Task("t1", "ready", "Three singers added.", [Change("song.amplet")]));
        Assert.Equal(["t1"], way.Accepted);
        Wait(Say(koda, "I hear no singing"));
        Assert.Empty(way.Messages);
        Assert.Equal(2, way.Started.Count);
        Assert.Contains("Three singers added.", way.Started[1].Prompt, StringComparison.Ordinal);   // it knows what it did
        Assert.True(koda.Busy);
    });

    [Fact]
    public void A_question_while_Koda_works_stays_in_the_box() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        Wait(Say(koda, "first"));
        Assert.True(koda.WorkShown);   // with Stop
        Wait(Say(koda, "second"));
        Assert.Equal("second", koda.QuestionText);
        Assert.Single(way.Started);
        Assert.Contains("still busy", koda.AnswerShown, StringComparison.Ordinal);

        Answered(koda, way, Task("t1", "ready", "yes"));
        Assert.False(koda.WorkShown);
        Assert.Equal("yes", koda.AnswerShown);
        koda.SetShown(false);
    });

    [Fact]
    public void A_question_names_every_thing_Koda_looks_at_and_the_chips_show_the_same() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        koda.Subject = () => KodaSubject.Of("song.amplet", [KodaItems.Block("bass", "synth"), KodaItems.Block("hall", "reverb")], pointed: true);
        Wait(Say(koda, "do they fit?"));
        Assert.Contains("1. The user is looking at the block bass", way.Started[0].Prompt, StringComparison.Ordinal);
        Assert.Contains("2. The user is looking at the block hall", way.Started[0].Prompt, StringComparison.Ordinal);
        Assert.Equal(["bass", "hall"], koda.LookChips);
        koda.SetShown(false);
    });

    [Fact]
    public void Every_question_has_the_facts_of_that_moment() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        string facts = "\n(it is silent)";
        koda.Facts = () => facts;
        Wait(Say(koda, "first"));
        Assert.Contains("(it is silent)", way.Started[0].Prompt, StringComparison.Ordinal);
        Answered(koda, way, Task("t1", "ready", "# Too loud\nTurn it down.\n\nBecause of the kick."));
        Assert.Equal("Turn it down.", koda.AnswerShown);
        facts = "\n(it plays)";
        Wait(Say(koda, "and now?"));
        Assert.Contains("(it plays)", way.Messages[0].Text, StringComparison.Ordinal);
        koda.SetShown(false);
    });

    [Fact]
    public void A_late_check_of_an_older_draft_does_not_stand_under_the_newer_one() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        using ManualResetEventSlim hold = new();
        koda.Check = changes =>
        {
            if (changes[0].Path == "old.amplet") hold.Wait(TimeSpan.FromSeconds(30));
            return new KodaCheck("checked " + changes[0].Path, true);
        };
        Wait(Say(koda, "change it"));
        Answered(koda, way, Task("t1", "ready", "old", [Change("old.amplet")]));
        System.Threading.Tasks.Task late = koda.Checking;
        Answered(koda, way, Task("t1", "ready", "new", [Change("new.amplet")]) with { Summary = "new\n\nand why" });
        Assert.Equal("and why", koda.DetailsShown);   // a draft has no button for it
        Wait(koda.Checking);
        Assert.Equal("checked new.amplet", koda.CheckShown);
        hold.Set();
        Wait(late);
        Assert.Equal("checked new.amplet", koda.CheckShown);
        koda.SetShown(false);
    });

    [Fact]
    public void Two_quick_presses_start_one_task() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        way.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        System.Threading.Tasks.Task first = Say(koda, "first");
        Wait(Say(koda, "again"));
        Assert.Equal("again", koda.QuestionText);
        way.Hold.SetResult();
        Wait(first);
        Assert.Single(way.Started);
        Answered(koda, way, Task("t1", "ready", "yes"));   // the first one is still followed
        Assert.Equal("yes", koda.AnswerShown);
        koda.SetShown(false);
    });

    [Fact]
    public void A_question_that_did_not_start_is_back_in_the_box() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        way.Refuse = "not signed in";
        Wait(Say(koda, "a long question"));
        Assert.Equal("a long question", koda.QuestionText);
        Assert.Equal("not signed in", koda.AnswerShown);
        Assert.False(koda.Busy);
        koda.SetShown(false);
    });

    [Fact]
    public void A_failure_nobody_expected_is_shown_and_Koda_can_be_asked_again() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        way.Broken = true;
        koda.AskAbout(Song, "what is this", changes: false);
        WpfThread.PumpUntil(() => !koda.Busy, leastMs: 0);
        Assert.Contains("broken", koda.AnswerShown, StringComparison.Ordinal);
        way.Broken = false;
        Wait(Say(koda, "again"));
        Assert.Single(way.Started);
        koda.SetShown(false);
    });

    [Fact]
    public void A_question_for_permission_is_shown_and_only_the_person_answers_it() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        Wait(Say(koda, "run it"));
        AssistantApproval ask = new("a1", "command", "dir", string.Empty, false);
        Answered(koda, way, Task("t1", "waiting-approval", asks: [ask]));
        Assert.Equal(1, koda.ApprovalsShown);
        Answered(koda, way, Task("t1", "waiting-approval", asks: [ask]));
        Assert.Empty(way.Answers);   // Koda never answers it
        way.Now = Task("t1", "running");
        Wait(koda.AnswerAsync("a1", "decline"));
        Assert.Equal(("a1", "decline"), Assert.Single(way.Answers));
        Assert.Equal(0, koda.ApprovalsShown);
        koda.SetShown(false);
    });

    [Fact]
    public void Stop_also_stops_a_question_that_is_still_starting() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        way.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        System.Threading.Tasks.Task first = Say(koda, "first");
        Wait(koda.StopAsync());
        Assert.Empty(way.Stopped);
        way.Hold.SetResult();
        Wait(first);
        Assert.Equal("t1", Assert.Single(way.Stopped));
        Assert.False(koda.Busy);
        Assert.Contains("Stopped", koda.AnswerShown, StringComparison.Ordinal);
        koda.SetShown(false);
    });

    [Fact]
    public void Koda_goes_on_with_the_work_after_it_was_hidden() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        Wait(Say(koda, "first"));
        koda.SetShown(false);
        way.Now = Task("t1", "ready", "done while you were away");
        koda.SetShown(true);
        WpfThread.PumpUntil(() => !koda.Busy, leastMs: 0);   // its own timer looks again
        Assert.Equal("done while you were away", koda.AnswerShown);
        koda.SetShown(false);
    });

    [Fact]
    public void An_answer_for_another_project_never_lands_in_this_one() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand old) = Made(KodaRisk.Unsafe);
        List<AssistantAccepted> applied = [];
        koda.Applied += applied.Add;
        Wait(Say(koda, "change it"));
        old.HoldGet = new(TaskCreationOptions.RunContinuationsAsynchronously);
        old.Now = Task("t1", "ready", "changed", [Change("song.amplet")]);
        System.Threading.Tasks.Task late = koda.PollAsync();
        Stand next = new();
        koda.Backend = next;   // another project was opened
        old.HoldGet.SetResult();
        Wait(late);
        Assert.Empty(old.Accepted);
        Assert.Empty(applied);
        Assert.Equal(string.Empty, koda.AnswerShown);
        Assert.False(koda.Busy);

        Wait(Say(koda, "here"));   // and the start of the old one is not waited for either
        Assert.DoesNotContain("change it", Assert.Single(next.Started).Prompt, StringComparison.Ordinal);
        koda.SetShown(false);
    });

    [Fact]
    public void A_start_that_ends_in_another_project_does_not_become_the_task_of_this_one() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand old) = Made();
        old.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        System.Threading.Tasks.Task first = Say(koda, "first");
        koda.Backend = new Stand();
        old.Hold.SetResult();
        Wait(first);
        Assert.False(koda.Busy);
        Assert.False(koda.WorkShown);
        koda.SetShown(false);
    });

    [Fact]
    public void The_next_question_goes_on_in_the_same_conversation_with_the_open_files_of_then() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        string text = "tempo 90";
        koda.Editors = () => [new AssistantEditor("song.amplet", text, true)];
        Wait(Say(koda, "why is it slow"));
        Answered(koda, way, Task("t1", "ready", "tempo 90 is slow"));
        text = "tempo 140";
        Wait(Say(koda, "and now"));
        Assert.Single(way.Started);
        (string id, string message, IReadOnlyList<AssistantEditor>? editors) = Assert.Single(way.Messages);
        Assert.Equal("t1", id);
        Assert.StartsWith("and now", message, StringComparison.Ordinal);
        Assert.Equal("tempo 140", Assert.Single(editors!).Text);
        Answered(koda, way, Task("t1", "ready", "better"));
        Assert.True(koda.ConversationShown);

        koda.NewConversation();
        Assert.Equal("t1", Assert.Single(way.Rejected));
        Assert.False(koda.ConversationShown);
        Wait(Say(koda, "fresh"));
        Assert.DoesNotContain("slow", way.Started[1].Prompt, StringComparison.Ordinal);
        koda.SetShown(false);
    });

    [Fact]
    public void An_answer_can_be_done_with_one_press() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        Assert.False(koda.DoOffered);
        Wait(Say(koda, "put a nice beat here"));
        Assert.False(koda.DoOffered);   // not while Koda works
        Answered(koda, way, Task("t1", "ready", "try x...x..."));
        Assert.True(koda.DoOffered);
        koda.AskForDraft();   // Do this… with an empty box is the same
        WpfThread.PumpUntil(() => way.Started.Count == 2, leastMs: 0);
        Assert.Equal(["explain", "do"], way.Started.Select(s => s.Kind));
        Assert.Contains("Do it: put a nice beat here", way.Started[1].Prompt, StringComparison.Ordinal);
        Assert.Contains("try x...x...", way.Started[1].Prompt, StringComparison.Ordinal);
        Assert.False(koda.DoOffered);
        koda.SetShown(false);
    });

    [Fact]
    public void An_explanation_never_gets_more_rights_but_what_was_said_goes_along_to_a_draft() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        Wait(Say(koda, "why is it dull"));
        Answered(koda, way, Task("t1", "ready", "the filter is closed"));
        koda.QuestionText = "open it then";
        koda.AskForDraft();
        WpfThread.PumpUntil(() => way.Started.Count == 2, leastMs: 0);
        Assert.Equal(["explain", "do"], way.Started.Select(s => s.Kind));
        Assert.Contains("the filter is closed", way.Started[1].Prompt, StringComparison.Ordinal);
        Assert.Empty(way.Messages);
        koda.SetShown(false);
    });

    [Fact]
    public void A_closed_bubble_keeps_a_draft_and_lets_an_idle_conversation_go() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        Wait(Say(koda, "do it"));
        Answered(koda, way, Task("t1", "ready", "a draft", [Change("song.amplet")]));
        Assert.NotNull(koda.Draft);
        koda.SetMuted(true);   // closes the bubble
        koda.LetGoWhenIdle();
        Assert.NotNull(koda.Draft);
        Assert.Empty(way.Rejected);

        koda.AnswerDraft("no");
        WpfThread.PumpUntil(() => way.Rejected.Count == 1, leastMs: 0);
        koda.LetGoWhenIdle();
        Assert.False(koda.ConversationShown);
        koda.SetShown(false);
    });

    [Fact]
    public void One_yes_takes_a_draft_over_once_and_the_rest_stays_proposed() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        int applied = 0;
        koda.Applied += _ => applied++;
        Wait(Say(koda, "do it"));
        Answered(koda, way, Task("t1", "ready", "a draft", [Change("a.amplet"), Change("b.amplet")]));
        way.HoldAccept = new(TaskCreationOptions.RunContinuationsAsynchronously);
        System.Threading.Tasks.Task yes = koda.KeepDraftAsync();
        Wait(koda.KeepDraftAsync());   // a second press
        way.Now = Task("t1", "ready", "a draft", [Change("b.amplet")]);   // one of the two was refused
        way.HoldAccept.SetResult();
        Wait(yes);
        Assert.Single(way.Accepted);
        Assert.Equal(1, applied);
        Assert.Equal("b.amplet", Assert.Single(koda.Draft!.Changes).Path);
        koda.SetShown(false);
    });

    [Fact]
    public void A_remark_that_does_not_arrive_leaves_the_draft() => OnTheWindow(() =>
    {
        (KodaLayer koda, Stand way) = Made();
        Wait(Say(koda, "do it"));
        Answered(koda, way, Task("t1", "ready", "a draft", [Change("a.amplet")]));
        way.Refuse = "no connection";
        Wait(Say(koda, "a bit less"));
        Assert.NotNull(koda.Draft);
        Assert.Equal("no connection", koda.AnswerShown);
        Assert.Equal("a bit less", koda.QuestionText);
        Assert.Empty(way.Rejected);
        koda.SetShown(false);
    });

    // answers when the test says so; every call is kept
    internal class Stand : IAssistantBackend
    {
        public AssistantTask Now { get; set; } = Task("t1", "running");

        public string? Refuse { get; set; }

        public bool EndsWhenAccepted { get; set; }

        public bool Broken { get; set; }

        public TaskCompletionSource? Hold { get; set; }

        public TaskCompletionSource? HoldGet { get; set; }

        public TaskCompletionSource? HoldAccept { get; set; }

        public List<AssistantRequest> Started { get; } = [];

        public List<(string Id, string Text, IReadOnlyList<AssistantEditor>? Editors)> Messages { get; } = [];

        public List<(string Id, string Decision)> Answers { get; } = [];

        public List<string> Stopped { get; } = [];

        public List<string> Rejected { get; } = [];

        public List<string> Accepted { get; } = [];

        public string Id => "stand";

        public string Title => "Stand-in";

        public Task<AssistantStatus> StatusAsync(CancellationToken cancellationToken) => throw new AssistantException("not asked");

        public async Task<AssistantTask> StartAsync(AssistantRequest request, CancellationToken cancellationToken)
        {
            if (Hold is { } hold) await hold.Task;
            if (Refuse is { } why) throw new AssistantException(why);
            if (Broken) throw new InvalidOperationException("broken");
            Started.Add(request);
            return Now = Task("t" + Started.Count, "running");
        }

        public async Task<AssistantTask> GetAsync(string id, long since, CancellationToken cancellationToken)
        {
            AssistantTask now = Now;
            if (HoldGet is { } hold) await hold.Task;
            return now;
        }

        public Task<AssistantTask> MessageAsync(string id, string text, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null, AssistantSaid? said = null)
        {
            if (Refuse is { } why) throw new AssistantException(why);
            if (Now.Status == "accepted") throw new AssistantException("The assistant cannot take a message now.");
            Messages.Add((id, text, editors));
            return System.Threading.Tasks.Task.FromResult(Now = Task(id, "running"));
        }

        public Task<AssistantTask> AnswerAsync(string id, string approval, string decision, CancellationToken cancellationToken)
        {
            Answers.Add((approval, decision));
            return System.Threading.Tasks.Task.FromResult(Now);
        }

        public Task<AssistantTask> StopAsync(string id, CancellationToken cancellationToken)
        {
            Stopped.Add(id);
            return System.Threading.Tasks.Task.FromResult(Now = Task(id, "cancelled"));
        }

        public async Task<AssistantAccepted> AcceptAsync(
            string id, IReadOnlyList<AssistantChange> shown, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null)
        {
            Accepted.Add(id);
            if (HoldAccept is { } hold) await hold.Task;
            if (EndsWhenAccepted) Now = Task(id, "accepted");   // as the real ones
            return new AssistantAccepted([shown[0].Path], "Taken over.");
        }

        public Task<AssistantTask> RejectAsync(string id, CancellationToken cancellationToken)
        {
            lock (Rejected) Rejected.Add(id);
            return System.Threading.Tasks.Task.FromResult(Task(id, "rejected"));
        }
    }
}
