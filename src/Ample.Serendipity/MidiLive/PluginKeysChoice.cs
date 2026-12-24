using System.Collections.Concurrent;
using Ample.Engine.Modules;
using Ample.Storage.Projects;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The choice "Plugins on the keys" of a project: one plugin for the song and the keys, or a copy for the keys. It is a setting of the project and never in a song. A
/// change counts at once and is then written; of quick changes the last one is kept.
/// </summary>
public static class PluginKeysChoice
{
    /// <summary>The name of the choice, everywhere.</summary>
    public const string Title = "Plugins on the keys";

    /// <summary>The tooltip of <see cref="ProjectPluginKeys.Shared"/>.</summary>
    public const string SharedTip = "One plugin plays the song and the keys";

    /// <summary>The tooltip of <see cref="ProjectPluginKeys.Own"/>.</summary>
    public const string OwnTip =
        "The keys do not cut notes of a plugin that plays one note at a time, and keep Effects while playing. The plugin is loaded twice.";

    /// <summary>The notice at the first key in a song that plays the plugin, once for a person.</summary>
    public const string Notice = "The keys and the song share this plugin.";

    /// <summary>The button of <see cref="Notice"/>.</summary>
    public const string NoticeAction = "Use own copy";

    private static readonly ConcurrentDictionary<string, string> Chosen = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();
    private static Task saving = Task.CompletedTask;

    /// <summary>Raised with the project when its choice changed, on the thread that changed it.</summary>
    public static event Action<string>? Changed;

    /// <summary>Raised with a line for the status bar when a choice could not be written into the project. On any thread.</summary>
    public static event Action<string>? NotSaved;

    /// <summary>Gets the choices with their words, the default first.</summary>
    public static IReadOnlyList<(string Value, string Label)> Labels { get; } = [(ProjectPluginKeys.Shared, "Shared with the song"), (ProjectPluginKeys.Own, "Own copy")];

    /// <summary>Gets or sets the project that is open and what writes a value into it; null while none is open. The main window sets it.</summary>
    public static Func<(string Root, Func<string, Task> Save)?>? Project { get; set; }

    /// <summary>Gets the writing of the last change.</summary>
    internal static Task Saving
    {
        get
        {
            lock (Gate) return saving;
        }
    }

    /// <summary>The choice of a project.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <returns>A value of <see cref="ProjectPluginKeys"/>.</returns>
    public static string Of(string projectRoot) =>
        projectRoot.Length == 0 ? ProjectPluginKeys.Shared : Chosen.GetOrAdd(projectRoot, ModuleService.ProjectPluginKeysAt);

    /// <summary>Gets a value indicating whether the open project has a copy for the keys; false when no project is open (the window draws its menu before that).</summary>
    public static bool IsOwn => Project?.Invoke() is { } open && Of(open.Root) == ProjectPluginKeys.Own;

    /// <summary>Changes the choice of the open project to the other one (the menu, a shortcut, a mapped button).</summary>
    /// <returns>False when no project is open.</returns>
    public static bool Toggle() => Set(IsOwn ? ProjectPluginKeys.Shared : ProjectPluginKeys.Own);

    /// <summary>Sets the choice of the open project.</summary>
    /// <param name="value">A value of <see cref="ProjectPluginKeys"/>.</param>
    /// <returns>False when no project is open.</returns>
    public static bool Set(string value)
    {
        if (Project?.Invoke() is not { } open) return false;
        string known = ProjectPluginKeys.Known(value);
        if (Of(open.Root) == known) return true;
        Told(open.Root, known);
        lock (Gate) saving = SaveAfterAsync(saving, open.Root, known, open.Save);
        return true;
    }

    /// <summary>The project settings window wrote a value, or a project was opened again: it counts from now on.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="value">The value.</param>
    public static void Told(string projectRoot, string value)
    {
        string known = ProjectPluginKeys.Known(value), before = Of(projectRoot);
        Chosen[projectRoot] = known;
        if (known != before) Changed?.Invoke(projectRoot);
    }

    /// <summary>A project was closed: its file is read again when it opens.</summary>
    /// <param name="projectRoot">The project.</param>
    public static void Forget(string projectRoot) => Chosen.TryRemove(projectRoot, out _);

    /// <summary>Gives a new project the default of the person.</summary>
    /// <param name="session">The new project.</param>
    /// <param name="settings">The settings of the person.</param>
    /// <returns>Done when it is written; nothing is written for the default.</returns>
    public static async Task StartProjectAsync(StudioSession session, PlaybackSettings settings)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(settings);
        if (ProjectPluginKeys.Known(settings.NewProjectPluginKeys) == ProjectPluginKeys.Shared) return;
        await SaveAsync(session, ProjectPluginKeys.Own).ConfigureAwait(false);
        Told(session.ProjectRoot, ProjectPluginKeys.Own);
    }

    /// <summary>Writes the choice into the settings of a project.</summary>
    /// <param name="session">The project.</param>
    /// <param name="value">The value.</param>
    /// <returns>Done when it is written.</returns>
    public static async Task SaveAsync(StudioSession session, string value)
    {
        ArgumentNullException.ThrowIfNull(session);
        ProjectSettings was = await session.ReadProjectSettingsAsync().ConfigureAwait(false);
        if (was.PluginKeys != value) await session.SaveProjectSettingsAsync(was with { PluginKeys = value }, was).ConfigureAwait(false);
    }

    /// <summary>The line for the status bar after a change.</summary>
    /// <param name="value">The choice.</param>
    /// <returns>The line.</returns>
    public static string LineOf(string value) => Title + (value == ProjectPluginKeys.Own ? ": own copy." : ": shared with the song.");

    // one write after the other; a value that is not the last one any more is not written
    private static async Task SaveAfterAsync(Task before, string root, string value, Func<string, Task> save)
    {
        await before.ConfigureAwait(false);
        if (Of(root) != value) return;
        try
        {
            await save(value).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // the choice counts until the project closes, whatever stopped the write; the person reads it
        catch (Exception ex)
#pragma warning restore CA1031
        {
            NotSaved?.Invoke(Title + " was not saved in the project: " + ex.Message);
        }
    }
}
