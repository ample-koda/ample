using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// Project &gt; Project settings. The settings of the project that most people use come first under short headings, then the disk space and history, then one folded part
/// (Advanced) with the options of Pulse. Save, Cancel and the error text stand in a bar that stays in view; only the settings above it scroll. Saved through the
/// project's command path, like the server does.
/// </summary>
/// <remarks>
/// A new row of the ordinary part is one call of <c>AddRow</c> in the section it belongs to; a new option for the few goes in <c>AdvancedFold</c> the same way. The row's
/// field name goes in <c>fields</c> (with the fold it is in), so a refused value opens the fold and puts the focus there.
/// </remarks>
public sealed class ProjectSettingsWindow : Window
{
    private const double LabelWidth = 250;
    private const double NoteWidth = 600;
    private const double SectionGap = 16;   // the same space under every part, whatever it ends with

    private readonly StudioSession session;
    private readonly TextBox budget = new() { Width = 200 };
    private readonly TextBox full = new() { Width = 200 };
    private readonly TextBox summaries = new() { Width = 200 };
    private readonly TextBox archived = new() { Width = 200 };
    private readonly TextBox instrument = new() { Width = 200 };
    private readonly Controls.PathTextBlock problem = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly Dictionary<string, Func<string>> pulseSaid = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action<string>> pulseShow = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (FrameworkElement Control, Fold? Fold)> fields = new(StringComparer.Ordinal);
    private readonly ComboBox samples = new() { Width = 200 };
    private readonly ComboBox look = new() { Width = 200, ItemsSource = ProjectLooks.All };
    private readonly ComboBox workflow = new() { Width = 200, ItemsSource = new[] { "No preference", "AMPLE", "Nectar" }, SelectedIndex = 0 };
    private readonly ComboBox pluginKeys = new() { Width = 200 };
    private readonly ComboBox manyLines = new() { Width = 200 };
    private readonly ComboBox liveNotReady = new() { Width = 200 };
    private readonly TextBox manyFrom = new() { Width = 200, Text = ProjectManyLines.DefaultFrom.ToString(System.Globalization.CultureInfo.InvariantCulture) };
    private readonly CheckBox safePlugins = new() { Content = "Safe mode for live plugins", VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel sourceControl = new() { Margin = new Thickness(0, 0, 0, SectionGap) };
    private readonly Fold advanced = new("Advanced");
    private readonly Dictionary<string, Func<bool>> pulseDiffers = new(StringComparer.Ordinal);
    private readonly Border bar = new() { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 10, 16, 10) };
    private readonly Button save = new() { Content = "Save", Padding = new Thickness(14, 4, 14, 4), IsDefault = true, MinWidth = 76, IsEnabled = false };
    private readonly StackPanel settingsRoot = new() { Margin = new Thickness(16, 8, 16, 12), Width = 660 };   // one width, folded or not
    private readonly ScrollViewer settingsScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Grid page = new();
    private SourceControlPreferencesPanel? sourcePreferences;
    private readonly ComboBox ownTools = new() { Width = 200 };
    private ProjectSettings? current;

    internal ProjectSettingsWindow(StudioSession session)
    {
        this.session = session;
        Title = "Project settings";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanResize;
        MinWidth = 520;
        MinHeight = 320;
        // a scaled or small screen: the window stays inside it, the settings scroll and the bar below them does not
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 40);
        MaxWidth = Math.Max(MinWidth, SystemParameters.WorkArea.Width - 40);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(problem, System.Windows.Automation.AutomationLiveSetting.Assertive);
        System.Windows.Automation.AutomationProperties.SetName(problem, "Problem");
        FontSize = 12;
        StackPanel root = settingsRoot;
        WorkflowRows(root);
        PluginRows(root);
        SampleRow(root);
        root.Children.Add(sourceControl);
        ShowSourceControl();
        AssistantRow(root);
        StorageRows(root);
        AdvancedFold(root);
        root.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => advanced.Refresh()));
        root.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => advanced.Refresh()));

        Button cancel = new() { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true, MinWidth = 76 };
        System.Windows.Automation.AutomationProperties.SetName(save, "Save");
        System.Windows.Automation.AutomationProperties.SetName(cancel, "Cancel");
        save.Click += async (_, _) => await SaveAsync();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        DockPanel barContent = new() { LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Right);
        barContent.Children.Add(buttons);
        barContent.Children.Add(problem);
        bar.Child = barContent;
        bar.SetResourceReference(Border.BorderBrushProperty, "Line");
        bar.SetResourceReference(Border.BackgroundProperty, "Chrome");
        Grid.SetRow(bar, 1);
        settingsScroll.Content = root;
        // one width from the start on, with room for the bar that comes when Advanced opens
        Loaded += (_, _) =>
        {
            double wide = ActualWidth + (settingsScroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 0 : SystemParameters.VerticalScrollBarWidth);
            SizeToContent = SizeToContent.Height;
            Width = wide;
        };
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.Children.Add(settingsScroll);
        page.Children.Add(bar);
        Content = page;
        // what a person sees before the project is read: the defaults, never an empty choice; Save waits until the project is read
        look.SelectedItem = ProjectLooks.Default;
        foreach (Action<string> show in pulseShow.Values) show(string.Empty);
        advanced.Expanded += (_, _) => RevealAdvanced();
        Loaded += async (_, _) => await LoadAsync();
    }

    // an opened fold that lies below the part in view is scrolled to, so what it holds is seen
    private void RevealAdvanced()
    {
        UpdateLayout();
        settingsScroll.ScrollToVerticalOffset(advanced.TransformToAncestor(settingsRoot).Transform(new Point(0, 0)).Y);
    }

    /// <summary>Gets the fold with the options that few people change.</summary>
    internal Expander AdvancedPart => advanced;

    /// <summary>Gets the bar with Save, Cancel and the error text; it does not scroll.</summary>
    internal FrameworkElement ButtonBar => bar;

    /// <summary>Gets the part that scrolls.</summary>
    internal ScrollViewer SettingsScroll => settingsScroll;

    /// <summary>Gets the part of the window with the settings and the bar (the content of the window may have a frame of the theme around it).</summary>
    internal FrameworkElement Page => page;

    // how the Studio is laid out for who opens this project; a person can switch it off in the settings (Workflow)
    private void WorkflowRows(StackPanel root)
    {
        StackPanel part = Section(root, "Workflow and look");
        AddRow(part, ProjectSettingsText.Workflow, workflow, null, "The layout, the keys and the mouse while this project is open. Your songs stay the same.", ProjectSettingsField.Workflow);
        AddRow(part, ProjectSettingsText.Look, look, null, null, ProjectSettingsField.Look);
        foreach ((string value, string label, string tip) in ManyLines.Choices) manyLines.Items.Add(new ComboBoxItem { Content = label, Tag = value, ToolTip = tip });
        manyLines.SelectedIndex = 0;   // what a project without the setting has
        AddRow(part, ProjectSettingsText.ManyLines, manyLines, null, "How the Playlist and the mixer show a song with many lines. The sound stays the same.", null);
        AddRow(part, ProjectSettingsText.ManyLinesFrom, manyFrom, "lines", null, ProjectSettingsField.ManyLinesFrom);
        foreach ((string value, string label, string tip) in ProjectLiveNotReady.Choices) liveNotReady.Items.Add(new ComboBoxItem { Content = label, Tag = value, ToolTip = tip });
        liveNotReady.SelectedIndex = 0;   // what a project without the setting has
        AddRow(part, ProjectLiveNotReady.Label, liveNotReady, null, ProjectLiveNotReady.Help, null);
    }

    // the project's defaults of live play: a choice or a number per setting, with what it does under it and on hover
    private void AdvancedFold(StackPanel root)
    {
        StackPanel inside = new() { Margin = new Thickness(8, 0, 0, 4) };
        inside.Children.Add(Heading("History clean-up", 0));
        AddRow(inside, ProjectSettingsText.ArchivedLines, archived, "days; empty: not set", "AMPLE does not remove anything by itself yet. This number is kept in the project for when it does.", ProjectSettingsField.ArchivedLines, null, advanced);
        inside.Children.Add(Heading("Live play (Pulse)", 16));
        inside.Children.Add(Note("These are the defaults for every song in this project. A song's own settings go before them."));
        foreach (Ample.Language.PulseSetting setting in Ample.Language.PulseOptions.Settings)
        {
            string title = PulseTitles.Of(setting.Name);
            string? unit = PulseTitles.Unit(setting.Name);
            FrameworkElement input;
            StackPanel icons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
            foreach (string mode in setting.Modes) icons.Children.Add(PulseIcons.InfoButton(mode, "Text"));
            TextBlock about = Note(string.Empty);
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

            pulseDiffers[setting.Name] = () => pulseSaid[setting.Name]().Trim() is { Length: > 0 } said && said != setting.Default;
            input.ToolTip = setting.Text;
            AddRow(inside, title, input, unit, null, ProjectSettingsField.Pulse(setting.Name), icons, advanced);
            inside.Children.Add(about);
        }

        advanced.Content = inside;
        advanced.Differing = () => pulseDiffers.Count(p => p.Value()) + (archived.Text.Trim().Length > 0 ? 1 : 0);
        advanced.Refresh();
        Border line = new() { Height = 1, Margin = new Thickness(0, 0, 0, 8) };
        line.SetResourceReference(Border.BackgroundProperty, "Line");
        root.Children.Add(line);
        root.Children.Add(advanced);
    }

    // live plugins: Safe mode keeps the fixed buffer (the setting of the project, safePluginMode)
    private void PluginRows(StackPanel root)
    {
        StackPanel part = Section(root, "Instruments and plugins");
        AddRow(part, ProjectSettingsText.Instrument, instrument, "empty: none", "A block or song that names its own always wins.", ProjectSettingsField.Instrument);
        pluginKeys.Items.Add(new ComboBoxItem { Content = MidiLive.PluginKeysChoice.Labels[0].Label, ToolTip = MidiLive.PluginKeysChoice.SharedTip });
        pluginKeys.Items.Add(new ComboBoxItem { Content = MidiLive.PluginKeysChoice.Labels[1].Label, ToolTip = MidiLive.PluginKeysChoice.OwnTip });
        pluginKeys.SelectedIndex = 0;   // what a project without the setting has
        AddRow(part, MidiLive.PluginKeysChoice.Title, pluginKeys, null, null, null);
        System.Windows.Automation.AutomationProperties.SetName(safePlugins, "Safe mode for live plugins");
        safePlugins.Margin = new Thickness(0, 8, 0, 0);
        part.Children.Add(safePlugins);
        part.Children.Add(Note(PluginSafeModeText.Note));
        part.Children.Add(new TextBlock { Text = "Plugin rules of this project", Margin = new Thickness(0, 12, 0, 4), FontWeight = FontWeights.SemiBold });
        StackPanel rules = new();
        System.Windows.Automation.AutomationProperties.SetAutomationId(rules, "PluginRulesList");
        part.Children.Add(rules);
        ShowPluginRules(rules);
    }

    // the project list of plugin rules (built-in rules are not listed); a row is removed at once
    private void ShowPluginRules(StackPanel rules)
    {
        rules.Children.Clear();
        IReadOnlyList<Ample.Plugins.Standard.PluginRuleEntry> list = Ample.Plugins.Standard.PluginRules.ReadProject(session.ProjectRoot);
        if (list.Count == 0) rules.Children.Add(new TextBlock { Text = "No rules", Opacity = 0.7 });
        foreach (Ample.Plugins.Standard.PluginRuleEntry entry in list)
        {
            string pattern = entry.Match[0];
            DockPanel row = new() { Margin = new Thickness(0, 2, 0, 2) };
            Button remove = new() { Content = "Remove", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(remove, "Remove " + pattern);
            remove.Click += (_, _) =>
            {
                Ample.Plugins.Standard.PluginRules.RemoveProject(session.ProjectRoot, pattern);
                ShowPluginRules(rules);
            };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            string said = string.Join(", ", new[] { entry.Check is { } c ? "check " + c : null, entry.Notice is { } n ? "notice " + n : null }.Where(x => x is not null));
            row.Children.Add(new TextBlock { Text = (entry.Name ?? pattern) + ": " + said, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            rules.Children.Add(row);
        }
    }

    // the tools of the person's own Codex in this project: a system-user setting, so it is kept on this computer and a downloaded project cannot switch it on
    private void AssistantRow(StackPanel root)
    {
        StackPanel part = Section(root, "Assistant");
        foreach (string choice in ProjectDefaults.OwnToolsChoices(AmpleHome.DefaultPath())) ownTools.Items.Add(choice);
        ownTools.SelectedIndex = ProjectDefaults.OwnToolsIndex(AmpleHome.DefaultPath(), session.ProjectRoot);
        AddRow(part, "Tools of my own Codex", ownTools, null, ProjectDefaults.OwnToolsProjectNote, null);
    }

    // how the sample files are checked when a song opens: kept on this computer, not in the project
    private void SampleRow(StackPanel root)
    {
        StackPanel part = Section(root, "Samples");
        foreach (string choice in new[] { "Check everything", "Size and date only" }) samples.Items.Add(choice);
        samples.SelectedIndex = (int)SampleCheckStore.Choice(session.ProjectRoot);
        AddRow(
            part,
            "Check samples when a song opens",
            samples,
            null,
            "Only for Pulse exact, dynamic and quick. Size and date only misses a sample replaced by one with the same size and date. This choice stays on this computer.",
            null);
    }

    // the disk space of the history of this project (AMPLE Redux) and how long it keeps what
    private void StorageRows(StackPanel root)
    {
        StackPanel part = Section(root, "Storage and history");
        AddRow(part, ProjectSettingsText.Budget, budget, "GB", "How much disk space the history of this project (AMPLE Redux) may use. It counts when you clean up the history.", ProjectSettingsField.Budget);
        AddRow(part, ProjectSettingsText.FullDetail, full, "days", "Newer history keeps every detail. Older history is cut down to a summary when you clean up.", ProjectSettingsField.FullDetail);
        AddRow(part, ProjectSettingsText.Summaries, summaries, "days, at least as many as full detail", "When you clean up the history, a summary is deleted once it is older than the full detail days plus these days.", ProjectSettingsField.Summaries);
    }

    /// <summary>Gets or sets what opens the wizard, or asks to turn source control off, for a window; null leaves the button out.</summary>
    internal Func<Window, Task>? ChangeSourceControl { get; set; }

    // on or off is kept in the project, the preferences on this computer: the same preferences as in the wizard, and the button that turns it on or off
    internal void ShowSourceControl()
    {
        SourceControlState state = session.SourceControl;
        sourceControl.Children.Clear();
        sourcePreferences = state.IsOn ? new SourceControlPreferencesPanel(session.ReadSourceControlPreferences()) : null;
        sourceControl.Children.Add(Heading("Source control", 0));
        sourceControl.Children.Add(Note(state.IsOn
            ? $"On, with {state.Provider!.Name}. On or off goes along with the project folder; these choices stay on this computer."
            : state.Reason ?? "Off. AMPLE makes no checkpoints for this project."));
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

    private static TextBlock Heading(string text, double above)
    {
        TextBlock heading = new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, above, 0, 2), Padding = new Thickness(0, 0, 0, 2) };
        System.Windows.Automation.AutomationProperties.SetName(heading, text);
        return heading;
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = NoteWidth,
        HorizontalAlignment = HorizontalAlignment.Left,
        Opacity = 0.75,
        LineHeight = 18,
        Margin = new Thickness(0, 2, 0, 0),
    };

    private static StackPanel Section(StackPanel root, string heading)
    {
        StackPanel part = new() { Margin = new Thickness(0, 0, 0, SectionGap) };
        part.Children.Add(Heading(heading, 0));
        root.Children.Add(part);
        return part;
    }

    // a name on the left, the field, then a unit or what empty means beside it; one short sentence under it when the name does not say enough
    private void AddRow(StackPanel part, string title, FrameworkElement input, string? hint, string? note, string? field, UIElement? besideName = null, Fold? fold = null)
    {
        Grid row = new() { Margin = new Thickness(0, 6, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
        StackPanel name = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0) };
        name.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = LabelWidth - 24 });
        if (besideName is not null) name.Children.Add(besideName);
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(input, 1);
        input.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(name);
        row.Children.Add(input);
        if (hint is not null)
        {
            TextBlock beside = new() { Text = hint, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(beside, 2);
            row.Children.Add(beside);
        }

        System.Windows.Automation.AutomationProperties.SetName(input, hint is null || input is not TextBox ? title : $"{title} ({hint})");
        if (field is not null) fields[field] = (input, fold);
        part.Children.Add(row);
        if (note is not null) part.Children.Add(Note(note));
    }

    internal void Show(ProjectSettings settings)
    {
        current = settings;
        save.IsEnabled = true;
        ProjectSettingsForm form = ProjectSettingsRules.ToForm(settings);
        budget.Text = form.BudgetGb;
        full.Text = form.FullDetailDays;
        summaries.Text = form.ThinnedDays;
        archived.Text = form.ArchivedLeafDays;
        instrument.Text = form.DefaultEngine;
        look.SelectedItem = form.Look ?? ProjectLooks.Default;
        workflow.SelectedIndex = form.Workflow switch { Serendipity.Workflow.Ample => 1, Serendipity.Workflow.Nectar => 2, _ => 0 };
        safePlugins.IsChecked = form.SafePluginMode ?? false;
        pluginKeys.SelectedIndex = ProjectPluginKeys.Known(form.PluginKeys) == ProjectPluginKeys.Own ? 1 : 0;
        manyLines.SelectedIndex = Math.Max(0, ManyLines.Choices.ToList().FindIndex(c => c.Value == form.ManyLines));
        manyFrom.Text = form.ManyLinesFrom ?? string.Empty;
        liveNotReady.SelectedIndex = Math.Max(0, ProjectLiveNotReady.Choices.ToList().FindIndex(c => c.Value == form.LiveNotReady));
        foreach ((string name, Action<string> show) in pulseShow) show(settings.Pulse.GetValueOrDefault(name, string.Empty));
        advanced.Refresh();
    }

    private async Task LoadAsync()
    {
        try { Show(await session.ReadProjectSettingsAsync()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException) { problem.Text = "The settings could not be read: " + ex.Message; }
    }

    // says what is wrong; a field inside the folded part opens it, and the focus goes to the field
    private void Refuse(string text, string? field)
    {
        problem.Text = text;
        if (field is null || !fields.TryGetValue(field, out (FrameworkElement Control, Fold? Fold) where)) return;
        if (where.Fold is { } fold) fold.IsExpanded = true;
        UpdateLayout();
        where.Control.BringIntoView();
        where.Control.Focus();
    }

    private async Task SaveAsync()
    {
        if (current is null) return;
        (ProjectSettings? next, string? error, string? field) = ProjectSettingsRules.Check(current, new ProjectSettingsForm(budget.Text, full.Text, summaries.Text, archived.Text, instrument.Text)
        {
            Pulse = pulseSaid.ToDictionary(p => p.Key, p => p.Value(), StringComparer.Ordinal),
            Look = look.SelectedItem as string,
            Workflow = workflow.SelectedIndex switch { 1 => Serendipity.Workflow.Ample, 2 => Serendipity.Workflow.Nectar, _ => string.Empty },
            SafePluginMode = safePlugins.IsChecked == true,
            PluginKeys = pluginKeys.SelectedIndex == 1 ? ProjectPluginKeys.Own : ProjectPluginKeys.Shared,
            ManyLines = ManyLines.Choices[Math.Max(0, manyLines.SelectedIndex)].Value,
            ManyLinesFrom = manyFrom.Text,
            LiveNotReady = ProjectLiveNotReady.Choices[Math.Max(0, liveNotReady.SelectedIndex)].Value,
        });
        if (next is null) { Refuse(error ?? "That cannot be saved.", field); return; }
        SourceControlPreferences? wanted = sourcePreferences?.Read();
        if (wanted is not null && SourceControlWizardModel.PreferencesProblem(session.ProjectRoot, wanted) is { } wrong) { problem.Text = wrong; return; }
        try
        {
            await session.SaveProjectSettingsAsync(next, current);
            ProjectDefaults.KeepOwnTools(AmpleHome.DefaultPath(), session.ProjectRoot, ownTools.SelectedIndex);   // after the project: a save that fails gives no right
            MidiLive.PluginKeysChoice.Told(session.ProjectRoot, next.PluginKeys);
            ManyLines.Use(next.ManyLines, next.ManyLinesFrom);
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

    /// <summary>A fold that starts closed, opens with the mouse, Space and Enter, tells a screen reader its state (the expand and collapse pattern) and says in its heading how many of its settings differ from the default.</summary>
    internal sealed class Fold : Expander
    {
        private readonly string title;

        internal Fold(string title)
        {
            this.title = title;
            Focusable = true;
            IsExpanded = false;
            Margin = new Thickness(0, 0, 0, 4);
            SetResourceReference(ForegroundProperty, "Text");
            Refresh();
        }

        /// <summary>Gets or sets how many settings inside differ from the default.</summary>
        internal Func<int>? Differing { get; set; }

        /// <summary>Gets the heading as it is shown now.</summary>
        internal string Heading => Header as string ?? title;

        /// <summary>Writes the heading again: the name, and how many settings inside differ from the default.</summary>
        internal void Refresh()
        {
            int n = Differing?.Invoke() ?? 0;
            Header = n == 0 ? title : $"{title} ({n} changed)";
            System.Windows.Automation.AutomationProperties.SetName(this, (string)Header);
            System.Windows.Automation.AutomationProperties.SetAutomationId(this, "project-settings-advanced");
        }

        /// <summary>Opens or closes the fold for Space and Enter.</summary>
        /// <param name="key">The key.</param>
        /// <returns>True when the key was for the fold.</returns>
        internal bool Press(Key key)
        {
            if (key is not (Key.Space or Key.Enter)) return false;
            IsExpanded = !IsExpanded;
            return true;
        }

        /// <inheritdoc/>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (ReferenceEquals(e.OriginalSource, this) && Press(e.Key)) e.Handled = true;
            else base.OnKeyDown(e);
        }
    }
}
