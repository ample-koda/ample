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
    private readonly ComboBox look = new() { Width = 200, ItemsSource = ProjectLooks.All };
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
        PulseRows(root);
        SampleRow(root);
        AssistantRow(root);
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
        });
        if (next is null) { problem.Text = error ?? "That cannot be saved."; return; }
        try
        {
            ProjectDefaults.KeepOwnTools(AmpleHome.DefaultPath(), session.ProjectRoot, ownTools.SelectedIndex);
            await session.SaveProjectSettingsAsync(next, current);
            SampleChoice chosen = (SampleChoice)Math.Max(0, samples.SelectedIndex);
            SampleCheckStore.Remember(session.ProjectRoot, chosen);
            session.Fingerprints.Mode = SampleCheckStore.Mode(chosen);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            problem.Text = "Could not save: " + ex.Message;
        }
    }
}
