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
            case "keep": _ = KeepDraftAsync(); break;
            case "not-quite": NotQuite(); break;
            case "no": _ = DropDraftAsync(); break;
        }
    }

    // Do this…: the next question asks for a draft instead of an answer
    private void AskForDraft()
    {
        string text = question.Text.Trim();
        if (text.Length == 0)
        {
            question.Focus();
            answerText.Text = "Write what Koda should do, then press Do this… again.";
            return;
        }

        doNext = true;
        Send();
    }

    // the kind of the next request: live changes at once, a draft when asked, otherwise only an answer
    private string NextKind()
    {
        bool asked = doNext;
        doNext = false;
        return KodaRisk.IsLive(risk) ? "koda" : asked ? "do" : "explain";
    }

    // a remark after "Not quite" goes on in the same conversation; true when the text was used for that
    private bool SendRemark(string text)
    {
        if (remarkFor is not { } id || Backend is not { } backend) return false;
        remarkFor = null;
        HideDraft(keepTask: true);
        answerText.Text = "One moment, I change the draft…";
        _ = RemarkAsync(backend, id, text);
        return true;
    }

    private async System.Threading.Tasks.Task RemarkAsync(IAssistantBackend backend, string id, string text)
    {
        try
        {
            task = await System.Threading.Tasks.Task.Run(() => backend.MessageAsync(id, text, CancellationToken.None));
            face.Emotion = KodaMood.For(task, false);
            timer.Start();
        }
        catch (AssistantException exception)
        {
            Fail(exception.Message);
        }
    }

    // a ready proposal of a "Do this…" question: the draft bubble (only in draft mode; live takes it over at once)
    private bool OfferDraft(AssistantTask next)
    {
        if (!next.CanAccept || KodaRisk.IsLive(askedRisk)) return false;
        draft = next;
        draftLeft.Clear();
        EnsurePanels();
        draftPanel.Children.Clear();
        draftPanel.Children.Add(new TextBlock { Text = "Koda's draft (nothing changed yet):", Foreground = TextBrush, Margin = new Thickness(0, 0, 0, 4) });
        foreach (AssistantChange change in next.Changes)
        {
            string path = change.Path;
            CheckBox tick = new() { Content = $"{change.Status} {path} (+{change.Added} -{change.Removed})", IsChecked = true, Foreground = TextBrush, Margin = new Thickness(0, 1, 0, 1) };
            System.Windows.Automation.AutomationProperties.SetName(tick, "Keep the change of " + path);
            tick.Checked += (_, _) => draftLeft.Remove(path);
            tick.Unchecked += (_, _) => draftLeft.Add(path);
            draftPanel.Children.Add(tick);
        }

        StackPanel answers = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        answers.Children.Add(Chip("Yes, keep it", "Take the ticked files over (the open files show the new text; Undo brings it back)", () => AnswerDraft("keep"), primary: true));
        answers.Children.Add(Chip("Not quite", "Tell Koda what to change in the draft", () => AnswerDraft("not-quite")));
        answers.Children.Add(Chip("No", "Throw the draft away", () => AnswerDraft("no")));
        draftPanel.Children.Add(answers);
        draftPanel.Visibility = Visibility.Visible;
        answerButtons.Visibility = Visibility.Collapsed;
        answerText.Text = next.Summary.Length > 0 ? next.Summary : "Here is a draft.";
        face.Emotion = KodaEmotion.Excited;
        DraftShown?.Invoke(next);
        return true;
    }

    private async System.Threading.Tasks.Task KeepDraftAsync()
    {
        if (draft is not { } ready || Backend is not { } backend) return;
        List<string> chosen = [.. ready.Changes.Select(c => c.Path).Where(p => !draftLeft.Contains(p))];
        if (chosen.Count == 0)
        {
            answerText.Text = "Tick at least one file to keep.";
            return;
        }

        try
        {
            AssistantAccepted done = await System.Threading.Tasks.Task.Run(() => backend.AcceptAsync(ready.Id, chosen, CancellationToken.None));
            HideDraft(keepTask: false);
            answerText.Text = done.Message;
            face.Emotion = KodaEmotion.InLove;   // a lovely result
            Applied?.Invoke(done.Paths);
        }
        catch (AssistantException exception)
        {
            Fail(exception.Message);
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
        if (draft is not { } ready || Backend is not { } backend) return;
        HideDraft(keepTask: false);
        try
        {
            await System.Threading.Tasks.Task.Run(() => backend.RejectAsync(ready.Id, CancellationToken.None));
        }
        catch (AssistantException)
        {
            // it is gone already
        }

        answerText.Text = "Thrown away; nothing changed.";
        face.Emotion = KodaEmotion.Shy;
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
                remarkFor = current.Id;
                SendRemark(option);
            }));
        }

        choicePanel.Children.Add(options);
        choicePanel.Visibility = Visibility.Visible;
        face.Emotion = KodaEmotion.Asking;
    }

    // the draft and choice panels sit where the answer buttons are
    private void EnsurePanels()
    {
        if (draftPanel.Parent is not null || answerButtons.Parent is not Panel holder) return;
        int at = holder.Children.IndexOf(answerButtons);
        holder.Children.Insert(at, choicePanel);
        holder.Children.Insert(at, draftPanel);
    }
}
