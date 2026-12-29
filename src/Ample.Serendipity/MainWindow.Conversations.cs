using System.IO;

namespace Ample.Serendipity;

/// <content>The conversations of the project in the Assistant panel, with Koda's among them.</content>
public partial class MainWindow
{
    private AssistantJournal? journalInUse;   // the same one while the project stays, also when the person changes from Codex to Claude

    private string journalFolder = string.Empty;

    private AssistantJournal JournalOf(string work, string projectRoot)
    {
        string folder = Path.Combine(work, AssistantJournal.FolderName);
        if (journalInUse is { } same && string.Equals(folder, journalFolder, StringComparison.OrdinalIgnoreCase)) return same;
        journalFolder = folder;
        return journalInUse = new AssistantJournal(folder, projectRoot);
    }

    private void ShowConversationsOf(AssistantJournal journal, string work)
    {
        IAssistantSessions? koda = KodaHelper.Backend as IAssistantSessions;
        AssistantView.Conversations = new AssistantConversationHost
        {
            Journal = journal,
            Koda = () => koda?.Standing() ?? [],
            ShowInKoda = async id =>
            {
                if (!settings.Assistant.KodaOn) SetKoda(true);
                return await KodaHelper.ShowDraftAgainAsync(id);
            },
            DropInKoda = KodaHelper.DropConversationAsync,
            ContinueInKoda = record =>
            {
                if (!settings.Assistant.KodaOn) SetKoda(true);
                return KodaHelper.ContinueFrom(record);
            },
            Forget = record => AssistantSessionStore.Forget(AssistantFolders.Of(work, record.Provider, record.Koda), record.Id),
        };
    }

    // from Koda's bubble to the panel: the same conversation, to read
    private void OpenKodaConversation(string id)
    {
        ShowPanel("assistant");
        _ = AssistantView.OpenConversationAsync(id);   // fire-and-forget-ok: it only reads, and what cannot be read is not shown
    }
}
