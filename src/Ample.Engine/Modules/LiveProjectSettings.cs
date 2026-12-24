using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Engine.Modules;

/// <summary>
/// The settings of project.json as the file is now (a hand edit counts at the next parse, no reopen needed). The text is compared, not the time of the file: two
/// writes can have one time, and a restored file an older one. A file that cannot be read (half written, broken, away for a moment) keeps the settings read last, so
/// a broken edit never changes the policy by accident. One per open project; nothing of it is shared between projects.
/// </summary>
/// <param name="projectRoot">The project folder.</param>
/// <param name="initial">The settings to use while the file was never readable, or null for none.</param>
public sealed class LiveProjectSettings(string projectRoot, Func<ProjectSettings?> initial)
{
    private readonly Lock gate = new();
    private readonly string file = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
    private ProjectSettings? settings;
    private string? text;   // what the settings were read from
    private string? broken;   // the text that made no sense while no settings were known

    /// <summary>Reads the settings, and makes them again when the text of the file is another one than at the last read.</summary>
    /// <returns>The settings, or null when no readable project file was ever seen and there are no initial settings.</returns>
    public ProjectSettings? Read()
    {
        lock (gate)
        {
            string? now = null;
            try
            {
                now = AtomicFile.ReadShared(file);   // read at every parse: a save by a person or another program goes through
                if (!string.Equals(now, text, StringComparison.Ordinal))
                {
                    settings = ProjectFile.Parse(now).Settings;
                    text = now;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or AmpleException)
            {
                // the rules of the project are not missed because the first read came in the middle of a save. What stands in for them is never remembered as what the file says
                if (settings is null && text is null && (now is null || now != broken)) settings = Again();
                broken = settings is null ? now : null;
                settings ??= initial();
            }

            return settings;
        }
    }

    // once more, with the waits of ProjectFile.Load; the next Read looks at the file itself again
    private ProjectSettings? Again()
    {
        try
        {
            return ProjectFile.Load(file).Settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or AmpleException)
        {
            return null;
        }
    }
}
