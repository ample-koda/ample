using System.Windows;
using System.Windows.Media;
using AvalonDock.Controls;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>
/// The preview tab (plan H1, as in Visual Studio): a single click on a file in the Solution Explorer shows it in one tab with its title in italics, and the next single
/// click shows the next file in that same tab. A double click (in the explorer or on the tab), an edit or opening the file another way keeps the tab. A setting turns
/// the single click off.
/// </summary>
public partial class MainWindow
{
    /// <summary>The description of a preview tab; the tab header shows its title in italics for it.</summary>
    internal const string PreviewMark = "Preview";

    private LayoutDocument? previewItem;   // the one preview tab, or null

    private void MarkPreview(LayoutDocument item)
    {
        item.Description = PreviewMark;
        previewItem = item;
    }

    /// <summary>Makes the preview tab of a document a normal tab (nothing happens for any other document). Returns the document.</summary>
    private IStudioDocument KeepPreview(IStudioDocument doc)
    {
        if (previewItem is { } item && ReferenceEquals(item.Content, doc))
        {
            item.Description = null;
            previewItem = null;
        }

        return doc;
    }

    /// <summary>Closes the preview tab before a new one opens; a preview with changes, or the song that plays, is kept as a normal tab instead.</summary>
    private void ReplacePreview()
    {
        if (previewItem is not { Content: IStudioDocument doc } item) return;
        if (doc.Dirty || ReferenceEquals(doc, playingSong))
        {
            KeepPreview(doc);
            return;
        }

        previewItem = null;
        _ = CloseDocumentAsync(item, remember: false);   // no changes: it closes at once, without a question
    }

    // a double click on the tab of the preview keeps it
    private void KeepPreviewTabAt(DependencyObject source)
    {
        for (DependencyObject? at = source; at is not null; at = ParentOf(at))
        {
            if (at is not LayoutDocumentTabItem tab) continue;
            if (tab.Model is LayoutDocument { Content: IStudioDocument doc }) KeepPreview(doc);
            return;
        }
    }

    // a text run in a tab title is not a visual: its parent is found in the logical tree
    private static DependencyObject? ParentOf(DependencyObject at) => at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
}
