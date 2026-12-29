using System.IO;

namespace Ample.Serendipity;

/// <summary>
/// The open editors and the assistants (Koda and the Assistant panel): what is on the screen goes along with a question, and what comes back never replaces what
/// was typed. A file without changes shows its new text; a file with changes gets the proposal as one step that Undo takes back, not saved.
/// </summary>
public partial class MainWindow
{
    private void WireAssistantEditors()
    {
        AssistantView.Editors = EditorsNow;
        AssistantView.ChooseText = ChooseText;
        KodaHelper.Editors = EditorsNow;
        KodaHelper.ChooseText = ChooseText;
        KodaHelper.Facts = KodaFactsNow;
        KodaHelper.Check = CheckProposal;
    }

    /// <summary>What AMPLE knows about the file in view, for a question to Koda.</summary>
    private string KodaFactsNow()
    {
        if (session is not { } open || ActiveDocument is not { } doc || ProjectPathRules.RelativeOf(open.ProjectRoot, doc.Path) is not { } file) return string.Empty;
        KodaFacts facts = doc is SongDocument song ? song.FactsForKoda(file) : new KodaFacts { File = file, Unsaved = doc.Dirty };
        return facts.Text(open.ProjectRoot);
    }

    // runs beside the window: the texts of the editors are read on its thread
    private KodaCheck? CheckProposal(IReadOnlyList<AssistantChange> changes)
    {
        (StudioSession? open, IReadOnlyList<AssistantEditor> editors) = Dispatcher.Invoke(() => (session, EditorsNow()));
        return open is null ? null : KodaCheck.Of(changes, path => TextNow(open.ProjectRoot, path, editors), (path, text) => ProblemsOf(open, path, text));
    }

    private static string? TextNow(string root, string path, IReadOnlyList<AssistantEditor> editors) =>
        editors.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase))?.Text ?? ProjectFileAccess.ReadText(root, path);

    private static IReadOnlyList<Ample.Language.Diagnostic>? ProblemsOf(StudioSession open, string path, string text) =>
        ComponentFileLanguage.IsComponentFile(path) ? ComponentFileLanguage.Parse(open, text).Diagnostics
        : string.Equals(Path.GetExtension(path), ".amplet", StringComparison.OrdinalIgnoreCase) ? open.Parse(text).Diagnostics
        : null;

    /// <summary>The open text files of the project as their editors show them at this moment (a file from outside the project is never sent along).</summary>
    private IReadOnlyList<AssistantEditor> EditorsNow()
    {
        if (session is not { } open) return [];
        List<AssistantEditor> editors = [];
        foreach (IStudioDocument doc in OpenDocuments())
        {
            if (doc is IBinaryViewer || ProjectPathRules.RelativeOf(open.ProjectRoot, doc.Path) is not { } relative) continue;
            editors.Add(new AssistantEditor(relative, doc.Text, doc.Dirty));
        }

        return editors;
    }

    /// <summary>The person and the assistant changed the same lines: which text stays. No answer keeps the text of the person.</summary>
    private bool ChooseText(AssistantConflict conflict) => ChoiceDialog.Ask(
        this,
        Product.Title,
        $"You and the assistant both changed the same lines of {Path.GetFileName(conflict.Path)}. Which text stays?",
        ["Take the proposal (Undo brings mine back)", "Keep my text"],
        ("Open here", conflict.Mine),
        ("The proposal", conflict.Proposed)) == 0;

    /// <summary>A proposal was accepted: the open files show it at once.</summary>
    private void AssistantAccepted(AssistantAccepted done)
    {
        ShowChangedFiles(done.Paths, "Accepted from the assistant (Undo brings the old text back).");
        int put = PutEdits(done.Edits, "Accepted from the assistant, not saved yet (Undo takes it back).");
        Status.Text = $"The assistant's changes are in {done.Paths.Count + put} file(s)." + (put > 0 ? $" Not saved yet: {put}." : string.Empty);
    }

    /// <summary>A live change was undone: the files that are open show the old text again.</summary>
    private void LiveReverted(IReadOnlyList<string> paths, IReadOnlyList<AssistantEdit> edits)
    {
        ShowChangedFiles(paths, "The live change was undone.");
        int put = PutEdits(edits, "The live change was undone.");
        Status.Text = $"The live change was undone in {paths.Count + put} file(s).";
    }

    // puts changes in their editors, on top of what was typed since they were made; gives how many are in
    private int PutEdits(IReadOnlyList<AssistantEdit> edits, string description)
    {
        int put = 0;
        foreach (AssistantEdit edit in edits)
        {
            if (session is not { } open) break;
            IStudioDocument? doc = OpenDocuments().FirstOrDefault(d => string.Equals(ProjectPathRules.RelativeOf(open.ProjectRoot, d.Path), edit.Path, StringComparison.OrdinalIgnoreCase));
            if (doc is null)
            {
                string kept = AssistantTaking.KeepForLater(open.Drafts, edit, ProjectFileAccess.ReadText(open.ProjectRoot, edit.Path), DateTimeOffset.UtcNow);
                ChoiceDialog.Ask(this, Product.Title, kept, ["Close"], ("With the change", edit.Text));
                continue;
            }

            string? text = AssistantTaking.Into(edit, doc.Text) ?? (ChooseText(new AssistantConflict(edit.Path, doc.Text, edit.Text)) ? edit.Text : null);
            if (text is null) continue;
            doc.FlushRedux();   // what was typed last is a step of its own
            doc.RestoreText(text, description);
            put++;
        }

        return put;
    }

    // files that were written on the disk on purpose: the ones that are open show them, and what was typed meanwhile stays
    private void ShowChangedFiles(IReadOnlyList<string> paths, string description)
    {
        if (session is not { } open) return;
        foreach (string relative in paths)
        {
            string full;
            try
            {
                full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), open.ProjectRoot, relative);
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                continue;
            }

            IStudioDocument? doc = OpenDocuments().FirstOrDefault(d => string.Equals(Path.GetFullPath(d.Path), full, StringComparison.OrdinalIgnoreCase));
            if (doc is null || !File.Exists(full)) continue;
            string fresh = File.ReadAllText(full);
            string saved = diskKnown.TryGetValue(doc, out string? known) ? known : doc.Text;
            string? text = doc.Dirty ? AssistantTaking.Into(new AssistantEdit(relative, saved, fresh), doc.Text) : fresh;
            if (text is null)
            {
                CheckDiskConflicts();   // typed in the same lines while the file was written: the question of a file that changed on the disk, with both texts
                continue;
            }

            doc.FlushRedux();
            doc.RestoreText(text, description);
            doc.MarkSaved(fresh);
            diskKnown.AddOrUpdate(doc, fresh);   // the file was read on purpose: not a conflict
        }
    }
}
