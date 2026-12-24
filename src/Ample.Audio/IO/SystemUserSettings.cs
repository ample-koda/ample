using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Audio.IO;

/// <summary>Where the value of a <see cref="SystemUserSetting"/> came from.</summary>
public enum SystemUserSource
{
    /// <summary>Nobody chose anything (or the choice cannot be read): the value AMPLE starts with.</summary>
    BuiltIn,

    /// <summary>The person's default for all projects on this computer.</summary>
    MyDefault,

    /// <summary>The project itself, only for a setting a project may choose.</summary>
    ProjectFile,

    /// <summary>The person's choice for this one project, kept on this computer.</summary>
    ThisProject,
}

/// <summary>A setting the user of this computer can keep as a default for all projects and choose per project.</summary>
/// <param name="Name">The name in the file, such as <c>assistant.codexOwnTools</c>.</param>
/// <param name="BuiltIn">The value when nobody chose one; for a setting that gives access this is the closed one.</param>
/// <param name="Values">The values it takes.</param>
/// <param name="ProjectMayChoose">
/// Whether the project's own file may choose the value. False for a setting that gives access to this computer: a project from someone else must not decide that.
/// </param>
public sealed record SystemUserSetting(string Name, string BuiltIn, IReadOnlyList<string> Values, bool ProjectMayChoose);

/// <summary>A value and who chose it.</summary>
/// <param name="Value">One of the setting's values.</param>
/// <param name="Source">Who chose it.</param>
public sealed record SystemUserAnswer(string Value, SystemUserSource Source)
{
    /// <summary>Gets whether the value is <see cref="SystemUserSettings.On"/>.</summary>
    public bool IsOn => Value == SystemUserSettings.On;
}

/// <summary>
/// The system-user settings: choices of the user of this computer, kept in <c>settings.json</c> of the AMPLE folder of that user (<see cref="AmpleHome.SettingsPath"/>)
/// and never in a project. A value can be a default for all projects (<c>defaults</c>) and a choice for one project (<c>projects</c>, by its full path). The first
/// of these that says something decides: the choice for this project, the project's own file (only when the setting allows it), the person's default, the built-in value.
/// </summary>
/// <remarks>
/// A value that is not one of the setting's values, and a file that cannot be read, give the built-in value: a typing error never opens something. A new setting is one
/// <see cref="SystemUserSetting"/> in <see cref="All"/>; the names this AMPLE does not know stay in the file.
/// </remarks>
public static class SystemUserSettings
{
    /// <summary>The value of a setting that is on.</summary>
    public const string On = "on";

    /// <summary>The value of a setting that is off.</summary>
    public const string Off = "off";

    private const string Defaults = "defaults";
    private const string Projects = "projects";

    /// <summary>Gets whether the assistant keeps the tools of the person's own Codex (tool servers, apps, plugins, browser and computer use). They work outside the sandbox.</summary>
    public static SystemUserSetting CodexOwnTools { get; } = new("assistant.codexOwnTools", Off, [Off, On], ProjectMayChoose: false);

    /// <summary>Gets whether Save all in the Studio makes a checkpoint in a project that has source control on.</summary>
    public static SystemUserSetting CheckpointOnSaveAll { get; } = new("sourceControl.checkpointOnSaveAll", On, [Off, On], ProjectMayChoose: false);

    /// <summary>Gets every system-user setting whose values are known here; those that name a source control system are in the Studio (<c>SourceControlChoices</c>).</summary>
    public static IReadOnlyList<SystemUserSetting> All { get; } = [CodexOwnTools, CheckpointOnSaveAll];

    /// <summary>Whether the file can be read, for a setting whose built-in value does something: a file that is not there counts as read.</summary>
    /// <param name="home">The AMPLE folder of the user.</param>
    /// <returns>False when the file is busy or broken.</returns>
    public static bool CanRead(string home) => TryRead(home) is not null;

    /// <summary>Finds the value that counts. Never throws for a file that is missing, busy or broken.</summary>
    /// <param name="home">The AMPLE folder of the user (<see cref="AmpleHome.DefaultPath"/>).</param>
    /// <param name="setting">The setting.</param>
    /// <param name="project">The project folder, or null for no project.</param>
    /// <param name="projectFile">What the project's own file says, or null; ignored when <see cref="SystemUserSetting.ProjectMayChoose"/> is false.</param>
    /// <returns>The value and who chose it.</returns>
    public static SystemUserAnswer Resolve(string home, SystemUserSetting setting, string? project = null, string? projectFile = null)
    {
        ArgumentNullException.ThrowIfNull(setting);
        SystemUserAnswer builtIn = new(setting.BuiltIn, SystemUserSource.BuiltIn);
        if (TryRead(home) is not { } file) return builtIn;
        (string? said, SystemUserSource source) = project is not null && Text(OfProject(file, project), setting) is { } mine ? (mine, SystemUserSource.ThisProject)
            : setting.ProjectMayChoose && projectFile is not null ? (projectFile, SystemUserSource.ProjectFile)
            : (Text(file[Defaults], setting), SystemUserSource.MyDefault);
        return said is not null && setting.Values.Contains(said) ? new SystemUserAnswer(said, source) : builtIn;
    }

    /// <summary>Gets the choice for one project as it is in the file.</summary>
    /// <param name="home">The AMPLE folder of the user.</param>
    /// <param name="setting">The setting.</param>
    /// <param name="project">The project folder.</param>
    /// <returns>The choice, or null when the project follows the default.</returns>
    public static string? ChoiceFor(string home, SystemUserSetting setting, string project)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return TryRead(home) is { } file && Text(OfProject(file, project), setting) is { } said ? (setting.Values.Contains(said) ? said : setting.BuiltIn) : null;
    }

    /// <summary>Keeps the person's default for all projects.</summary>
    /// <param name="home">The AMPLE folder of the user.</param>
    /// <param name="setting">The setting.</param>
    /// <param name="value">One of its values, or null for the built-in value.</param>
    /// <exception cref="IOException">The file cannot be read or written; it stays as it was.</exception>
    public static void SetDefault(string home, SystemUserSetting setting, string? value) => Change(home, setting, value, file =>
    {
        JsonObject defaults = file[Defaults] as JsonObject ?? [];
        Put(defaults, setting, value);
        Keep(file, Defaults, defaults);
    });

    /// <summary>Keeps the person's choice for one project.</summary>
    /// <param name="home">The AMPLE folder of the user.</param>
    /// <param name="setting">The setting.</param>
    /// <param name="project">The project folder.</param>
    /// <param name="value">One of its values, or null to follow the default.</param>
    /// <exception cref="IOException">The file cannot be read or written; it stays as it was.</exception>
    public static void SetForProject(string home, SystemUserSetting setting, string project, string? value) => Change(home, setting, value, file =>
    {
        JsonObject projects = file[Projects] as JsonObject ?? [];
        JsonObject? mine = null;
        foreach (string key in projects.Select(p => p.Key).Where(k => SameFolder(k, project)).ToArray())
        {
            mine ??= projects[key] as JsonObject;   // the first one is the one that counts, as in OfProject
            projects.Remove(key);
        }

        mine ??= [];
        Put(mine, setting, value);
        Keep(projects, Path.TrimEndingDirectorySeparator(Path.GetFullPath(project)), mine);
        Keep(file, Projects, projects);
    });

    private static void Change(string home, SystemUserSetting setting, string? value, Action<JsonObject> change)
    {
        ArgumentNullException.ThrowIfNull(setting);
        if (value is not null && !setting.Values.Contains(value)) throw new ArgumentException($"{setting.Name} takes {string.Join(" or ", setting.Values)}.", nameof(value));
        AmpleHome.ChangeSettingsFile(home, text =>
        {
            JsonObject file = text is null ? [] : Parse(text)
                ?? throw new IOException($"{AmpleHome.SettingsPath(home)} is not a valid settings file. Repair or remove it; nothing was changed.");
            change(file);
            return file.ToJsonString(AmpleHome.SettingsOptions);
        });
    }

    private static JsonObject? TryRead(string home)
    {
        try
        {
            string path = AmpleHome.SettingsPath(home);
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // null when the text is not an object, or one of our two parts is there and is something else: then nothing in it counts
    private static JsonObject? Parse(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject file) return null;
            foreach (string part in (string[])[Defaults, Projects])
            {
                if (file.TryGetPropertyValue(part, out JsonNode? there) && there is not JsonObject) return null;   // also when it says null
            }

            return (file[Projects] as JsonObject)?.Any(p => p.Value is not JsonObject) == true ? null : file;
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return null;   // ArgumentException: a name that is there twice
        }
    }

    private static JsonNode? OfProject(JsonObject file, string project) => (file[Projects] as JsonObject)?.FirstOrDefault(p => SameFolder(p.Key, project)).Value;

    // null when the name is not there: then nothing is said. A hand-written true or false counts as on or off; anything else, also null, is a value no setting has
    private static string? Text(JsonNode? of, SystemUserSetting setting)
    {
        if (of is not JsonObject part || !part.TryGetPropertyValue(setting.Name, out JsonNode? said)) return null;
        return said?.GetValueKind() switch
        {
            JsonValueKind.True => On,
            JsonValueKind.False => Off,
            JsonValueKind.String => said.GetValue<string>(),
            _ => said?.ToJsonString() ?? "null",
        };
    }

    private static void Put(JsonObject into, SystemUserSetting setting, string? value)
    {
        into.Remove(setting.Name);
        if (value is not null) into[setting.Name] = value;
    }

    private static void Keep(JsonObject into, string name, JsonObject part)
    {
        into.Remove(name);   // a node that has a parent cannot be put in again
        if (part.Count > 0) into[name] = part;
    }

    // the folder itself: a project unpacked inside another one, or a folder above it, is another project
    private static bool SameFolder(string a, string b) => Path.IsPathFullyQualified(a) && string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
