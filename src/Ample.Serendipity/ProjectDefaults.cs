using System.IO;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>
/// The system-user settings (<see cref="SystemUserSettings"/>) as the Studio shows them: the defaults in the category <see cref="Category"/> of the settings window, and
/// the choice of one project in the project settings window (follow my default, or a value of its own).
/// </summary>
internal static class ProjectDefaults
{
    /// <summary>The category in the settings window.</summary>
    internal const string Category = "Defaults for my projects";

    private const string OwnToolsMeaning =
        "On: the assistant also gets what you set up in your own Codex: tool servers, apps, plugins, browser and computer use. AMPLE cannot check what those do: they can work "
        + "outside the copy of your project. Koda never gets them. ";

    /// <summary>The words under the default.</summary>
    internal const string OwnToolsNote = OwnToolsMeaning
        + "This is the default for every project on this computer, also one you download; a project can have its own choice in Project settings.";

    /// <summary>The words under the choice of a project.</summary>
    internal const string OwnToolsProjectNote = OwnToolsMeaning
        + "Your default is in Settings > " + Category + ". This choice stays on this computer and is never part of the project.";

    /// <summary>Gets why the last <see cref="Set"/> was not kept, or null.</summary>
    internal static string? Problem { get; private set; }

    /// <summary>Gets the person's default.</summary>
    internal static string Get(SystemUserSetting setting) => SystemUserSettings.Resolve(AmpleHome.DefaultPath(), setting).Value;

    /// <summary>Keeps the person's default; when that fails the old one stays and <see cref="Problem"/> says why.</summary>
    internal static void Set(SystemUserSetting setting, string value)
    {
        Problem = null;
        try
        {
            SystemUserSettings.SetDefault(AmpleHome.DefaultPath(), setting, value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = "Not saved: " + e.Message;
        }
    }

    /// <summary>The choices of a project: the first follows the default and names it.</summary>
    internal static string[] OwnToolsChoices(string home) =>
        [SystemUserSettings.Resolve(home, SystemUserSettings.CodexOwnTools).IsOn ? "My default (on)" : "My default (off)", "On", "Off"];

    /// <summary>Which of <see cref="OwnToolsChoices"/> a project has.</summary>
    internal static int OwnToolsIndex(string home, string project) => SystemUserSettings.ChoiceFor(home, SystemUserSettings.CodexOwnTools, project) switch
    {
        null => 0,
        SystemUserSettings.On => 1,
        _ => 2,
    };

    /// <summary>Keeps what the person picked from <see cref="OwnToolsChoices"/>; nothing is written when it is what the project has.</summary>
    internal static void KeepOwnTools(string home, string project, int index)
    {
        if (index == OwnToolsIndex(home, project)) return;
        SystemUserSettings.SetForProject(home, SystemUserSettings.CodexOwnTools, project, index switch { 1 => SystemUserSettings.On, 2 => SystemUserSettings.Off, _ => null });
    }
}
