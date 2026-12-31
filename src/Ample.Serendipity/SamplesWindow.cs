using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Samples, sample sets and packs (plan/native-studio-gaps.md I11, the web's sample-set field, <c>setinfo</c> and pack files): the sample sets of the project with their
/// voices, layers and round robins, each file heard with ▶; the WAV files of the installed packs, searched and heard; and "Use for the chosen block", which writes the
/// set (or the pack file) into the sample-set or file parameter of the block that is chosen on the board, as one change.
/// </summary>
public sealed class SamplesWindow : Window
{
    private readonly SongDocument song;
    private readonly ListBox sets = new() { MinHeight = 240 };
    private readonly StackPanel setFiles = new() { Margin = new Thickness(10, 0, 0, 0) };
    private readonly ListBox packs = new() { MinHeight = 240 };
    private readonly TextBox packSearch = new() { MinWidth = 220, Margin = new Thickness(0, 0, 6, 6) };
    private readonly Controls.PathTextBlock status = new() { Margin = new Thickness(10, 4, 10, 8), TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
    private IReadOnlyList<string> allPacks = [];

    /// <summary>Initializes a new instance of the <see cref="SamplesWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    public SamplesWindow(SongDocument song)
    {
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        Title = "Choose a sample";
        Width = 860;
        Height = 600;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(sets, "Sample sets");
        sets.SelectionChanged += (_, _) => ShowSet(sets.SelectedItem as SetItem);
        Grid setGrid = new() { Margin = new Thickness(10) };
        setGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        setGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ScrollViewer files = new() { Content = setFiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(files, 1);
        setGrid.Children.Add(sets);
        setGrid.Children.Add(files);
        AutomationProperties.SetName(packSearch, "Search pack files");
        packSearch.TextChanged += (_, _) => FilterPacks();
        AutomationProperties.SetName(packs, "Pack files");
        WrapPanel packTools = new();
        packTools.Children.Add(Act("▶ Hear", "Hear the pack file", () =>
        {
            if (packs.SelectedItem is string value) Hear(value);
        }));
        packTools.Children.Add(Act("Use for the chosen block", "Use the pack file for the chosen block", () =>
        {
            if (packs.SelectedItem is string value) Use(value, file: true);
        }));
        DockPanel packTab = new() { Margin = new Thickness(10) };
        DockPanel.SetDock(packSearch, Dock.Top);
        DockPanel.SetDock(packTools, Dock.Bottom);
        packTab.Children.Add(packSearch);
        packTab.Children.Add(packTools);
        packTab.Children.Add(packs);
        TabControl tabs = new();
        tabs.Items.Add(new TabItem { Header = "Sample sets of the project", Content = setGrid });
        tabs.Items.Add(new TabItem { Header = "Packs", Content = packTab });
        DockPanel root = new();
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        root.Children.Add(tabs);
        Content = root;
        Loaded += async (_, _) =>
        {
            string project = song.ProjectRoot;
            IReadOnlyList<SampleSetInfo> found = await Task.Run(() => SampleLibrary.Sets(project)).ConfigureAwait(true);
            sets.ItemsSource = found.Select(s => new SetItem(s)).ToList();
            allPacks = await Task.Run(() => SampleLibrary.PackFiles(project)).ConfigureAwait(true);
            FilterPacks();
            status.Text = $"{found.Count} sample set(s) in the project, {allPacks.Count} pack file(s) installed.";
        };
    }

    private void FilterPacks()
    {
        string q = packSearch.Text.Trim();
        packs.ItemsSource = allPacks.Where(p => q.Length == 0 || p.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(300).ToList();
    }

    private void ShowSet(SetItem? item)
    {
        setFiles.Children.Clear();
        if (item is null) return;
        SampleSetInfo s = item.Set;
        // path-ok: a folder of the project, written from its root
        setFiles.Children.Add(new TextBlock { Text = s.Folder, FontWeight = FontWeights.Bold, FontSize = 14 });
        setFiles.Children.Add(new TextBlock
        {
            Text = $"{s.Files.Count} voice(s){(s.Notes > 0 ? $", {s.Notes} named after a note (a pitched set)" : string.Empty)}; up to {s.Layers} layer(s) and {s.RoundRobins} round robin(s).",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85,
            Margin = new Thickness(0, 2, 0, 6),
        });
        setFiles.Children.Add(Act("Use this set for the chosen block", "Use the set for the chosen block", () => Use(s.Folder, file: false)));
        foreach (string name in s.Files)
        {
            WrapPanel line = new() { Margin = new Thickness(0, 1, 0, 1) };
            line.Children.Add(Act("▶", "Hear " + name, () => Hear(s.Folder + "/" + name + ".wav")));
            line.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            setFiles.Children.Add(line);
        }
    }

    private void Hear(string value)
    {
        if (SampleLibrary.Read(song.ProjectRoot, value) is not { } wav)
        {
            status.Text = $"{value} cannot be heard (not found, a layered name, or not a small WAV).";
            return;
        }

        NotePreview.Shared.PlaySound(wav, 60, 100);
        status.Text = "Hearing " + value + ".";
    }

    // the sample-set (or file) parameter of the chosen block gets the value, as one change
    private void Use(string value, bool file)
    {
        if (song.SelectedNode is not { } node || !song.Session.Spec.Templates.TryGetValue(node.Type, out TemplateSpec? template))
        {
            status.Text = "Choose a block on the board first.";
            return;
        }

        TemplateParameterSpec? target = template.ParameterSpecs.Values.FirstOrDefault(p => file ? p.Kind == "file" : p.Kind == "sampleset")
            ?? (file ? null : template.ParameterSpecs.Values.FirstOrDefault(p => p.Name is "kit" or "set"));
        if (target is null)
        {
            status.Text = $"{node.Name} ({node.Type}) has no {(file ? "file" : "sample set")} parameter.";
            return;
        }

        song.SetParameter(node.Name, target.Name, SpeechModel.Quote(value));
        status.Text = $"{node.Name} {target.Name} is {value} now.";
    }

    private static Button Act(string text, string name, Action run)
    {
        Button button = new() { Content = text, Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 6, 2), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => run();
        return button;
    }

    private sealed record SetItem(SampleSetInfo Set)
    {
        public override string ToString() => $"{Set.Folder}  ({Set.Files.Count})";
    }
}
