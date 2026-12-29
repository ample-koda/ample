namespace Ample.Serendipity;

/// <summary>What is kept of the workflow of the person: which one, what they changed in it, and whether they were ever asked. Part of settings.json, never of a song.</summary>
public sealed class WorkflowSettings
{
    /// <summary>Gets or sets the workflow the person chose, or null when they never chose (then the AMPLE workflow holds).</summary>
    public string? Chosen { get; set; }

    /// <summary>Gets or sets whether the question of the first start was answered or put aside: it is asked once.</summary>
    public bool Asked { get; set; }

    /// <summary>Gets or sets whether a project may choose the workflow while it is open.</summary>
    public bool ProjectsChoose { get; set; } = true;

    /// <summary>Gets or sets what the person changed in the workflow, by the key of the behaviour (<see cref="Workflow.Behaviours"/>).</summary>
    public Dictionary<string, string> Own { get; set; } = [];

    /// <summary>Gets or sets the mouse scheme from before Nectar was chosen, so choosing AMPLE again brings it back; null when there is none.</summary>
    public string? MouseBefore { get; set; }

    /// <summary>Holds the values to known ones (a value from a file may be anything).</summary>
    public void Normalize()
    {
        Chosen = Chosen is Workflow.Ample or Workflow.Nectar ? Chosen : null;
        MouseBefore = MouseBefore == ControlSettings.WebScheme ? MouseBefore : null;
        Own = (Own ?? []).Where(p => Workflow.Behaviours.Any(b => b.Key == p.Key && b.Values.Contains(p.Value, StringComparer.Ordinal)))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
    }
}

/// <summary>
/// How a workflow and the settings of the Studio go together, without a window. Three behaviours are kept where they always were: what a take writes, the key profile
/// (<see cref="ShortcutSettings.Profile"/>) and the mouse scheme (<see cref="ControlSettings.BoardScheme"/>). Those stored values are the truth, so a file of an
/// earlier Studio keeps its keys: somebody who has the profile <c>fl-studio</c> today keeps it as an own value under the AMPLE workflow.
/// </summary>
public static class WorkflowRules
{
    /// <summary>The behaviour that is kept as the key profile.</summary>
    public const string Keys = "keys.profile";

    /// <summary>The behaviour that is kept as the mouse scheme.</summary>
    public const string Mouse = "mouse.scheme";

    /// <summary>The behaviour that is kept with the choices of a take (<see cref="MidiLive.TakeSettings.Connect"/>).</summary>
    public const string TakeConnect = "take.connect";

    /// <summary>Makes the own values follow the key profile, the mouse scheme and the choice for a take that are stored (after a read, and after a change in the settings window).</summary>
    /// <param name="settings">The settings.</param>
    public static void Reconcile(StudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Follow(settings, Keys, settings.Shortcuts.Profile == KeyMap.ProfileFlStudio ? Workflow.Nectar : Workflow.Ample, pinned: false);
        // the web scheme is a choice of the person that no workflow makes: it stays theirs, also in a project that prefers Nectar
        Follow(settings, Mouse, settings.Controls.BoardScheme == ControlSettings.NectarScheme ? Workflow.Nectar : Workflow.Ample, pinned: settings.Controls.IsWeb);
        Follow(settings, TakeConnect, settings.Midi.Take.Connect, pinned: false);
    }

    /// <summary>
    /// Chooses a workflow. The values the person set themselves stay, and so do the own shortcut keys; <see cref="GiveBack"/> takes one away. The web mouse scheme makes room for
    /// that of Nectar and comes back with AMPLE (<see cref="WorkflowSettings.MouseBefore"/>).
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="id">The workflow.</param>
    public static void Choose(StudioSettings settings, string id)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Reconcile(settings);
        WorkflowSettings kept = settings.WorkflowChoice;
        kept.Chosen = Workflow.Known(id);
        kept.Asked = true;
        if (settings.Controls.IsWeb) kept.Own.Remove(Mouse);
        foreach (string key in new[] { Keys, Mouse })
        {
            if (!kept.Own.ContainsKey(key)) Store(settings, key, Workflow.FirstValue(key, kept.Chosen));
        }

        Follow(settings, TakeConnect, settings.Midi.Take.Connect, pinned: false);   // no workflow changes what a take does: the choice stays
    }

    /// <summary>Sets one behaviour, or gives it back to the workflow.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="key">The behaviour.</param>
    /// <param name="value">The value; null for the value of the workflow.</param>
    /// <param name="holding">The workflow that holds now (that of the project when it chooses).</param>
    /// <exception cref="ArgumentOutOfRangeException">The behaviour has no such value.</exception>
    public static void Set(StudioSettings settings, string key, string? value, string holding)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Dictionary<string, string> own = settings.WorkflowChoice.Own;
        string persons = Workflow.FirstValue(key, settings.WorkflowChoice.Chosen);
        if (value is not null && !Workflow.Behaviours.First(b => b.Key == key).Values.Contains(value, StringComparer.Ordinal))
            throw new ArgumentOutOfRangeException(nameof(value), value, "The behaviour has no such value.");
        // a value that both the person's workflow and the one of the project start with needs no line
        if (value is null || (value == persons && value == Workflow.FirstValue(key, holding))) own.Remove(key);
        else own[key] = value;
        Store(settings, key, value ?? persons);
    }

    /// <summary>Gives the value the workflow has for a behaviour, when the person has another one.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="key">The behaviour.</param>
    /// <returns>The value of the workflow, or null when the person has no value of their own.</returns>
    public static string? WorkflowValue(StudioSettings settings, string key)
    {
        string now = Holding(settings, key);
        string first = Workflow.FirstValue(key, StudioBehaviour.Project is null ? settings.WorkflowChoice.Chosen : StudioBehaviour.Current);
        return settings.WorkflowChoice.Own.ContainsKey(key) && now != first ? first : null;
    }

    /// <summary>Takes the own value of a behaviour away: that of the workflow holds.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="key">The behaviour.</param>
    public static void GiveBack(StudioSettings settings, string key)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (key == Mouse && settings.Controls.IsWeb) settings.Controls.BoardScheme = ControlSettings.StudioScheme;   // no workflow has the web scheme
        Set(settings, key, null, StudioBehaviour.Current);
    }

    /// <summary>Gives the mouse scheme that holds now for the editors: the stored one, or that of the workflow of the project.</summary>
    /// <param name="stored">The scheme of the settings.</param>
    /// <param name="behaviour">The value of <see cref="Mouse"/> now.</param>
    /// <returns>One of the schemes of <see cref="ControlSettings"/>.</returns>
    public static string Scheme(string stored, string behaviour) => behaviour == Workflow.Nectar ? ControlSettings.NectarScheme
        : stored == ControlSettings.WebScheme ? ControlSettings.WebScheme : ControlSettings.StudioScheme;

    /// <summary>Gives the value of a behaviour that holds now for these settings, also with a project that chooses.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="key">The behaviour.</param>
    /// <returns>The value.</returns>
    public static string Holding(StudioSettings settings, string key)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Reconcile(settings);
        return Workflow.ValueOf(key, StudioBehaviour.Project is null ? settings.WorkflowChoice.Chosen : StudioBehaviour.Current, settings.WorkflowChoice.Own);
    }

    /// <summary>Gives the key profile that holds now for these settings.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The profile id of <see cref="KeyMap"/>.</returns>
    public static string ProfileNow(StudioSettings settings) => Holding(settings, Keys) == Workflow.Nectar ? KeyMap.ProfileFlStudio : KeyMap.ProfileVisualStudio;

    /// <summary>Takes a mouse scheme the person chose in the settings: one of the three, also the one no workflow has.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="scheme">The scheme.</param>
    public static void TakeScheme(StudioSettings settings, string scheme)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.WorkflowChoice.MouseBefore = null;
        settings.Controls.BoardScheme = scheme;
        settings.Controls.Normalize();
        Set(settings, Mouse, settings.Controls.IsNectar ? Workflow.Nectar : Workflow.Ample, StudioBehaviour.Current);
        Reconcile(settings);   // the web scheme stays an own choice
    }

    private static void Follow(StudioSettings settings, string key, string stored, bool pinned)
    {
        Dictionary<string, string> own = settings.WorkflowChoice.Own;
        if (!pinned && own.TryGetValue(key, out string? mine) && mine == stored) return;
        if (!pinned && stored == Workflow.FirstValue(key, settings.WorkflowChoice.Chosen)) own.Remove(key);
        else own[key] = stored;
    }

    private static void Store(StudioSettings settings, string key, string value)
    {
        if (key == TakeConnect)
        {
            settings.Midi.Take.Connect = value;
        }
        else if (key == Keys)
        {
            settings.Shortcuts.Profile = value == Workflow.Nectar ? KeyMap.ProfileFlStudio : KeyMap.ProfileVisualStudio;
            settings.Shortcuts.Normalize();
        }
        else if (key == Mouse && value == Workflow.Nectar)
        {
            if (settings.Controls.IsWeb) settings.WorkflowChoice.MouseBefore = ControlSettings.WebScheme;
            settings.Controls.BoardScheme = ControlSettings.NectarScheme;
        }
        else if (key == Mouse && settings.Controls.IsNectar)
        {
            settings.Controls.BoardScheme = settings.WorkflowChoice.MouseBefore ?? ControlSettings.StudioScheme;
            settings.WorkflowChoice.MouseBefore = null;
        }
    }
}

/// <summary>
/// What the Studio does now in the things it can do in more than one way. Every view asks here: <c>StudioBehaviour.Of("block.open")</c>. The window attaches the settings of
/// the person at its start; before that (and in a test) the values of the AMPLE workflow hold. It is read and changed on the UI thread; a read from another thread sees a whole
/// earlier state, never half of a change.
/// </summary>
public static class StudioBehaviour
{
    private sealed record State(string Workflow, IReadOnlyDictionary<string, string> Own);

    private static readonly State Start = new(Serendipity.Workflow.Ample, new Dictionary<string, string>());
    private static volatile State now = Start;
    private static StudioSettings? settings;
    private static string? project;

    /// <summary>Raised after a change of the workflow or of one behaviour. It is static: a view that listens stops listening when it unloads.</summary>
    public static event Action? Changed;

    /// <summary>Gets the workflow that holds now: what the open project prefers when the person lets projects choose, else the person's own.</summary>
    public static string Current => now.Workflow;

    /// <summary>Gets the workflow of the person, whatever the open project prefers.</summary>
    public static string Person => Serendipity.Workflow.Known(settings?.WorkflowChoice.Chosen);

    /// <summary>Gets the workflow the open project prefers, or null.</summary>
    public static string? Project => project;

    /// <summary>Gives the value of a behaviour now, see <see cref="Serendipity.Workflow.Behaviours"/>.</summary>
    /// <param name="key">The behaviour ("block.open").</param>
    /// <returns>The value ("source").</returns>
    public static string Of(string key)
    {
        State state = now;
        return Serendipity.Workflow.ValueOf(key, state.Workflow, state.Own);
    }

    /// <summary>Tells whether a behaviour has a value now.</summary>
    /// <param name="key">The behaviour.</param>
    /// <param name="value">The value.</param>
    /// <returns>True when it has.</returns>
    public static bool Is(string key, string value) => Of(key) == value;

    /// <summary>Gets the key profile that holds now (<see cref="KeyMap.ActiveProfile"/>).</summary>
    internal static string KeyProfile => Is(WorkflowRules.Keys, Serendipity.Workflow.Nectar) ? KeyMap.ProfileFlStudio : KeyMap.ProfileVisualStudio;

    /// <summary>Uses the settings of the person from now on.</summary>
    /// <param name="chosen">The settings, or null for none (a test that ends).</param>
    internal static void Attach(StudioSettings? chosen)
    {
        settings = chosen;
        if (chosen is null) project = null;
        Refresh();
    }

    /// <summary>Called when a project opens (its preference, or null) or closes (null).</summary>
    /// <param name="id">The workflow the project prefers.</param>
    internal static void SetProject(string? id)
    {
        project = id is Serendipity.Workflow.Ample or Serendipity.Workflow.Nectar ? id : null;
        Refresh();
    }

    /// <summary>Chooses a workflow for the person, see <see cref="WorkflowRules.Choose"/>. The caller saves the settings.</summary>
    /// <param name="id">The workflow.</param>
    internal static void Choose(string id)
    {
        if (settings is not { } mine) return;
        WorkflowRules.Choose(mine, id);
        Refresh();
    }

    /// <summary>Sets one behaviour for the person, see <see cref="WorkflowRules.Set"/>. The caller saves the settings.</summary>
    /// <param name="key">The behaviour.</param>
    /// <param name="value">The value; null for that of the workflow.</param>
    internal static void Set(string key, string? value)
    {
        if (settings is not { } mine) return;
        WorkflowRules.Set(mine, key, value, Current);
        Refresh();
    }

    /// <summary>Reads the settings again and tells the views when something is different.</summary>
    internal static void Refresh()
    {
        State before = now;
        State next = Start;
        if (settings is { } mine)
        {
            WorkflowRules.Reconcile(mine);
            string holds = Serendipity.Workflow.For(mine.WorkflowChoice.Chosen, project, mine.WorkflowChoice.ProjectsChoose);
            next = new State(holds, new Dictionary<string, string>(mine.WorkflowChoice.Own, StringComparer.Ordinal));
        }

        now = next;
        KeyMap.ActiveProfile = KeyProfile;
        bool same = before.Workflow == next.Workflow && before.Own.Count == next.Own.Count && before.Own.All(p => next.Own.TryGetValue(p.Key, out string? v) && v == p.Value);
        if (!same) Changed?.Invoke();
    }
}
