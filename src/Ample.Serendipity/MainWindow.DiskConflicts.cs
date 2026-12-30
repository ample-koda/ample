using System.IO;
using System.Runtime.CompilerServices;

namespace Ample.Serendipity;

/// <summary>
/// M13: when the Studio window is brought to the front, the open files are looked at: a file that another program changed (a git checkout, an editor, a sync) while it was
/// open gets a question, with the two texts side by side. Loading the file's text is one change that Undo takes back, so nothing is lost.
/// </summary>
public partial class MainWindow
{
    private readonly ConditionalWeakTable<IStudioDocument, string> diskKnown = [];
    private readonly ConditionalWeakTable<IStudioDocument, string> diskIgnored = [];
    private bool checkingDisk;

    // the text of the file as the Studio knows it: read at open, and again every time the document is clean (after a save, a revert or a load)
    private void WatchDisk(IStudioDocument doc)
    {
        if (doc is IBinaryViewer) return;   // V5: a binary file shown read-only is never read as text
        try { if (File.Exists(doc.Path)) diskKnown.AddOrUpdate(doc, File.ReadAllText(doc.Path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        doc.DirtyChanged += () =>
        {
            if (doc.Dirty) return;
            _ = session?.Writes.Take(doc.Path);   // that save is what makes it clean
            diskKnown.AddOrUpdate(doc, doc.Text);
        };
    }

    private void CheckDiskConflicts()
    {
        if (checkingDisk || PictureRun || busy.IsBusy || builds.ManualBusy) return;
        checkingDisk = true;
        try
        {
            foreach (IStudioDocument doc in OpenDocuments().ToList())
            {
                if (doc is IBinaryViewer) continue;   // V5: no text to compare
                if (session?.Writes.Writing(doc.Path) == true) continue;   // the Studio writes it now: the next look finds it whole
                string disk;
                try
                {
                    if (!File.Exists(doc.Path)) continue;
                    disk = File.ReadAllText(doc.Path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                if (session?.Writes.Take(doc.Path) is { } own) diskKnown.AddOrUpdate(doc, own);   // a save of the Studio, also when the text went on since
                diskKnown.TryGetValue(doc, out string? known);
                diskIgnored.TryGetValue(doc, out string? ignored);
                DiskState state = DiskConflicts.Decide(disk, known ?? doc.Text, doc.Text, doc.Dirty, ignored);
                if (state == DiskState.Same) continue;
                string name = Path.GetFileName(doc.Path);
                string message = state == DiskState.ChangedClean
                    ? $"{name} was changed by another program while it was open. Load the new text?"
                    : $"{name} was changed by another program, and it has changes here too. Which text stays?";
                string[] answers = state == DiskState.ChangedClean
                    ? ["Load the new text", "Keep what is open"]
                    : ["Load the text of the file (Undo brings mine back)", "Keep my text (the next save replaces the file)"];
                int answer = ChoiceDialog.Ask(this, Product.Title, message, answers, ("Open here", doc.Text), ("In the file", disk));
                if (answer == 0)
                {
                    doc.RestoreText(disk, "Loaded the text of the file (it was changed by another program).");
                    diskKnown.AddOrUpdate(doc, disk);
                    doc.MarkSaved(disk);   // after what is known of the file: this is no save
                    diskIgnored.Remove(doc);
                }
                else
                {
                    diskIgnored.AddOrUpdate(doc, disk);   // this text of the file is not asked about again; a newer change is
                }
            }
        }
        finally
        {
            checkingDisk = false;
        }
    }
}
