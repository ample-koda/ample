using System.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>V4: an .ampletx package of the project opens as a read-only viewer tab, read off the UI thread.</summary>
public partial class MainWindow
{
    private async Task<IStudioDocument?> OpenTxPackageAsync(StudioSession current, string full)
    {
        string resolved;
        try
        {
            // a file of the project only: the path goes through the project's own rules (no way out, no private folder, no link)
            resolved = ProjectPathRules.Resolve(current.ProjectRoot, current.RelativePath(full));
        }
        catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException)
        {
            Say("Cannot open " + Path.GetFileName(full) + ": " + ex.Message, ToastKind.Error);
            return null;
        }

        // a zip is unwrapped and the master taken out into the project's own tmp folder, named by a hash of the package path
        string tmp = Path.Combine(
            current.ProjectRoot, ".ample", "tmp",
            "tx-view-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(resolved)))[..10]);
        TxOverview overview;
        try
        {
            using (BeginBusy("Reading " + Path.GetFileName(full) + "…", null)) overview = await Task.Run(() => TxOverview.Read(resolved, tmp));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            Say(Path.GetFileName(full) + " is not a readable package: " + ex.Message, ToastKind.Error);
            return null;
        }

        if (current != session) return null;
        if (ShowOpen(full) is { } again) return again;
        TxPackageDocument doc = new(full, overview);
        doc.StatusChanged += line => Status.Text = line;
        doc.ImportRequested += ShowTxImport;
        AddDocument(doc);
        NoteRecentFile(current, full);
        Explorer.Reveal(full);
        return doc;
    }
}
