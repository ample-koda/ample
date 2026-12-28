using System.Windows.Controls;

namespace Ample.Serendipity;

/// <content>
/// Koda and the list of conversations in the Assistant panel. A conversation of Koda stays Koda's: the panel shows it and can go on with what was said in one of its
/// own. The other way Koda goes on with what was said in the panel, and offers a draft again that was not decided before the Studio closed.
/// </content>
public sealed partial class KodaLayer
{
    private Button openChip = new();

    /// <summary>The person wants to see this conversation in the Assistant panel (its task id).</summary>
    public event Action<string>? OpenInAssistant;

    /// <summary>Gets whether the way to the panel shows (for a test).</summary>
    internal bool CanOpenInAssistant => conversationPanel.Visibility == System.Windows.Visibility.Visible && openChip.Visibility == System.Windows.Visibility.Visible;

    /// <summary>Shows this conversation in the Assistant panel, when there is one.</summary>
    internal void OpenNowInAssistant()
    {
        if (talkId.Length > 0) OpenInAssistant?.Invoke(talkId);
    }

    /// <summary>Koda goes on with what was said in another conversation: the next question takes it along, in a new conversation of Koda.</summary>
    /// <param name="record">The conversation.</param>
    /// <returns>Why not, or null.</returns>
    public string? ContinueFrom(AssistantRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (NotNow() is { } why) return why;
        NewConversation();
        talk = AssistantContinue.Talk(record, ProjectRoot?.Invoke() ?? string.Empty);
        talkFrom = record.Id;
        Open();
        answerText.Text = $"Continues \"{record.Title}\". Ask your next question.";
        answerText.Visibility = System.Windows.Visibility.Visible;
        ShowConversation();
        return null;
    }

    /// <summary>Offers a draft of Koda again that was not decided.</summary>
    /// <param name="id">The task id.</param>
    /// <returns>Why not, or null.</returns>
    public async System.Threading.Tasks.Task<string?> ShowDraftAgainAsync(string id)
    {
        if (draft?.Id == id)
        {
            Open();
            return null;
        }

        if (NotNow() is { } why) return why;
        if (way is not IAssistantSessions sessions) return "That draft is gone.";
        NewConversation();
        int mine = era;
        starting = true;
        workSince = Environment.TickCount64;
        steps.Clear();
        askedText.Text = string.Empty;
        ShowWork();
        try
        {
            AssistantTask back = await System.Threading.Tasks.Task.Run(() => sessions.ResumeAsync(id, CancellationToken.None));
            if (mine != era) return null;
            starting = false;
            if (back.Status != "ready") return "Koda could not open that draft: " + (back.Lines.LastOrDefault(l => l.Kind == "error")?.Text ?? back.Status);
            task = back;
            seen = back.LogSeq;
            talkId = id;
            talkKind = "do";
            askedRisk = KodaRisk.Safe;   // it waits for a yes, whatever Koda may do now
            foreach (AssistantLine line in back.Lines.Where(l => l.Kind is "user" or "assistant")) Heard((line.Kind == "user" ? "Person: " : "Koda: ") + line.Text);
            Open();
            ShowWork();
            if (OfferDraft(back)) return null;
            return "That draft is gone.";
        }
        catch (AssistantException exception)
        {
            return mine == era ? exception.Message : null;
        }
        finally
        {
            if (mine == era)
            {
                starting = false;
                ShowWork();
                ShowConversation();
            }
        }
    }

    /// <summary>Ends a conversation of Koda and throws its draft away; the project does not change.</summary>
    /// <param name="id">The task id.</param>
    public async System.Threading.Tasks.Task DropConversationAsync(string id)
    {
        if (task?.Id == id || draft?.Id == id)
        {
            NewConversation();   // it ends its task itself
            return;
        }

        if (way is { } backend) await System.Threading.Tasks.Task.Run(() => EndAsync(backend, id));
    }

    // one conversation at a time, and a draft that waits is never thrown away by opening another one
    private string? NotNow() => Busy || deciding ? "Koda is working: wait for it, or press Stop." : draft is not null ? "Koda has a draft that waits for your answer." : null;

    private static IReadOnlyList<string> Looked(KodaSubject now) => now.Items.Count > 0 ? [.. now.Items.Select(i => i.Name)] : now.Block.Length > 0 ? [now.Block] : [];
}
