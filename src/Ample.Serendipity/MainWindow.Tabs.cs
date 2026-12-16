using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity;

/// <summary>
/// The shell around the open files (plan H2-H4): reopen a closed tab with its caret and scroll (Ctrl+Shift+T), the list of open files (Ctrl+Alt+Down, as in Visual
/// Studio), and the project with its tabs that comes back at the next start (a setting turns it off).
/// </summary>
public partial class MainWindow
{
    private readonly ClosedDocuments closedDocuments = new();
    private readonly ActivationOrder activation = new();
    private Popup? openFilesPick;

    private void OpenFilesClick(object sender, RoutedEventArgs e) => ShowOpenFiles();

    private void ReopenClosedClick(object sender, RoutedEventArgs e) => _ = ReopenClosedAsync();

    /// <summary>Notes a file that is being closed, so Ctrl+Shift+T can bring it back where the person was.</summary>
    private void NoteClosed(IStudioDocument doc)
    {
        activation.Forget(doc.Path);
        DocumentPlace place;
        try
        {
            place = doc.Place;
        }
        catch (InvalidOperationException)
        {
            place = default;   // an editor that is already torn down: the file still comes back, at its start
        }

        closedDocuments.Push(doc.Path, place);
    }

    /// <summary>Opens the file that was closed last (and is not open again) at its caret, scroll and view.</summary>
    private async Task ReopenClosedAsync()
    {
        if (session is not { } current)
        {
            Status.Text = "Open a project first.";
            return;
        }

        while (closedDocuments.TryPop(path => OpenDocuments().Any(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase)), out (string Path, DocumentPlace Place) entry))
        {
            if (!File.Exists(entry.Path)) continue;   // moved or deleted since: the one closed before it comes back instead
            IStudioDocument? doc = await OpenFileAsync(entry.Path);
            if (!ReferenceEquals(current, session)) return;
            if (doc is null) continue;
            doc.Place = entry.Place;
            return;
        }

        Status.Text = "No closed file to reopen.";
    }

    /// <summary>Shows the list of open files (H3): typing filters, Enter shows the file; with nothing typed the one used last comes first.</summary>
    private void ShowOpenFiles()
    {
        if (session is not { } current || !OpenDocuments().Any())
        {
            Status.Text = "No file is open.";
            return;
        }

        if (openFilesPick is { IsOpen: true }) return;
        IReadOnlyList<QuickPickItem> Rows(string typed)
        {
            List<IStudioDocument> open = [.. OpenDocuments()];
            Dictionary<string, IStudioDocument> byRelative = new(StringComparer.Ordinal);
            foreach (IStudioDocument doc in open) byRelative.TryAdd(current.RelativePath(doc.Path), doc);
            List<string> order = [.. activation.Paths.Select(current.RelativePath)];
            return
            [
                .. ActivationOrder.Rank([.. byRelative.Keys], typed, order)
                    .Select(relative => new QuickPickItem(TabTitle(byRelative[relative]), relative, byRelative[relative])),
            ];
        }

        openFilesPick = QuickPick.Show(this, "Find an open file", "Open files", Rows, row =>
        {
            if (row.Value is IStudioDocument doc) ShowOpen(doc.Path);
        });
    }

    /// <summary>The project the Studio opens on start: the last one with its tabs when the setting is on and the folder is still there, else the first song project.</summary>
    private string StartProject()
    {
        DocumentSettings documents = settings.Documents;
        return ReopenOnStart() && documents.LastProject.Length > 0 && Directory.Exists(documents.LastProject) ? documents.LastProject : DefaultProject();
    }

    private bool ReopenOnStart() => settings.Documents.ReopenLast && RemembersTabs;

    // a picture run and the UI tests (a project of their own) never remember or reopen tabs; AMPLE_STUDIO_REOPEN=1 is the hook of the UI test of H4
    private bool RemembersTabs =>
        !PictureRun && (Environment.GetEnvironmentVariable("AMPLE_STUDIO_PROJECT") is not { Length: > 0 }
            || Environment.GetEnvironmentVariable("AMPLE_STUDIO_REOPEN") == "1");

    /// <summary>The remembered tabs for a project that opens on start, or null (another project, the setting off).</summary>
    private IReadOnlyList<OpenTabState>? StartTabs(string folder)
    {
        DocumentSettings documents = settings.Documents;
        if (!ReopenOnStart() || documents.LastTabs.Count == 0) return null;
        return string.Equals(Path.GetFullPath(folder), documents.LastProject, StringComparison.OrdinalIgnoreCase) ? documents.LastTabs : null;
    }

    /// <summary>Writes the open project and its tabs into the settings (at the close of the window; the caller saves the settings).</summary>
    private void RememberOpenTabs()
    {
        if (!RemembersTabs) return;
        DocumentSettings documents = settings.Documents;
        if (session is not { } current)
        {
            documents.LastProject = string.Empty;
            documents.LastTabs = [];
            return;
        }

        IStudioDocument? active = ActiveDocument;
        List<OpenTabState> tabs = [];
        foreach (IStudioDocument doc in OpenDocuments())
        {
            if (InsideProject(current, doc.Path) is not { } relative) continue;   // a file outside the project is not reopened
            DocumentPlace place;
            try
            {
                place = doc.Place.Clean();
            }
            catch (InvalidOperationException)
            {
                place = default;
            }

            tabs.Add(new OpenTabState
            {
                Path = relative,
                Caret = place.Caret,
                Top = place.Top,
                Left = place.Left,
                View = place.View,
                Active = ReferenceEquals(doc, active),
            });
            if (tabs.Count >= DocumentSettings.MaxTabs) break;
        }

        documents.LastProject = current.ProjectRoot;
        documents.LastTabs = tabs;
    }

    // the project-relative path of a file when it really lies in the project (resolved back to the same file), else null
    private static string? InsideProject(StudioSession current, string full)
    {
        string relative = current.RelativePath(full);
        if (!DocumentSettings.IsRelativeShape(relative)) return null;
        try
        {
            string back = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, relative);
            return string.Equals(Path.GetFullPath(back), Path.GetFullPath(full), StringComparison.OrdinalIgnoreCase) ? relative : null;
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    /// <summary>Opens the remembered tabs of a project at their places and shows the one that was active; returns that one, or null when none opened.</summary>
    private async Task<IStudioDocument?> RestoreTabsAsync(StudioSession current, IReadOnlyList<OpenTabState> tabs)
    {
        IStudioDocument? first = null, active = null;
        restoringTabs = true;
        try
        {
            foreach (OpenTabState tab in tabs.ToList())
            {
                string full;
                try
                {
                    full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, tab.Path);   // text from the settings file
                }
                catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or Ample.Core.Abstractions.AmpleException)
                {
                    continue;
                }

                if (!File.Exists(full)) continue;
                IStudioDocument? doc = await OpenFileAsync(full);
                if (!ReferenceEquals(current, session)) return null;
                if (doc is null) continue;
                doc.Place = tab.Place;
                first ??= doc;
                if (tab.Active) active = doc;
            }
        }
        finally
        {
            restoringTabs = false;
        }

        IStudioDocument? shown = active ?? first;
        if (shown is not null) ShowOpen(shown.Path);
        CheckActiveSongSamples();   // the one tab the person sees; the others when they are gone to
        return shown;
    }
}
