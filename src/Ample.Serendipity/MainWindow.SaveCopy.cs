using System.IO;
using System.Windows;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>H6: File &gt; Save a copy and Save as. A copy writes the text of the file under another name and leaves the open file as it is; Save as also moves to the new file.</summary>
public partial class MainWindow
{
    private void SaveCopyClick(object sender, RoutedEventArgs e) => _ = SaveToNewNameAsync(ActiveDocument, moveToIt: false);

    private void SaveAsClick(object sender, RoutedEventArgs e) => _ = SaveToNewNameAsync(ActiveDocument, moveToIt: true);

    /// <summary>Asks for a name inside the project and writes the text of the document there (through the project's journal).</summary>
    private async Task SaveToNewNameAsync(IStudioDocument? doc, bool moveToIt)
    {
        if (session is not { } current) return;
        if (doc is null) { Status.Text = "Open a file to save a copy of it."; return; }
        string extension = Path.GetExtension(doc.Path);
        Microsoft.Win32.SaveFileDialog dialog = new()
        {
            Title = moveToIt ? "Save as" : "Save a copy",
            Filter = extension.Length > 0 ? $"{extension} file (*{extension})|*{extension}|All files (*.*)|*.*" : "All files (*.*)|*.*",
            InitialDirectory = Path.GetDirectoryName(doc.Path) ?? current.ProjectRoot,
            FileName = Path.GetFileName(doc.Path),
            AddExtension = extension.Length > 0,
            DefaultExt = extension,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        string full;
        try
        {
            string relative = ProjectPathRules.RelativeOf(current.ProjectRoot, dialog.FileName)
                ?? throw new AmpleException("AMP5285", "A file is saved inside the project folder (and not in its private folder).");
            full = ProjectPathRules.Resolve(current.ProjectRoot, relative);
            if (string.Equals(full, Path.GetFullPath(doc.Path), StringComparison.OrdinalIgnoreCase))
            {
                if (moveToIt) await TrySaveAsync(doc);   // the same file: Save as is a Save
                else Say("Choose another name for a copy.", ToastKind.Error);
                return;
            }

            doc.FlushRedux();
            await current.SaveFileAsync(full, doc.Text);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say("Could not save: " + ex.Message, ToastKind.Error);
            return;
        }

        if (!moveToIt)
        {
            Say("Saved a copy as " + current.RelativePath(full) + ".");
            Explorer.Reveal(full);
            return;
        }

        // Save as: the new file opens, and the old one closes without its unsaved text (the text is in the new file, and in Redux)
        IStudioDocument? opened = await OpenFileAsync(full);
        if (opened is null) return;
        if (doc.Dirty)
        {
            doc.DiscardChanges();
            await current.Redux.FlushAsync(TimeSpan.FromSeconds(3));
        }

        if (ItemOf(doc) is { } item) await CloseDocumentAsync(item);
        Say("Saved as " + current.RelativePath(full) + ".");
    }
}
