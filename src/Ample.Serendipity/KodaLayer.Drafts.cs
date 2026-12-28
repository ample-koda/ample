using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// R3 leftovers: the bubble kinds of the web (<c>app/koda-bubbles.js</c>). "Do this…" asks Koda for a draft (in draft mode Koda changes only its copy): the
/// draft bubble lists what changes, with a tick per file, and offers Yes keep it, Not quite (a remark goes on in the same conversation) and No; the window shows
/// the same draft as ghosts on the board and a bar above the source (<see cref="DraftShown"/>). An answer with numbered options shows a choice bubble.
/// </summary>
public sealed partial class KodaLayer
{
    private readonly StackPanel draftPanel = new() { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private readonly StackPanel choicePanel = new() { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private readonly HashSet<string> draftLeft = new(StringComparer.Ordinal);   // the files of the draft the person unticked
    private bool doNext;
    private string? remarkFor;   // a "Not quite" remark goes on in this conversation
    private AssistantTask? draft;
    private string draftOf = string.Empty;

    /// <summary>Raised with Koda's draft when it is ready (null when it was decided): the window shows ghosts and the bar of the source.</summary>
    public event Action<AssistantTask?>? DraftShown;

    /// <summary>Gets the draft that waits for an answer, or null.</summary>
    public AssistantTask? Draft => draft;

    /// <summary>The answer to the draft from the bar of the source: "keep", "not-quite" or "no".</summary>
    /// <param name="value">The answer.</param>
    public void AnswerDraft(string value)
    {
        switch (value)
        {
            case "keep": Follow(KeepDraftAsync()); break;
            case "not-quite": NotQuite(); break;
            case "no": Follow(DropDraftAsync()); break;
        }
    }

    // Do this…: the next question asks for a draft instead of an answer
    internal void AskForDraft()
    {
        string text = question.Text.Trim();
        if (text.Length == 0 && DoOffered)
        {
            DoAsked();
            return;
        }

        if (text.Length == 0)
        {
            question.Focus();
            answerText.Text = "Write what Koda should do, then press Do this… again.";
            return;
        }

        doNext = true;
        Follow(SendAsync());
    }

    private string lastAsked = string.Empty;   // the question of the last answer

    /// <summary>Gets whether the answer in view can be done: Koda only told something so far.</summary>
    internal bool DoOffered => doButton.Visibility == Visibility.Visible && answerButtons.Visibility == Visibility.Visible;

    // Do it: what was asked for an answer is made now, as a draft; what Koda told goes along with it
    internal void DoAsked()
    {
        if (Busy || deciding || lastAsked.Length == 0) return;
        doNext = true;
        Follow(AskAsync("Do it: " + lastAsked));
    }

    // the kind of the next request: live changes at once, a draft when asked, otherwise only an answer
    private string NextKind()
    {
        bool asked = doNext;
        doNext = false;
        return KodaRisk.IsLive(risk) ? "koda" : asked ? "do" : "explain";
    }

    // a ready proposal of a "Do this…" question: the draft bubble (only in draft mode; live takes it over at once)
    private bool OfferDraft(AssistantTask next)
    {
        if (!next.CanAccept || KodaRisk.IsLive(askedRisk)) return false;
        if (draft?.Id != next.Id && draftOf != next.Id) draftLeft.Clear();
        draftLeft.IntersectWith(next.Changes.Select(c => c.Path));   // what is left of a draft keeps its ticks
        draftOf = next.Id;
        draft = next;
        EnsurePanels();
        draftPanel.Children.Clear();
        draftPanel.Children.Add(new TextBlock { Text = "Koda's draft (nothing changed yet):", Foreground = TextBrush, Margin = new Thickness(0, 0, 0, 4) });
        foreach (AssistantChange change in next.Changes)
        {
            string path = change.Path;
            CheckBox tick = new()
            {
                Content = $"{change.Status} {path} (+{change.Added} -{change.Removed})",
                IsChecked = !draftLeft.Contains(path),
                Foreground = TextBrush,
                Margin = new Thickness(0, 1, 0, 1),
            };
            System.Windows.Automation.AutomationProperties.SetName(tick, "Keep the change of " + path);
            tick.Checked += (_, _) => draftLeft.Remove(path);
            tick.Unchecked += (_, _) => draftLeft.Add(path);
            draftPanel.Children.Add(tick);
        }

        if (Check is { } check)
        {
            TextBlock result = new() { Text = "AMPLE is checking it…", Foreground = TextBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(result, "AMPLE's check of the draft");
            System.Windows.Automation.AutomationProperties.SetLiveSetting(result, System.Windows.Automation.AutomationLiveSetting.Polite);
            draftPanel.Children.Add(result);
            Checking = CheckAsync(check, next.Changes, result);
            Follow(Checking);
        }

        StackPanel answers = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        answers.Children.Add(Chip("Yes, keep it", "Take the ticked files over (the open files show the new text; Undo brings it back)", () => AnswerDraft("keep"), primary: true));
        answers.Children.Add(Chip("Not quite", "Tell Koda what to change in the draft", () => AnswerDraft("not-quite")));
        answers.Children.Add(Chip("No", "Throw the draft away", () => AnswerDraft("no")));
        draftPanel.Children.Add(answers);
        draftPanel.Visibility = Visibility.Visible;
        answerButtons.Visibility = Visibility.Collapsed;
        ShowParts(next.Summary.Length > 0 ? next.Summary : "Here is a draft.");
        if (moreText.Text.Length > 0) moreText.Visibility = Visibility.Visible;   // the button Details is not there beside the answers to a draft
        face.Emotion = KodaEmotion.Excited;
        DraftShown?.Invoke(next);
        return true;
    }

    /// <summary>Gets the check of the newest draft, for a test.</summary>
    internal System.Threading.Tasks.Task Checking { get; private set; } = System.Threading.Tasks.Task.CompletedTask;

    /// <summary>Gets the details that are in view, for a test.</summary>
    internal string DetailsShown => moreText.Visibility == Visibility.Visible ? moreText.Text : string.Empty;

    /// <summary>Gets what the line of the check says, for a test.</summary>
    internal string CheckShown => draftPanel.Children.OfType<TextBlock>()
        .FirstOrDefault(t => System.Windows.Automation.AutomationProperties.GetName(t) == "AMPLE's check of the draft")?.Text ?? string.Empty;

    // writes into the line of the draft it was made for: a newer draft has a line of its own, so a late answer never stands under it
    private static async System.Threading.Tasks.Task CheckAsync(
        Func<IReadOnlyList<AssistantChange>, KodaCheck?> check, IReadOnlyList<AssistantChange> changes, TextBlock line)
    {
        KodaCheck? found;
        try
        {
            found = await System.Threading.Tasks.Task.Run(() => check(changes));
        }
        catch (Exception exception) when (exception is Ample.Core.Abstractions.AmpleException
            or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException)
        {
            found = new KodaCheck("AMPLE could not check it: " + exception.Message, false);
        }

        line.Text = found?.Text ?? string.Empty;
        line.Visibility = found is null ? Visibility.Collapsed : Visibility.Visible;
        if (found is { Good: false }) line.Foreground = ErrorBrush;
    }

    /// <summary>Takes the ticked files over; what is left of the draft stays in the bubble.</summary>
    internal async System.Threading.Tasks.Task KeepDraftAsync()
    {
        if (deciding || draft is not { } ready || Backend is not { } backend) return;
        List<AssistantChange> chosen = [.. ready.Changes.Where(c => !draftLeft.Contains(c.Path))];
        if (chosen.Count == 0)
        {
            answerText.Text = "Tick at least one file to keep.";
            return;
        }

        int mine = era;
        deciding = true;   // one yes: a second press does not take it over twice
        draftPanel.IsEnabled = false;
        try
        {
            AssistantAccepted done = await AssistantTaking.AcceptAsync(backend, ready.Id, chosen, Editors, ChooseText);
            if (mine != era) return;
            if (done.Count > 0) Applied?.Invoke(done);
            AssistantTask rest = await System.Threading.Tasks.Task.Run(() => backend.GetAsync(ready.Id, long.MaxValue, CancellationToken.None));
            if (mine != era) return;
            task = rest;
            HideDraft(keepTask: false);
            bool more = OfferDraft(rest);   // refused, or not ticked: the draft as it is now is shown again, with the reason
            answerText.Text = done.Message;
            face.Emotion = done.Count == 0 ? KodaEmotion.Confused : more ? KodaEmotion.Happy : KodaEmotion.InLove;   // a lovely result
            if (more) return;
            answerButtons.Visibility = Visibility.Visible;
            ShowConversation();
        }
        catch (AssistantException exception)
        {
            if (mine == era) Trouble(exception.Message);   // the draft stays: nothing was decided
        }
        finally
        {
            draftPanel.IsEnabled = true;
            if (mine == era) deciding = false;
        }
    }

    private void NotQuite()
    {
        if (draft is not { } ready) return;
        remarkFor = ready.Id;
        bubble.Visibility = Visibility.Visible;
        answerText.Text = "What should be different? Write it below and press Ask.";
        question.Focus();
    }

    private async System.Threading.Tasks.Task DropDraftAsync()
    {
        if (deciding || draft is not { } ready || Backend is not { } backend) return;
        HideDraft(keepTask: false);
        task = null;   // what was said goes along with the next question
        try
        {
            await System.Threading.Tasks.Task.Run(() => backend.RejectAsync(ready.Id, CancellationToken.None));
        }
        catch (AssistantException)
        {
            // it is gone already
        }

        if (Busy) return;   // the person asked something else already
        answerText.Text = "Thrown away; nothing changed.";
        face.Emotion = KodaEmotion.Shy;
        ShowConversation();
    }

    private void HideDraft(bool keepTask)
    {
        draftPanel.Visibility = Visibility.Collapsed;
        if (!keepTask) draft = null;
        DraftShown?.Invoke(null);
    }

    // an answer that asks with numbered options: a choice bubble, each option goes on in the same conversation
    private void OfferChoices(string said)
    {
        EnsurePanels();
        choicePanel.Children.Clear();
        choicePanel.Visibility = Visibility.Collapsed;
        if (KodaDraft.Choices(said) is not { } choice || task is not { CanMessage: true } current) return;
        WrapPanel options = new();
        for (int i = 0; i < choice.Options.Count; i++)
        {
            string option = choice.Options[i];
            options.Children.Add(Chip($"{i + 1}. {option}", "Answer Koda with this", () =>
            {
                choicePanel.Visibility = Visibility.Collapsed;
                if (!Busy && !deciding) Follow(RemarkAsync(current.Id, option));
            }));
        }

        choicePanel.Children.Add(options);
        choicePanel.Visibility = Visibility.Visible;
        face.Emotion = KodaEmotion.Asking;
    }

    // the draft and choice panels sit where the answer buttons are
    private void EnsurePanels()
    {
        if (draftPanel.Parent is not null) return;
        PlacePanels(draftPanel, choicePanel, askingPanel, conversationPanel);   // in the bubble's layout (KodaLayer.Bubble.cs)
    }
}
