using System.Globalization;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>M2: what the project settings window asks (text as typed).</summary>
/// <param name="BudgetGb">The disk space of the project history (AMPLE Redux) in GiB.</param>
/// <param name="FullDetailDays">Days of full detail.</param>
/// <param name="ThinnedDays">Days a summary is kept after the full detail days; a clean-up deletes one that is older than <c>FullDetailDays + ThinnedDays</c>.</param>
/// <param name="ArchivedLeafDays">Days for archived lines, kept in the project; nothing removes archived lines by itself yet, and empty is "not set".</param>
/// <param name="DefaultEngine">The default engine or plugin id; empty clears it.</param>
public sealed record ProjectSettingsForm(string BudgetGb, string FullDetailDays, string ThinnedDays, string ArchivedLeafDays, string DefaultEngine)
{
    /// <summary>Gets the project's defaults of live play (keys without <c>pulse.</c>; an empty or missing one is not said); null leaves what there is.</summary>
    public IReadOnlyDictionary<string, string>? Pulse { get; init; }

    /// <summary>Gets the look of the editors' buttons (<see cref="ProjectLooks.All"/>); null leaves what there is.</summary>
    public string? Look { get; init; }

    /// <summary>Gets the workflow the project prefers (<see cref="ProjectWorkflows.All"/>); empty for no preference, null leaves what there is.</summary>
    public string? Workflow { get; init; }

    /// <summary>Gets whether live plugins play in Safe mode (a check box, so there is no invalid value); null leaves what there is.</summary>
    public bool? SafePluginMode { get; init; }

    /// <summary>Gets how the keys play a plugin of the song (<see cref="ProjectPluginKeys"/>); null leaves what there is.</summary>
    public string? PluginKeys { get; init; }

    /// <summary>Gets how a song with many lines is shown (<see cref="ProjectManyLines"/>); null leaves what there is.</summary>
    public string? ManyLines { get; init; }

    /// <summary>Gets from how many lines on they are folded, as typed; null leaves what there is.</summary>
    public string? ManyLinesFrom { get; init; }

    /// <summary>Gets what live play does when a part is not ready in time (<see cref="ProjectLiveNotReady"/>); null leaves what there is.</summary>
    public string? LiveNotReady { get; init; }
}

/// <summary>The words under the Safe mode option; the web page shows the same text (<c>web/app/projects.js</c>).</summary>
public static class PluginSafeModeText
{
    /// <summary>Gets the note under the check box.</summary>
    public const string Note = "Safe mode keeps a fixed, longer buffer for live plugins. Without it the buffer is short and grows after a dropout.";
}

/// <summary>The names of the fields of the project settings window, as <see cref="ProjectSettingsRules.Check"/> gives them.</summary>
public static class ProjectSettingsField
{
    /// <summary>The disk space of the history.</summary>
    public const string Budget = "budget";

    /// <summary>The time with full detail.</summary>
    public const string FullDetail = "full";

    /// <summary>The time summaries are kept.</summary>
    public const string Summaries = "summaries";

    /// <summary>From how many lines on a song is folded.</summary>
    public const string ManyLinesFrom = "manyfrom";

    /// <summary>The age of archived lines.</summary>
    public const string ArchivedLines = "archived";

    /// <summary>The default instrument or plugin.</summary>
    public const string Instrument = "instrument";

    /// <summary>The look of the editor buttons.</summary>
    public const string Look = "look";

    /// <summary>The workflow.</summary>
    public const string Workflow = "workflow";

    /// <summary>Gets the field of a Pulse setting.</summary>
    /// <param name="name">The setting, without <c>pulse.</c>.</param>
    /// <returns>The field.</returns>
    public static string Pulse(string name) => "pulse." + name;
}

/// <summary>The names the window gives its fields; the checks of the form use them too, so a refusal speaks of what the person sees.</summary>
public static class ProjectSettingsText
{
    /// <summary>Gets the name of the disk space of the history (AMPLE Redux).</summary>
    public const string Budget = "Disk space for the project history";

    /// <summary>Gets the name of the time with full detail.</summary>
    public const string FullDetail = "Keep full detail for";

    /// <summary>Gets the name of the time summaries are kept.</summary>
    public const string Summaries = "Keep summaries for";

    /// <summary>Gets the name of the age of archived lines.</summary>
    public const string ArchivedLines = "Age of archived lines (not used yet)";

    /// <summary>Gets the name of the default instrument or plugin.</summary>
    public const string Instrument = "Default instrument or plugin";

    /// <summary>Gets the name of the look of the editor buttons.</summary>
    public const string Look = "Look of the editor buttons";

    /// <summary>Gets the name of the workflow.</summary>
    public const string Workflow = "Workflow";

    /// <summary>Gets the name of how a song with many lines is shown.</summary>
    public const string ManyLines = "Many lines";

    /// <summary>Gets the name of the number of lines from which they are folded.</summary>
    public const string ManyLinesFrom = "Fold them from";
}

/// <summary>The plain names of the Pulse settings in the window (the setting's own words come from <see cref="Ample.Language.PulseOptions.Settings"/>).</summary>
public static class PulseTitles
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["mode"] = "Play mode",
        ["reverb"] = "Long reverbs",
        ["come-in"] = "A part that joins late",
        ["lead"] = "Run-up before the start",
        ["tail"] = "Run-up for echo and reverb",
        ["buffer"] = "Sound ready before it plays",
        ["parallel"] = "Render on several cores",
        ["threads"] = "Cores to render on",
        ["threads-max"] = "Most cores to render on",
        ["cache"] = "Disk space for the sound caches",
        ["keep"] = "Keep the exact sound",
    };

    /// <summary>Gets the name of a setting.</summary>
    /// <param name="name">The setting, without <c>pulse.</c>.</param>
    /// <returns>The name the person sees.</returns>
    public static string Of(string name) => Names.TryGetValue(name, out string? title) ? title : "Pulse " + name;

    /// <summary>Gets the unit or range beside the field of a setting, or null.</summary>
    /// <param name="name">The setting, without <c>pulse.</c>.</param>
    /// <returns>The words, or null.</returns>
    public static string? Unit(string name) => Ample.Language.PulseOptions.Settings.FirstOrDefault(s => s.Name == name)?.Unit;

    /// <summary>Gets whether every setting of Pulse has a name here (a test asks).</summary>
    /// <returns>The settings without a name.</returns>
    public static IEnumerable<string> Missing() => Ample.Language.PulseOptions.Settings.Select(s => s.Name).Where(n => !Names.ContainsKey(n));

    /// <summary>Puts the plain name where the problem text says <c>pulse.&lt;setting&gt;</c>.</summary>
    /// <param name="name">The setting.</param>
    /// <param name="problem">What <see cref="Ample.Language.PulseOptions.Problem"/> says.</param>
    /// <returns>The same words with the name the person sees.</returns>
    public static string Plain(string name, string problem) => problem.Replace("pulse." + name, Of(name), StringComparison.Ordinal);
}

/// <summary>M2: the rules of the project settings (no window): the same limits as the server (<c>POST /api/project/settings</c>).</summary>
public static class ProjectSettingsRules
{
    private const double Gib = 1024d * 1024 * 1024;

    /// <summary>Writes the settings as the form shows them.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The form.</returns>
    public static ProjectSettingsForm ToForm(ProjectSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new ProjectSettingsForm(
            ShownBudget(settings),
            settings.BlackBox.FullDetailDays.ToString(CultureInfo.InvariantCulture),
            settings.BlackBox.ThinnedDays.ToString(CultureInfo.InvariantCulture),
            settings.Cleanup.ArchivedLeafDays?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            settings.DefaultEngine ?? string.Empty)
        {
            Pulse = settings.Pulse,
            Look = settings.Look,
            Workflow = settings.Workflow ?? string.Empty,
            SafePluginMode = settings.SafePluginMode,
            PluginKeys = settings.PluginKeys,
            ManyLines = settings.ManyLines,
            ManyLinesFrom = settings.ManyLinesFrom.ToString(CultureInfo.InvariantCulture),
            LiveNotReady = settings.LiveNotReady,
        };
    }

    private static string ShownBudget(ProjectSettings settings) => (settings.BlackBox.BudgetBytes / Gib).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Reads the form into the settings; everything the form does not ask (Faer routes, mounts, assistant, capabilities ...) stays as it was.</summary>
    /// <param name="old">The settings now.</param>
    /// <param name="form">What was typed.</param>
    /// <returns>The new settings, or null and what is wrong.</returns>
    public static (ProjectSettings? Settings, string? Error) Apply(ProjectSettings old, ProjectSettingsForm form)
    {
        (ProjectSettings? settings, string? error, _) = Check(old, form);
        return (settings, error);
    }

    /// <summary>Reads the form like <see cref="Apply"/>, and says which field a refusal is about (a <see cref="ProjectSettingsField"/>), so the window can open and focus it.</summary>
    /// <param name="old">The settings now.</param>
    /// <param name="form">What was typed.</param>
    /// <returns>The new settings, or null with what is wrong and the field.</returns>
    public static (ProjectSettings? Settings, string? Error, string? Field) Check(ProjectSettings old, ProjectSettingsForm form)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(form);
        bool untouched = form.BudgetGb == ShownBudget(old);   // the box shows two decimals: left as it is, the budget keeps its bytes
        if (!double.TryParse(form.BudgetGb.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double gb) || double.IsNaN(gb) || gb > 100_000)
            return (null, ProjectSettingsText.Budget + ": enter a number of GB.", ProjectSettingsField.Budget);
        long bytes = untouched ? old.BlackBox.BudgetBytes : (long)(gb * Gib);
        if (!untouched && bytes < 1024 * 1024) return (null, ProjectSettingsText.Budget + ": at least 1 MiB (0.001 GB).", ProjectSettingsField.Budget);
        if (!int.TryParse(form.FullDetailDays, NumberStyles.None, CultureInfo.InvariantCulture, out int full) || full < 1 || full > 36_500) return (null, ProjectSettingsText.FullDetail + ": enter a number of days, at least 1.", ProjectSettingsField.FullDetail);
        if (!int.TryParse(form.ThinnedDays, NumberStyles.None, CultureInfo.InvariantCulture, out int thinned) || thinned > 36_500) return (null, ProjectSettingsText.Summaries + ": enter a number of days.", ProjectSettingsField.Summaries);
        if (thinned < full) return (null, ProjectSettingsText.Summaries + ": at least as many days as \"" + ProjectSettingsText.FullDetail + "\".", ProjectSettingsField.Summaries);
        int? leaf = null;
        if (form.ArchivedLeafDays.Trim().Length > 0)
        {
            if (!int.TryParse(form.ArchivedLeafDays.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int days) || days < 1 || days > 36_500) return (null, ProjectSettingsText.ArchivedLines + ": enter a number of days, at least 1, or leave it empty.", ProjectSettingsField.ArchivedLines);
            leaf = days;
        }

        string engine = form.DefaultEngine.Trim();
        if (engine.Length > 100 || engine.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '/'))) return (null, ProjectSettingsText.Instrument + ": use letters, digits and . - _ : / only.", ProjectSettingsField.Instrument);
        ProjectSettings made = old with { BlackBox = new BlackBoxSettings(bytes, full, thinned), Cleanup = new CleanupSettings(leaf), DefaultEngine = engine.Length == 0 ? null : engine };
        if (form.Look is { } look)
        {
            if (!ProjectLooks.All.Contains(look)) return (null, ProjectSettingsText.Look + ": choose one of " + string.Join(", ", ProjectLooks.All) + ".", ProjectSettingsField.Look);
            made = made with { Look = look };
        }

        if (form.Workflow is { } workflow)
        {
            if (workflow.Length > 0 && ProjectWorkflows.Known(workflow) is null) return (null, ProjectSettingsText.Workflow + ": choose one of " + string.Join(", ", ProjectWorkflows.All) + ".", ProjectSettingsField.Workflow);
            made = made with { Workflow = workflow.Length == 0 ? null : workflow };
        }

        if (form.SafePluginMode is { } safe) made = made with { SafePluginMode = safe };
        if (form.PluginKeys is { } keys) made = made with { PluginKeys = ProjectPluginKeys.Known(keys) };
        if (form.ManyLines is { } many) made = made with { ManyLines = ProjectManyLines.Known(many) };
        if (form.LiveNotReady is { } late)
        {
            // a value that is not one of the choices is refused, never written
            if (!ProjectLiveNotReady.All.Contains(late)) return (null, ProjectLiveNotReady.Label + ": choose one of the values.", null);
            made = made with { LiveNotReady = late };
        }

        if (form.ManyLinesFrom is { } typed)
        {
            if (!int.TryParse(typed.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int from) || from is < ProjectManyLines.LeastFrom or > ProjectManyLines.MostFrom)
                return (null, ProjectSettingsText.ManyLinesFrom + $": enter a number of lines from {ProjectManyLines.LeastFrom} to {ProjectManyLines.MostFrom}.", ProjectSettingsField.ManyLinesFrom);
            made = made with { ManyLinesFrom = from };
        }

        if (form.Pulse is null) return (made, null, null);
        Dictionary<string, string> pulse = old.Pulse.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);   // a key this window does not ask stays
        foreach (Ample.Language.PulseSetting setting in Ample.Language.PulseOptions.Settings)
        {
            string said = form.Pulse.GetValueOrDefault(setting.Name, string.Empty).Trim();
            if (said.Length == 0) pulse.Remove(setting.Name);
            else if (Ample.Language.PulseOptions.Problem(setting.Name, said) is { } wrong) return (null, PulseTitles.Plain(setting.Name, wrong), ProjectSettingsField.Pulse(setting.Name));
            else pulse[setting.Name] = said;
        }

        bool same = pulse.Count == old.Pulse.Count && pulse.All(p => old.Pulse.GetValueOrDefault(p.Key) == p.Value);
        return (same ? made : made with { Pulse = pulse }, null, null);
    }
}
