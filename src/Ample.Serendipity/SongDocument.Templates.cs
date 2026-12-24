using System.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Putting a beat of the catalogue or a project template into a song (plan/native-studio-gaps.md I10): one change that Undo takes back.</summary>
public sealed partial class SongDocument
{
    /// <summary>Adds the source of a block or blocks at the end of the song as one change.</summary>
    /// <param name="source">The blocks.</param>
    /// <param name="done">What it did.</param>
    public void AddSource(string source, string done) => EditSong((text, _) => TemplateEdits.Append(text, source), done);

    /// <summary>Puts a project template into the song at a bar, under free names, as one change.</summary>
    /// <param name="template">The template.</param>
    /// <param name="values">The chosen settings.</param>
    /// <param name="atBar">The bar where its first block starts.</param>
    /// <param name="askMaster">Asks what happens with the master of the template when the song has one too; null means that the person does not want it after all.</param>
    /// <returns>True when it was put in.</returns>
    public bool InsertTemplate(ProjectTemplate template, IReadOnlyDictionary<string, string> values, int atBar, Func<TemplateMaster?> askMaster)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(askMaster);
        TemplateMaster master = TemplateMaster.Ask;
        if (TemplateEdits.HasTwoMasters(Text, template.Source))
        {
            if (askMaster() is not { } chosen) return false;
            master = chosen;
        }

        return EditSong(
            (text, context) => TemplateEdits.Insert(text, context, template.Source, template.Settings, values, atBar, master),
            $"Inserted the template {template.Name} at bar {atBar}.") is not null;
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
        if (Refused("Delete a template")) return false;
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
                if (ProjectFileAccess.ReadText(ProjectRoot, relative) is { Length: > 0 } json && ProjectTemplates.Read(json, relative) is { } t) found.Add(t);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return found;
        }

        return [.. found.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];
    }
}
