using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>M2: what the project settings window asks (text as typed).</summary>
/// <param name="BudgetGb">The AMPLE Redux budget in GiB.</param>
/// <param name="FullDetailDays">Days of full detail.</param>
/// <param name="ThinnedDays">Days until the history is thinned.</param>
/// <param name="ArchivedLeafDays">Days after which archived lines are removed automatically; empty is "only on request".</param>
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
}

/// <summary>The words under the Safe mode option; the web page shows the same text (<c>web/app/projects.js</c>).</summary>
public static class PluginSafeModeText
{
    /// <summary>Gets the note under the check box.</summary>
    public const string Note = "Safe mode keeps a fixed, longer buffer for live plugins. Without it the buffer is short and grows after a dropout.";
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
            (settings.BlackBox.BudgetBytes / Gib).ToString("0.##", CultureInfo.InvariantCulture),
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
        };
    }

    /// <summary>Reads the form into the settings; everything the form does not ask (Faer routes, mounts, assistant, capabilities ...) stays as it was.</summary>
    /// <param name="old">The settings now.</param>
    /// <param name="form">What was typed.</param>
    /// <returns>The new settings, or null and what is wrong.</returns>
    public static (ProjectSettings? Settings, string? Error) Apply(ProjectSettings old, ProjectSettingsForm form)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(form);
        if (!double.TryParse(form.BudgetGb.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double gb) || double.IsNaN(gb) || gb > 100_000)
            return (null, "The AMPLE Redux budget is a number of GB.");
        long bytes = (long)(gb * Gib);
        if (bytes < 1024 * 1024) return (null, "The AMPLE Redux budget must be at least 1 MiB (0.001 GB).");
        if (!int.TryParse(form.FullDetailDays, NumberStyles.None, CultureInfo.InvariantCulture, out int full) || full < 1 || full > 36_500) return (null, "Full detail is a number of days, at least 1.");
        if (!int.TryParse(form.ThinnedDays, NumberStyles.None, CultureInfo.InvariantCulture, out int thinned) || thinned > 36_500) return (null, "The thinned period is a number of days.");
        if (thinned < full) return (null, "The thinned period must be at least as long as the full detail period.");
        int? leaf = null;
        if (form.ArchivedLeafDays.Trim().Length > 0)
        {
            if (!int.TryParse(form.ArchivedLeafDays.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int days) || days < 1 || days > 36_500) return (null, "The age of archived lines is a number of days, at least 1, or empty.");
            leaf = days;
        }

        string engine = form.DefaultEngine.Trim();
        if (engine.Length > 100 || engine.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '/'))) return (null, "That is not an engine or plugin id.");
        ProjectSettings made = old with { BlackBox = new BlackBoxSettings(bytes, full, thinned), Cleanup = new CleanupSettings(leaf), DefaultEngine = engine.Length == 0 ? null : engine };
        if (form.Look is { } look)
        {
            if (!ProjectLooks.All.Contains(look)) return (null, "The look is one of: " + string.Join(", ", ProjectLooks.All) + ".");
            made = made with { Look = look };
        }

        if (form.Workflow is { } workflow)
        {
            if (workflow.Length > 0 && ProjectWorkflows.Known(workflow) is null) return (null, "The workflow is one of: " + string.Join(", ", ProjectWorkflows.All) + ".");
            made = made with { Workflow = workflow.Length == 0 ? null : workflow };
        }

        if (form.SafePluginMode is { } safe) made = made with { SafePluginMode = safe };
        if (form.PluginKeys is { } keys) made = made with { PluginKeys = ProjectPluginKeys.Known(keys) };
        if (form.Pulse is null) return (made, null);
        Dictionary<string, string> pulse = old.Pulse.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);   // a key this window does not ask stays
        foreach (Ample.Language.PulseSetting setting in Ample.Language.PulseOptions.Settings)
        {
            string said = form.Pulse.GetValueOrDefault(setting.Name, string.Empty).Trim();
            if (said.Length == 0) pulse.Remove(setting.Name);
            else if (Ample.Language.PulseOptions.Problem(setting.Name, said) is { } wrong) return (null, wrong);
            else pulse[setting.Name] = said;
        }

        bool same = pulse.Count == old.Pulse.Count && pulse.All(p => old.Pulse.GetValueOrDefault(p.Key) == p.Value);
        return (same ? made : made with { Pulse = pulse }, null);
    }
}

/// <summary>M2: Project &gt; Project settings: the AMPLE Redux budget and retention, the automatic clean-up and the default engine. Saved through the project's command path, like the server does.</summary>
public sealed class ProjectSettingsWindow : Window
{
    private readonly StudioSession session;
    private readonly TextBox budget = new() { MinWidth = 120 };
    private readonly TextBox full = new() { MinWidth = 120 };
    private readonly TextBox thinned = new() { MinWidth = 120 };
    private readonly TextBox leaf = new() { MinWidth = 120 };
    private readonly TextBox engine = new() { MinWidth = 200 };
    private readonly TextBlock problem = new() { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
    private readonly Dictionary<string, Func<string>> pulseSaid = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action<string>> pulseShow = new(StringComparer.Ordinal);
    private readonly ComboBox samples = new() { Width = 200 };
    private readonly ComboBox pluginKeys = new() { Width = 200 };
    private readonly ComboBox look = new() { Width = 200, ItemsSource = ProjectLooks.All };
    private readonly ComboBox workflow = new() { Width = 200, ItemsSource = new[] { "No preference", "AMPLE", "Nectar" }, SelectedIndex = 0 };
    private readonly CheckBox safePlugins = new() { Content = "Safe mode", VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel sourceControl = new();
    private SourceControlPreferencesPanel? sourcePreferences;
    private readonly ComboBox ownTools = new() { Width = 200 };
    private ProjectSettings? current;

    internal ProjectSettingsWindow(StudioSession session)
    {
        this.session = session;
        Title = "Project settings";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        FontSize = 12;
        StackPanel root = new() { Margin = new Thickness(16) };
        Row(root, "AMPLE Redux budget (GB)", budget);
        Row(root, "Full detail (days)", full);
        Row(root, "Thinned until (days)", thinned);
        Row(root, "Remove archived lines after (days, empty: only on request)", leaf);
        Row(root, "Default engine or plugin (empty: none)", engine);
        DockPanel lookRow = new() { Margin = new Thickness(0, 4, 0, 4) };
        DockPanel.SetDock(look, Dock.Right);
        lookRow.Children.Add(look);
        lookRow.Children.Add(new TextBlock { Text = "Look of the editor buttons", Width = 330, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        System.Windows.Automation.AutomationProperties.SetName(look, "Look of the editor buttons");
        root.Children.Add(lookRow);
        WorkflowRow(root);
        PulseRows(root);
        PluginRow(root);
        SampleRow(root);
        AssistantRow(root);
        root.Children.Add(sourceControl);
        ShowSourceControl();
        root.Children.Add(problem);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        Button save = new() { Content = "Save", Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
        Button cancel = new() { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        save.Click += async (_, _) => await SaveAsync();
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        // a scaled or small screen: the window stays inside it and scrolls
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = SystemParameters.WorkArea.Height - 80 };
        Loaded += async (_, _) => await LoadAsync();
    }

    // how the Studio is laid out for who opens this project; a person can switch it off in the settings (Workflow)
    private void WorkflowRow(StackPanel root)
    {
        DockPanel row = new() { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(workflow, Dock.Right);
        row.Children.Add(workflow);
        row.Children.Add(new TextBlock { Text = "Workflow for this project", Width = 330, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        System.Windows.Automation.AutomationProperties.SetName(workflow, "Workflow for this project");
        root.Children.Add(row);
        root.Children.Add(new TextBlock
        {
            Text = "The layout, the keys and the mouse while this project is open. Your songs stay the same.",
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 540,
            Opacity = 0.75,
            Margin = new Thickness(0, 2, 0, 6),
        });
    }

    // the project's defaults of live play: a choice or a number per setting, with what it does under it and on hover
    private void PulseRows(StackPanel root)
    {
        root.Children.Add(new TextBlock { Text = "Pulse (a song's own settings go before these)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4), Padding = new Thickness(0, 0, 0, 2) });
        foreach (Ample.Language.PulseSetting setting in Ample.Language.PulseOptions.Settings)
        {
            string label = "pulse." + setting.Name;
            FrameworkElement input;
            StackPanel icons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
            foreach (string mode in setting.Modes) icons.Children.Add(PulseIcons.InfoButton(mode, "Text"));
            TextBlock about = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 540, Opacity = 0.75, Margin = new Thickness(0, 2, 0, 6), Padding = new Thickness(0, 0, 0, 2) };
            if (setting.Values.Count > 0)
            {
                ComboBox box = new() { Width = 200 };
                box.Items.Add("(not set: " + setting.Default + ")");
                foreach (Ample.Language.PulseValue v in setting.Values) box.Items.Add(new ComboBoxItem { Content = v.Name, ToolTip = v.Text });
                void Describe() => about.Text = box.SelectedItem is ComboBoxItem { Content: string chosen }
                    ? setting.Values.First(v => v.Name == chosen).Text
                    : setting.Text;
                box.SelectionChanged += (_, _) => Describe();
                if (setting.Name == "mode")
                {
                    // the icon of the mode that holds, beside its name
                    Button chosenIcon = PulseIcons.InfoButton(setting.Default, "Text");
                    box.SelectionChanged += (_, _) => PulseIcons.SetMode(chosenIcon, box.SelectedItem is ComboBoxItem { Content: string chosen } ? chosen : setting.Default, "Text");
                    icons.Children.Add(chosenIcon);
                }

                pulseSaid[setting.Name] = () => box.SelectedItem is ComboBoxItem { Content: string chosen } ? chosen : string.Empty;
                pulseShow[setting.Name] = value =>
                {
                    box.SelectedIndex = Math.Max(0, setting.Values.ToList().FindIndex(v => v.Name == value) + 1);
                    Describe();
                };
                input = box;
            }
            else
            {
                TextBox box = new() { Width = 200 };
                about.Text = setting.Text + " Empty: " + setting.Default + ".";
                pulseSaid[setting.Name] = () => box.Text;
                pulseShow[setting.Name] = value => box.Text = value;
                input = box;
            }

            input.ToolTip = setting.Text;
            DockPanel row = new() { Margin = new Thickness(0, 4, 0, 0) };
            DockPanel.SetDock(input, Dock.Right);
            row.Children.Add(input);
            StackPanel name = new() { Orientation = Orientation.Horizontal, Width = 330, Margin = new Thickness(0, 0, 12, 0) };
            name.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, ToolTip = setting.Text, Padding = new Thickness(0, 0, 0, 2) });
            name.Children.Add(icons);
            row.Children.Add(name);
            System.Windows.Automation.AutomationProperties.SetName(input, label);
            root.Children.Add(row);
            root.Children.Add(about);
        }
    }

    // live plugins: Safe mode keeps the fixed buffer (the setting of the project, safePluginMode)
    private void PluginRow(StackPanel root)
    {
        root.Children.Add(new TextBlock { Text = "Plugin playback", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4), Padding = new Thickness(0, 0, 0, 2) });
        System.Windows.Automation.AutomationProperties.SetName(pluginKeys, MidiLive.PluginKeysChoice.Title);
        pluginKeys.Items.Add(new ComboBoxItem { Content = MidiLive.PluginKeysChoice.Labels[0].Label, ToolTip = MidiLive.PluginKeysChoice.SharedTip });
        pluginKeys.Items.Add(new ComboBoxItem { Content = MidiLive.PluginKeysChoice.Labels[1].Label, ToolTip = MidiLive.PluginKeysChoice.OwnTip });
        StackPanel keysRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        keysRow.Children.Add(new TextBlock { Text = MidiLive.PluginKeysChoice.Title, Width = 170, VerticalAlignment = VerticalAlignment.Center });
        keysRow.Children.Add(pluginKeys);
        root.Children.Add(keysRow);
        System.Windows.Automation.AutomationProperties.SetName(safePlugins, "Safe mode");
        root.Children.Add(safePlugins);
        root.Children.Add(new TextBlock
        {
            Text = PluginSafeModeText.Note,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 540,
            Opacity = 0.75,
            Margin = new Thickness(0, 2, 0, 6),
            Padding = new Thickness(0, 0, 0, 2),
        });
    }

    // the tools of the person's own Codex in this project: a system-user setting, so it is kept on this computer and a downloaded project cannot switch it on
    private void AssistantRow(StackPanel root)
    {
        root.Children.Add(new TextBlock { Text = "Assistant", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4), Padding = new Thickness(0, 0, 0, 2) });
        foreach (string choice in ProjectDefaults.OwnToolsChoices(AmpleHome.DefaultPath())) ownTools.Items.Add(choice);
        ownTools.SelectedIndex = ProjectDefaults.OwnToolsIndex(AmpleHome.DefaultPath(), session.ProjectRoot);
        System.Windows.Automation.AutomationProperties.SetName(ownTools, "Tools of my own Codex");
        DockPanel row = new() { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(ownTools, Dock.Right);
        row.Children.Add(ownTools);
        row.Children.Add(new TextBlock
        {
            Text = "Tools of my own Codex",
            Width = 330,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            Padding = new Thickness(0, 0, 0, 2),
        });
        root.Children.Add(row);
        root.Children.Add(new TextBlock
        {
            Text = ProjectDefaults.OwnToolsProjectNote,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 540,
            Opacity = 0.75,
            LineHeight = 18,
            Margin = new Thickness(0, 2, 0, 6),
            Padding = new Thickness(0, 0, 0, 2),
        });
    }

    // how the sample files are checked when a song opens: kept on this computer, not in the project
    private void SampleRow(StackPanel root)
    {
        foreach (string choice in new[] { "Check everything", "Size and date only" }) samples.Items.Add(choice);
        samples.SelectedIndex = (int)SampleCheckStore.Choice(session.ProjectRoot);
        DockPanel row = new() { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(samples, Dock.Right);
        row.Children.Add(samples);
        row.Children.Add(new TextBlock
        {
            Text = "Check samples when a song opens",
            Width = 330,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            Padding = new Thickness(0, 0, 0, 2),
            TextWrapping = TextWrapping.Wrap,
        });
        System.Windows.Automation.AutomationProperties.SetName(samples, "Check samples when a song opens");
        root.Children.Add(row);
        root.Children.Add(new TextBlock
        {
            Text = "Only for Pulse exact, dynamic and quick. Size and date only misses a sample replaced by one with the same size and date. "
                + "This choice stays on this computer.",
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 540,
            Opacity = 0.75,
            LineHeight = 18,
            Margin = new Thickness(0, 2, 0, 6),
            Padding = new Thickness(0, 0, 0, 2),
        });
    }

    /// <summary>Gets or sets what opens the wizard, or asks to turn source control off, for a window; null leaves the button out.</summary>
    internal Func<Window, Task>? ChangeSourceControl { get; set; }

    // on or off is kept in the project, the preferences on this computer: the same preferences as in the wizard, and the button that turns it on or off
    internal void ShowSourceControl()
    {
        SourceControlState state = session.SourceControl;
        sourceControl.Children.Clear();
        sourcePreferences = state.IsOn ? new SourceControlPreferencesPanel(session.ReadSourceControlPreferences()) : null;
        sourceControl.Children.Add(new TextBlock { Text = "Source control", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4), Padding = new Thickness(0, 0, 0, 2) });
        sourceControl.Children.Add(new TextBlock
        {
            Text = state.IsOn
                ? $"On, with {state.Provider!.Name}. On or off goes along with the project folder; these choices stay on this computer."
                : state.Reason ?? "Off. AMPLE makes no checkpoints for this project.",
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 540,
            Opacity = 0.75,
            Padding = new Thickness(0, 0, 0, 2),
        });
        if (sourcePreferences is not null) sourceControl.Children.Add(sourcePreferences);
        if (!state.IsOn && !state.CanTurnOn) return;
        string text = state.IsOn ? "Turn off source control…" : "Turn on source control…";
        Button change = new() { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        System.Windows.Automation.AutomationProperties.SetName(change, text);
        change.Click += async (_, _) =>
        {
            if (ChangeSourceControl is { } run) await run(this);
            ShowSourceControl();
        };
        sourceControl.Children.Add(change);
    }

    private static void Row(StackPanel root, string label, TextBox box)
    {
        DockPanel row = new() { Margin = new Thickness(0, 4, 0, 4) };
        box.Width = 200;
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = label, Width = 330, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        root.Children.Add(row);
    }

    internal void Show(ProjectSettings settings)
    {
        current = settings;
        ProjectSettingsForm form = ProjectSettingsRules.ToForm(settings);
        budget.Text = form.BudgetGb;
        full.Text = form.FullDetailDays;
        thinned.Text = form.ThinnedDays;
        leaf.Text = form.ArchivedLeafDays;
        engine.Text = form.DefaultEngine;
        look.SelectedItem = form.Look ?? ProjectLooks.Default;
        workflow.SelectedIndex = form.Workflow switch { Serendipity.Workflow.Ample => 1, Serendipity.Workflow.Nectar => 2, _ => 0 };
        safePlugins.IsChecked = form.SafePluginMode ?? false;
        pluginKeys.SelectedIndex = ProjectPluginKeys.Known(form.PluginKeys) == ProjectPluginKeys.Own ? 1 : 0;
        foreach ((string name, Action<string> show) in pulseShow) show(settings.Pulse.GetValueOrDefault(name, string.Empty));
    }

    private async Task LoadAsync()
    {
        try { Show(await session.ReadProjectSettingsAsync()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException) { problem.Text = "The settings could not be read: " + ex.Message; }
    }

    private async Task SaveAsync()
    {
        if (current is null) return;
        (ProjectSettings? next, string? error) = ProjectSettingsRules.Apply(current, new ProjectSettingsForm(budget.Text, full.Text, thinned.Text, leaf.Text, engine.Text)
        {
            Pulse = pulseSaid.ToDictionary(p => p.Key, p => p.Value(), StringComparer.Ordinal),
            Look = look.SelectedItem as string,
            Workflow = workflow.SelectedIndex switch { 1 => Serendipity.Workflow.Ample, 2 => Serendipity.Workflow.Nectar, _ => string.Empty },
            SafePluginMode = safePlugins.IsChecked == true,
            PluginKeys = pluginKeys.SelectedIndex == 1 ? ProjectPluginKeys.Own : ProjectPluginKeys.Shared,
        });
        if (next is null) { problem.Text = error ?? "That cannot be saved."; return; }
        SourceControlPreferences? wanted = sourcePreferences?.Read();
        if (wanted is not null && SourceControlWizardModel.PreferencesProblem(session.ProjectRoot, wanted) is { } wrong) { problem.Text = wrong; return; }
        try
        {
            ProjectDefaults.KeepOwnTools(AmpleHome.DefaultPath(), session.ProjectRoot, ownTools.SelectedIndex);
            await session.SaveProjectSettingsAsync(next, current);
            MidiLive.PluginKeysChoice.Told(session.ProjectRoot, next.PluginKeys);
            SampleChoice chosen = (SampleChoice)Math.Max(0, samples.SelectedIndex);
            SampleCheckStore.Remember(session.ProjectRoot, chosen);
            session.Fingerprints.Mode = SampleCheckStore.Mode(chosen);
            if (wanted is not null) session.ChangeSourceControlPreferences(wanted);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            problem.Text = "Could not save: " + ex.Message;
        }
    }
}
