using System.IO;
using System.Windows;

namespace Ample.Serendipity;

/// <summary>M3: File &gt; Export &gt; Shared song (.ampletx) and File &gt; Import &gt; Shared song (.ampletx) (also from the package viewer).</summary>
public partial class MainWindow
{
    private void ExportTxClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        if (ActiveSong is not { } song) { Say("Open the song to export first.", ToastKind.Error); return; }
        new TxExportWindow(current, current.RelativePath(song.Path), () => OpenTexts(current), path => _ = OpenFileAsync(Path.Combine(current.ProjectRoot, path)))
        {
            Owner = this,
        }.Show();
    }

    private void ImportTxClick(object sender, RoutedEventArgs e) => ShowTxImport(ActiveDocument as TxPackageDocument is { } viewer ? viewer.Path : null);

    // the package of the viewer tab, or one the person chooses
    internal void ShowTxImport(string? packagePath)
    {
        if (session is not { } current) { Status.Text = "Open a project first."; return; }
        new TxImportWindow(current, packagePath, full => _ = OpenFileAsync(full)) { Owner = this }.Show();
    }

    // an import that stopped halfway: the import window shows it with the choice to finish it or to take it back
    private void AskStoppedImports(StudioSession opened)
    {
        if (!PictureRun && opened.TxStoppedImports().Count > 0) ShowTxImport(null);
    }

    // the open song tabs as the export sees them: their text and whether they have changes that are not saved
    private static IReadOnlyList<OpenText> OpenTextsOf(StudioSession current, IEnumerable<IStudioDocument> docs) =>
        [.. docs.Where(d => d is not IBinaryViewer && current.InProject(d.Path) is not null).Select(d => new OpenText(current.RelativePath(d.Path), d.Text, d.Dirty))];

    private IReadOnlyList<OpenText> OpenTexts(StudioSession current) => OpenTextsOf(current, OpenDocuments());
}
