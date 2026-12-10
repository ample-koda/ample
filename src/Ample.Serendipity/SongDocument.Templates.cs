using System.IO;

namespace Ample.Serendipity;

/// <summary>Putting a beat of the catalogue or a project template into a song (plan/native-studio-gaps.md I10): one change that Undo takes back.</summary>
public sealed partial class SongDocument
{
    /// <summary>Adds the source of a block or blocks at the end of the song as one change.</summary>
    /// <param name="source">The blocks.</param>
    /// <param name="done">What it did.</param>
    public void AddSource(string source, string done) => ApplyEdit((_, text) => (TemplateInsert.Append(text, source), null), done);

    /// <summary>Puts a project template into the song at a bar, under free names, as one change.</summary>
    /// <param name="template">The template.</param>
    /// <param name="values">The chosen settings.</param>
    /// <param name="atBar">The bar.</param>
    public void InsertTemplate(ProjectTemplate template, IReadOnlyDictionary<string, string> values, int atBar)
    {
        ArgumentNullException.ThrowIfNull(template);
        bool dropped = false;
        ApplyEdit(
            (doc, text) =>
            {
                (string next, IReadOnlyDictionary<string, string> renamed, bool droppedMaster) = TemplateInsert.Insert(text, template, values, atBar);
                dropped = droppedMaster;
                return (next, null);
            },
            $"Inserted the template {template.Name} at bar {atBar}.");
        if (dropped) Say("The template's master was left out: the song has one. Connect its blocks to the song's mixer.");
    }

    /// <summary>A project template was saved or deleted (the Templates panel shows the list again).</summary>
    public event Action? ProjectTemplatesChanged;

    /// <summary>Gets the blocks that are chosen on the board (what "Save selection as template" saves).</summary>
    public IReadOnlyList<string> ChosenBlocks => board.SelectedBlocks;

    /// <summary>Deletes a project template through the journal (AMPLE Redux keeps a copy, so it can be brought back).</summary>
    /// <param name="template">The template; only a file directly in the templates folder is deleted.</param>
    /// <returns>True when it was deleted.</returns>
    public async Task<bool> DeleteProjectTemplateAsync(ProjectTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        // the path came from the folder listing (templates/<file name>.json); anything else is refused, and DeleteAsync checks the project once more
        string file = template.Path.StartsWith(ProjectTemplates.Folder + "/", StringComparison.Ordinal) ? template.Path[(ProjectTemplates.Folder.Length + 1)..] : string.Empty;
        if (file.Length == 0 || file != System.IO.Path.GetFileName(file) || file.Contains(':') || !file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return false;
        bool done = await session.DeleteAsync([ProjectTemplates.Folder + "/" + file]) > 0;
        if (done) RaiseProjectTemplatesChanged();
        return done;
    }

    private void RaiseProjectTemplatesChanged() => ProjectTemplatesChanged?.Invoke();

    /// <summary>The project templates (templates/*.json that are valid), by name.</summary>
    public IReadOnlyList<ProjectTemplate> ProjectTemplatesList()
    {
        if (ProjectFileAccess.Resolve(ProjectRoot, ProjectTemplates.Folder) is not { } folder || !Directory.Exists(folder)) return [];
        List<ProjectTemplate> found = [];
        try
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*.json", SearchOption.TopDirectoryOnly).Take(500))
            {
                string relative = ProjectTemplates.Folder + "/" + System.IO.Path.GetFileName(file);
                if (ProjectFileAccess.ReadText(ProjectRoot, relative) is { Length: > 0 } json && TemplateInsert.Read(json, relative) is { } t) found.Add(t);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return found;
        }

        return [.. found.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];
    }
}
