using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// A question to Koda from the first word to the end of the conversation (plan/koda K3 and K4). One question at a time; what the person wrote is never lost; a
/// question of the assistant for permission is shown and never answered by Koda; a next question goes on in the same conversation, with the open files as they
/// are then. What was started for another project never comes into the bubble of this one.
/// </summary>
public sealed partial class KodaLayer
{
    /// <summary>How long a conversation of a closed bubble can go on (as on the web).</summary>
    public static readonly TimeSpan HangsOn = TimeSpan.FromMinutes(5);

    private const string Looking = "One moment, I am looking…";
    private const string MoreOfIt = "Tell me more about the same, in a few short sentences.";
    private const int MostTalk = 6000;

    private readonly StackPanel askingPanel = new() { Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed };
    private readonly StackPanel approvalPanel = new();
    private readonly TextBlock askedText = new() { Foreground = TextBrush, FontFamily = UiFont, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock stepsText = new() { Foreground = MutedBrush, FontFamily = UiFont, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock timeText = new() { Foreground = MutedBrush, FontFamily = UiFont, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 4) };
    private readonly DispatcherTimer workClock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<string> steps = [];
    private long workSince;
    private readonly WrapPanel conversationPanel = new() { Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer letGo = new() { Interval = HangsOn };
    private IAssistantBackend? way;
    private int era;   // goes up with another assistant or project: whatever was started before it is not of this bubble any more
    private bool starting;
    private bool stopAsked;   // Stop, before the assistant had an id to stop
    private bool deciding;
    private string talk = string.Empty;   // what was said, for when the next question needs a conversation with other rights
    private string talkKind = string.Empty;
    private string talkId = string.Empty;   // the conversation in the list of the Assistant panel, also after its task ended
    private string talkFrom = string.Empty;   // the conversation the next one goes on with
    private string shownApprovals = string.Empty;

    /// <summary>Gets or sets the way to the assistant. Another one (another project, another assistant) ends the conversation: its copy belongs to the old one.</summary>
    public IAssistantBackend? Backend
    {
        get => way;
        set
        {
            if (ReferenceEquals(way, value)) return;
            era++;
            starting = applying = deciding = polling = false;
            liveChange = null;
            NewConversation();
            way = value;
        }
    }

    /// <summary>Gets whether a question is on its way or being worked on.</summary>
    public bool Busy => starting || applying || task is { Active: true };

    internal string QuestionText { get => question.Text; set => question.Text = value; }

    internal string AnswerShown => answerText.Text;

    /// <summary>Gets whether the answer is to be seen (for a test).</summary>
    internal bool AnswerVisible => answerText.Visibility == Visibility.Visible;

    /// <summary>Gets the title above the answer, or empty when it is not shown (for a test).</summary>
    internal string TitleShown => titleText.Visibility == Visibility.Visible ? titleText.Text : string.Empty;

    /// <summary>Leaves the bubble as a question that was cleared does (for a test).</summary>
    internal void HideAnswerForTest()
    {
        ClearAnswer();
        ShowWork();
    }

    internal bool WorkShown => askingPanel.Visibility == Visibility.Visible;

    /// <summary>Gets the question, the steps and the time as the bubble shows them while Koda works.</summary>
    internal (string Asked, string Steps, string Time) WorkSays => (askedText.Text, stepsText.Text, timeText.Text);

    internal int ApprovalsShown => approvalPanel.Children.Count;

    internal bool ConversationShown => conversationPanel.Visibility == Visibility.Visible;

    /// <summary>Asks what is in the box.</summary>
    internal async System.Threading.Tasks.Task SendAsync()
    {
        string text = question.Text.Trim();
        if (text.Length == 0) return;
        if (Busy || deciding)
        {
            doNext = false;
            answerText.Text = "I am still busy with the one before. Your question stays here: send it when I am done, or press Stop.";
            return;
        }

        question.Clear();
        if (draft is not null || remarkFor is not null)
        {
            await RemarkAsync(remarkFor ?? draft!.Id, text);   // "Not quite", a choice, or simply something said about the draft that waits
            return;
        }

        await AskAsync(text);
    }

    /// <summary>Stops what Koda does; nothing in the project changes.</summary>
    internal async System.Threading.Tasks.Task StopAsync()
    {
        if (starting) stopAsked = true;   // it is stopped as soon as it has a name
        if (way is not { } backend || task is not { Active: true } current) return;
        int mine = era;
        try
        {
            AssistantTask stopped = await System.Threading.Tasks.Task.Run(() => backend.StopAsync(current.Id, CancellationToken.None));
            if (mine != era || task?.Id != current.Id) return;
            task = stopped;
            timer.Stop();
            ShowWork();
            if (OfferDraft(stopped)) return;   // only a message was taken back: the draft of before is still there
            answerText.Text = "Stopped. Nothing in the project changed.";
            face.Emotion = KodaEmotion.Rest;
            ShowConversation();
        }
        catch (AssistantException exception)
        {
            if (mine == era) Trouble(exception.Message);
        }
    }

    /// <summary>Looks how far the assistant is.</summary>
    internal async System.Threading.Tasks.Task PollAsync()
    {
        if (polling || way is not { } backend || task is not { } current) return;
        int mine = era;
        polling = true;
        try
        {
            long since = seen;
            AssistantTask next = await System.Threading.Tasks.Task.Run(() => backend.GetAsync(current.Id, since, CancellationToken.None));
            if (mine != era || task?.Id != current.Id) return;   // another project or a new conversation in the meantime
            foreach (AssistantLine line in next.Lines.Where(l => l.Seq > seen))
            {
                if (line.Kind is "tool" or "command" or "assistant") WorkLine?.Invoke(line.Text);
                if (KodaWork.Step(line) is { } step && (steps.Count == 0 || steps[^1] != step)) steps.Add(step);
            }

            if (next.Lines.Count > 0) seen = Math.Max(seen, next.Lines[^1].Seq);
            task = next;
            face.Emotion = KodaMood.For(next, false);
            ShowWork();
            if (next.Active) return;
            timer.Stop();
            await EndedAsync(next);
        }
        catch (AssistantException exception)
        {
            if (mine != era) return;
            timer.Stop();
            Fail(exception.Message);
        }
        finally
        {
            if (mine == era) polling = false;
        }
    }

    /// <summary>Ends the conversation: the next question starts a new one. A draft that waits is thrown away with it; the project does not change.</summary>
    internal void NewConversation()
    {
        letGo.Stop();
        timer.Stop();
        if (task is { } old && way is { } backend) _ = EndAsync(backend, old.Id);   // the question lets go of its copy and of its process
        if (draft is not null || draftPanel.Visibility == Visibility.Visible) HideDraft(keepTask: false);
        task = null;
        remarkFor = null;
        doNext = stopAsked = false;
        seen = 0;
        said = talk = talkKind = talkId = talkFrom = string.Empty;
        choicePanel.Visibility = Visibility.Collapsed;
        ClearAnswer();
        ShowWork();
        ShowConversation();
        UpdatePill();
    }

    /// <summary>The bubble is closed for a while: a conversation that nobody went on with ends (a draft and work in progress stay).</summary>
    internal void LetGoWhenIdle()
    {
        letGo.Stop();
        if (bubble.Visibility != Visibility.Visible && draft is null && !Busy) NewConversation();
    }

    private void InitAsking()
    {
        letGo.Tick += (_, _) => LetGoWhenIdle();
        Button stop = Chip("Stop", "Stop Koda: nothing in the project changes", () => Follow(StopAsync()));
        stop.HorizontalAlignment = HorizontalAlignment.Left;
        workClock.Tick += (_, _) => ShowSteps();
        Unloaded += (_, _) => workClock.Stop();
        System.Windows.Automation.AutomationProperties.SetName(askedText, "What you asked");
        System.Windows.Automation.AutomationProperties.SetName(stepsText, "What Koda does");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(stepsText, System.Windows.Automation.AutomationLiveSetting.Polite);
        StackPanel below = new() { Orientation = Orientation.Horizontal };
        below.Children.Add(stop);
        below.Children.Add(timeText);
        askingPanel.Children.Add(askedText);
        askingPanel.Children.Add(stepsText);
        askingPanel.Children.Add(approvalPanel);
        askingPanel.Children.Add(below);
        Button fresh = Chip("New conversation", "Koda forgets what was said; the next question starts from the beginning", NewConversation);
        conversationPanel.Children.Add(fresh);
        openChip = Chip("Open in Assistant", "Shows this conversation in the Assistant panel", OpenNowInAssistant);
        conversationPanel.Children.Add(openChip);
    }

    // the bubble opens or closes: a conversation hangs on for a while after it was closed
    private void ConversationOpened(bool open)
    {
        letGo.Stop();
        if (!open && (task is not null || talk.Length > 0)) letGo.Start();
        if (open) ShowConversation();
    }

    private void ShowWork()
    {
        EnsurePanels();
        bool works = starting || task is { Active: true };
        askingPanel.Visibility = works ? Visibility.Visible : Visibility.Collapsed;
        if (works && answerText.Text == Looking) answerText.Text = string.Empty;   // the steps say more
        answerText.Visibility = answerText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (works) workClock.Start();
        else workClock.Stop();
        ShowSteps();
        ShowApprovals(task is { Active: true } ? task.Approvals : []);
    }

    // the last steps, the newest one at the bottom with its mark, and the time since the question
    private void ShowSteps()
    {
        if (steps.Count > KodaWork.MostSteps) steps.RemoveRange(0, steps.Count - KodaWork.MostSteps);
        string now = steps.Count == 0 ? "› Reads the question" : string.Join('\n', steps.Select((s, i) => (i == steps.Count - 1 ? "› " : "✓ ") + s));
        if (stepsText.Text != now) stepsText.Text = now;   // a screen reader says a change only
        timeText.Text = KodaWork.Time(TimeSpan.FromMilliseconds(Environment.TickCount64 - workSince));
    }

    private void ShowConversation()
    {
        conversationPanel.Visibility = !Busy && draft is null && talk.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        openChip.Visibility = talkId.Length > 0 && OpenInAssistant is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    // the assistant asks for something it may not do by itself: the person decides, and without an answer it is refused
    private void ShowApprovals(IReadOnlyList<AssistantApproval> asks)
    {
        string now = string.Join('\n', asks.Select(a => a.Id));
        if (now == shownApprovals) return;   // the buttons stay the same ones while they wait: a press is not lost to a new row
        shownApprovals = now;
        approvalPanel.Children.Clear();
        foreach (AssistantApproval ask in asks)
        {
            string id = ask.Id;
            StackPanel box = new() { Margin = new Thickness(0, 0, 0, 6) };
            box.Children.Add(Line(ask.CanProject ? "Koda asks to write outside the copy:" : $"Koda asks to run {Grammar.A(ask.Kind)}:", UiFont));
            box.Children.Add(Line(ask.Summary, new System.Windows.Media.FontFamily("Cascadia Mono, Consolas")));
            WrapPanel answers = new();
            answers.Children.Add(Chip("Allow once", "Let Koda do this once", () => Follow(AnswerAsync(id, "accept")), primary: true));
            answers.Children.Add(Chip("Allow for this task", "Let Koda do this for the rest of this task", () => Follow(AnswerAsync(id, "acceptForSession"))));
            if (ask.CanProject) answers.Children.Add(Chip("Always for this project", "Remember it; take it back with View > Assistant permissions", () => Follow(AnswerAsync(id, "acceptForProject"))));
            answers.Children.Add(Chip("Deny", "Refuse: Koda goes on without", () => Follow(AnswerAsync(id, "decline"))));
            box.Children.Add(answers);
            approvalPanel.Children.Add(box);
        }

        if (asks.Count > 0) NoteAnswer();   // at the edge Koda peeks: it waits for the person

        static TextBlock Line(string text, System.Windows.Media.FontFamily font) =>
            new() { Text = text, Foreground = TextBrush, FontFamily = font, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
    }

    internal async System.Threading.Tasks.Task AnswerAsync(string approval, string decision)
    {
        if (way is not { } backend || task is not { } current) return;
        int mine = era;
        try
        {
            AssistantTask next = await System.Threading.Tasks.Task.Run(() => backend.AnswerAsync(current.Id, approval, decision, CancellationToken.None));
            if (mine != era || task?.Id != current.Id) return;
            task = next;
            ShowWork();
            timer.Start();
        }
        catch (AssistantException exception)
        {
            if (mine == era) answerText.Text = exception.Message;   // it was answered or ran out of time: the next look shows how it stands
        }
    }

    private async System.Threading.Tasks.Task AskAsync(string text)
    {
        if (way is not { } backend)
        {
            Show(string.Empty, "There is no assistant here, so I can only tell what the documentation says: press \"What does this do?\".", string.Empty, fromDocs: false);
            if (question.Text.Length == 0 && text != MoreOfIt) question.Text = text;
            return;
        }

        KodaSubject now = SubjectNow();
        ShowSubject(now);   // the chips are what this question names
        string told = said.Length > 1500 ? said[..1500] : said;
        string prompt = now.Ask(text) + (Facts?.Invoke() ?? string.Empty)
            + (told.Length > 0 ? "\n\n(Koda already told the person, from the documentation: " + told + ")" : string.Empty);
        // draft: Koda only reads and answers; live and bare metal: Koda may change its copy, and the change is taken over at once
        string kind = NextKind();   // R3: "do" after Do this… (a draft), "koda" in live, otherwise only an answer
        AssistantTask? going = task is { CanMessage: true } && kind == talkKind && risk == askedRisk ? task : null;   // what it may do is fixed when it starts
        if (going is null && task is { } earlier) _ = EndAsync(backend, earlier.Id);
        if (going is null) task = null;
        askedRisk = risk;
        liveChange = null;
        IReadOnlyList<AssistantEditor>? open = Editors?.Invoke();   // read here: the editors belong to this thread
        string before = going is null && talk.Length > 0 ? "\n\n(What you and the person said before this, in another conversation:\n" + talk + ")" : string.Empty;
        AssistantRequest request = new(prompt + before, now.File, "file", null, kind, Editors: open, Said: new AssistantSaid(text, Looked(now), talkFrom));
        bool good = await StartedAsync(text, () => going is null
            ? backend.StartAsync(request, CancellationToken.None)
            : backend.MessageAsync(going.Id, prompt, CancellationToken.None, open, new AssistantSaid(text)));
        if (!good) return;
        if (going is null) seen = 0;
        talkKind = kind;
        talkId = task?.Id ?? talkId;
        talkFrom = string.Empty;
        said = string.Empty;   // told once
        Heard("Person: " + text);
        LookAt?.Invoke(now);
    }

    private System.Threading.Tasks.Task RemarkAsync(string id, string text)
    {
        if (way is not { } backend) return System.Threading.Tasks.Task.CompletedTask;
        remarkFor = null;
        AssistantTask? kept = draft;
        HideDraft(keepTask: false);
        choicePanel.Visibility = Visibility.Collapsed;
        IReadOnlyList<AssistantEditor>? open = Editors?.Invoke();
        return Go();

        async System.Threading.Tasks.Task Go()
        {
            if (await StartedAsync(text, () => backend.MessageAsync(id, text, CancellationToken.None, open), kept is null ? Looking : "One moment, I change the draft…")) Heard("Person: " + text);
            else if (kept is not null && task?.Id == kept.Id)
            {
                string why = answerText.Text;
                if (OfferDraft(kept)) answerText.Text = why;   // the remark did not arrive: the draft is still there
            }
        }
    }

    // one start at a time; false when it did not start, and then what the person wrote is back in the box
    private async System.Threading.Tasks.Task<bool> StartedAsync(string text, Func<System.Threading.Tasks.Task<AssistantTask>> start, string busy = Looking)
    {
        int mine = era;
        starting = true;
        stopAsked = false;
        workSince = Environment.TickCount64;
        steps.Clear();
        if (text != MoreOfIt) lastAsked = text;
        doButton.Visibility = Visibility.Collapsed;
        askedText.Text = "You: " + text;
        titleText.Visibility = moreText.Visibility = sourceText.Visibility = detailsButton.Visibility = undoButton.Visibility = Visibility.Collapsed;
        answerButtons.Visibility = Visibility.Collapsed;
        choicePanel.Visibility = Visibility.Collapsed;
        answerText.Foreground = TextBrush;
        answerText.Text = busy;
        face.Emotion = KodaEmotion.Thinking;
        ShowWork();
        ShowConversation();
        try
        {
            AssistantTask started = await System.Threading.Tasks.Task.Run(start);
            if (mine != era) return false;   // the assistant of the old project ends what it was asked itself
            starting = false;
            task = started;
            UpdatePill();
            face.Emotion = KodaMood.For(started, false);
            ShowWork();
            timer.Start();
            if (stopAsked) await StopAsync();
            return mine == era;
        }
        catch (AssistantException exception)
        {
            if (mine != era) return false;
            starting = false;
            Trouble(exception.Message);
            if (question.Text.Length == 0 && text != MoreOfIt) question.Text = text;
            return false;
        }
    }

    // the assistant is done: a change in live, a draft, or an answer
    private async System.Threading.Tasks.Task EndedAsync(AssistantTask next)
    {
        string answer = next.Answer.Length > 0 ? next.Answer : next.Summary;
        if (answer.Length > 0) Heard("Koda: " + answer);
        if (KodaRisk.ShouldAutoApply(askedRisk, next) && !applying)
        {
            await ApplyLiveAsync(next);
            ShowConversation();
            return;
        }

        if (OfferDraft(next)) return;   // R3: a draft waits for Yes keep it, Not quite or No
        if (next.Status == "failed")
        {
            Fail(next.Error.Length > 0 ? next.Error : "That did not work.");
            return;
        }

        NoteAnswer();
        answerText.Foreground = TextBrush;
        ShowParts(answer);
        doButton.Visibility = talkKind == "explain" && lastAsked.Length > 0 ? Visibility.Visible : Visibility.Collapsed;   // only an answer so far
        answerButtons.Visibility = Visibility.Visible;
        OfferChoices(answer);
        ShowConversation();
    }

    // the title and the short answer; the rest unfolds, so a long answer does not push the buttons away
    private void ShowParts(string answer)
    {
        KodaAnswer parts = KodaAnswer.Of(answer);
        titleText.Text = KodaWork.Plain(parts.Title);
        titleText.Visibility = parts.Title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        answerText.Text = parts.Text.Length > 0 ? parts.Text : "I have nothing to add.";
        answerText.Visibility = Visibility.Visible;
        moreText.Text = parts.More;
        moreText.Visibility = Visibility.Collapsed;
        detailsButton.Visibility = parts.More.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Heard(string line)
    {
        talk = talk.Length == 0 ? line : talk + "\n" + line;
        if (talk.Length > MostTalk) talk = "…" + talk[^MostTalk..];   // the newest part
    }

    // something did not work, but the conversation and a draft are still there
    private void Trouble(string message)
    {
        answerText.Foreground = ErrorBrush;
        answerText.Text = message;
        face.Emotion = KodaEmotion.Confused;
        ShowWork();
        ShowConversation();
        UpdatePill();
    }

    // what a button starts: a failure that nobody expected is shown in the bubble and never leaves Koda busy for good
    private async void Follow(System.Threading.Tasks.Task work)
    {
        int mine = era;
        try
        {
            await work;
        }
        catch (Exception exception)
        {
            if (mine != era) return;
            starting = deciding = false;
            Trouble("That did not work: " + exception.Message);
        }
    }

    // the task is lost; what was said goes along with the next question
    private void Fail(string message)
    {
        if (task is { } lost && way is { } backend) _ = EndAsync(backend, lost.Id);
        task = null;
        Trouble(message);
    }

    private void ClearAnswer()
    {
        titleText.Visibility = moreText.Visibility = sourceText.Visibility = detailsButton.Visibility = undoButton.Visibility = Visibility.Collapsed;
        answerText.Foreground = TextBrush;
        answerText.Text = string.Empty;
        answerButtons.Visibility = Visibility.Collapsed;
        choicePanel.Visibility = Visibility.Collapsed;
        liveChange = null;   // a closed bubble lets go of the way back (the editors' own Undo still has the old text of the files that are open)
        face.Emotion = KodaEmotion.Rest;
    }
}
