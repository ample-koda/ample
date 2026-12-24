using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity.Plugins;

/// <summary>
/// The editor window of a plugin instrument or of the built-in cat (miauw): preset and pages of controls as the plugin declares them, and its avatar. It follows the
/// song, so a change in the text shows here and a change here is one change of the text (Undo works). The cat has no preset line: a preset writes its values.
/// </summary>
public sealed class PluginEditorWindow : Window
{
    private readonly SongDocument doc;
    private readonly string block;
    private readonly TabControl tabs = new();
    private readonly ComboBox preset = new() { MinWidth = 160 };
    private readonly TextBlock status = new() { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private bool filling;

    internal PluginEditorWindow(SongDocument doc, string block)
    {
        this.doc = doc;
        this.block = block;
        Title = (doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == block)?.Type == MiauwPlugin.BlockType ? "Cat · " : "Plugin editor · ") + block;
        Width = 640;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        StackPanel head = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
        head.Children.Add(new TextBlock { Text = "Preset ", VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gainsboro });
        head.Children.Add(preset);
        Button reset = new()
        {
            Content = "Remove my settings",
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(8, 2, 8, 2),
            ToolTip = "Take every parameter line away: only the preset is left"
        };
        reset.Click += (_, _) => Reset();
        head.Children.Add(reset);
        head.Children.Add(status);
        status.Foreground = Brushes.Gray;
        System.Windows.Automation.AutomationProperties.SetName(preset, "Preset");
        preset.SelectionChanged += (_, _) =>
        {
            if (filling || preset.SelectedItem is not string chosen) return;
            if (Node is { Type: MiauwPlugin.BlockType }) ApplyPreset(chosen);
            else doc.SetParameter(block, "preset", chosen == "(none)" ? string.Empty : "\"" + chosen + "\"");
        };
        DockPanel root = new();
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        root.Children.Add(tabs);
        Content = root;
        doc.Checked += Follow;
        Closed += (_, _) => doc.Checked -= Follow;
        Refresh();
    }

    private BlockNode? Node => doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == block && b.Type is PluginSchema.BlockType or PluginSchema.EffectType or MiauwPlugin.BlockType);

    private void Follow(IReadOnlyList<Diagnostic> problems) => Dispatcher.BeginInvoke(Refresh);

    /// <summary>Draws the controls again from the song.</summary>
    internal void Refresh()
    {
        if (Node is not { } node) { Close(); return; }
        string Line(string name) => StandardHost.Value(node, name);
        if (doc.InstalledFor(node) is not { } plugin)
        {
            tabs.Items.Clear();
            status.Text = StandardPlugins.Missing(PluginCatalog.Plugins, Line("plugin"), Line("version"));
            return;
        }

        plugin = plugin with { Pages = PluginLayouts.Pages(plugin, doc.ProjectRoot) };
        status.Text = plugin.BuiltIn ? string.Empty : $"{plugin.Name} {plugin.Version} · {plugin.Licence}";
        filling = true;
        try
        {
            preset.ItemsSource = new[] { "(none)" }.Concat(plugin.Presets.Keys).ToList();
            preset.SelectedItem = plugin.BuiltIn ? MiauwPlugin.PresetOf(node)
                : plugin.Presets.Keys.FirstOrDefault(k => string.Equals(k, Line("preset"), StringComparison.OrdinalIgnoreCase)) ?? "(none)";
        }
        finally
        {
            filling = false;
        }
        int selected = Math.Max(0, tabs.SelectedIndex);
        IReadOnlyDictionary<string, UiSpec> ui = PluginControls.UiOf(Node, doc.Parsed, doc.ProjectParameterUi());
        tabs.Items.Clear();
        foreach (PluginPage page in PluginControls.Pages(plugin))
        {
            FrameworkElement controls = PluginControls.Build(plugin, page.Sections, Line, changes => Dispatcher.BeginInvoke(() => doc.SetParameters(block, changes)),
                ui, p => doc.ConfigureControl(block, plugin, p), SongLearn.For(doc, block), block);
            tabs.Items.Add(new TabItem { Header = page.Title, Content = new ScrollViewer { Content = controls, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        }

        if (plugin.Params.Count > PluginControls.LargePlugin) tabs.Items.Add(SearchTab(plugin, Line));
        tabs.SelectedIndex = Math.Min(selected, tabs.Items.Count - 1);
    }

    // every parameter of a big plugin by search: the first matches as controls
    private TabItem SearchTab(InstalledPlugin plugin, Func<string, string> line)
    {
        TextBox query = new() { Margin = new Thickness(8), MinWidth = 220 };
        System.Windows.Automation.AutomationProperties.SetName(query, "Search parameters");
        ContentControl results = new();
        void Show()
        {
            IReadOnlyDictionary<string, UiSpec> ui = PluginControls.UiOf(Node, doc.Parsed, doc.ProjectParameterUi());
            string text = query.Text.Trim();
            List<string> ids = [.. plugin.Params.Where(p => text.Length > 0 && (p.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                || p.Group.Contains(text, StringComparison.OrdinalIgnoreCase))).Take(40).Select(p => p.Id)];
            results.Content = ids.Count == 0 ? new TextBlock { Text = text.Length == 0 ? string.Empty : "No parameter", Margin = new Thickness(8), Foreground = Brushes.Gray }
                : PluginControls.Build(plugin, [new PluginSection(string.Empty, ids, [])], line, changes => Dispatcher.BeginInvoke(() => doc.SetParameters(block, changes)),
                ui, p => doc.ConfigureControl(block, plugin, p), SongLearn.For(doc, block), block);
        }

        query.TextChanged += (_, _) => Show();
        DockPanel panel = new();
        DockPanel.SetDock(query, Dock.Top);
        panel.Children.Add(query);
        panel.Children.Add(new ScrollViewer { Content = results, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return new TabItem { Header = "Search", Content = panel };
    }

    internal void ShowPage(int page) => tabs.SelectedIndex = Math.Clamp(page, 0, Math.Max(0, tabs.Items.Count - 1));

    private void Reset()
    {
        if (Node is not { } node || doc.InstalledFor(node) is not { } plugin) return;
        List<(string, string)> removed = [.. plugin.Params.Select(p => plugin.LineOf(p.Id)).Append("settings")
            .Where(line => node.Parameters.Any(p => p.Name == line)).Select(line => (line, string.Empty))];
        if (removed.Count > 0) doc.SetParameters(block, removed);
    }

    private void ApplyPreset(string chosen)
    {
        if (Node is not { } node) return;
        if (MiauwPlugin.PresetChanges(node, chosen) is { Count: > 0 } changes) doc.SetParameters(block, changes);
    }
}
