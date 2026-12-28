using System.Windows;
using System.Windows.Controls;
using Ample.Language;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity;

/// <summary>The controls of a plugin instrument or of the built-in cat (miauw) in the properties: knobs, sliders and choices as the plugin declares them.</summary>
public sealed partial class PropertiesPanel
{
    private InstalledPlugin? PluginOfBlock()
    {
        if (blockType == MiauwPlugin.BlockType) return MiauwPlugin.Description;
        if (blockType is not ("plugin-instrument" or "plugin-effect")) return null;
        string Line(string name) => written.GetValueOrDefault(name, string.Empty).Trim().Trim('"');
        if (owner?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } node && StandardHost.Value(node, "plugin") == Line("plugin")) return owner.InstalledFor(node);
        return PluginCatalog.Find(Line("plugin"), Line("version"))
            ?.With(Vst3Host.IsLegacy(Line("plugin"), Line(Vst3Host.Parameter), AmpleVersions.Of(owner?.Parsed?.Project)));
    }

    partial void PluginLaidOut(ref ISet<string> laidOut)
    {
        if (PluginOfBlock() is { } plugin) laidOut = plugin.Params.Select(p => plugin.LineOf(p.Id)).ToHashSet(StringComparer.Ordinal);
    }

    // the controls of a plugin come under the rows of the block itself (plugin, version, preset, gain)
    partial void AddPluginRow(Grid table, ref int row)
    {
        if (PluginOfBlock() is { } plugin) row = AddPluginControls(table, row, plugin);
    }

    private int AddPluginControls(Grid table, int row, InstalledPlugin plugin)
    {
        SongDocument target = owner!;
        string name = block!;
        PanelStamp made = stamp;
        IReadOnlyDictionary<string, string> values = written;
        string Line(string key) => values.TryGetValue(key, out string? v) ? v.Trim().Trim('"') : string.Empty;
        StackPanel panel = new();
        Button editor = new()
        {
            Content = plugin.BuiltIn ? "Miauw…" : "Plugin editor…",
            Margin = new Thickness(6, 4, 6, 0),
            Padding = new Thickness(8, 2, 8, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        editor.Click += (_, _) =>
        {
            if (plugin.BuiltIn) target.OpenCatWindow(name);
            else target.OpenPluginEditor(name);
        };
        panel.Children.Add(editor);
        panel.Children.Add(PluginControls.Build(plugin, PluginControls.QuickSections(plugin), Line, changes =>
        {
            Write(target, made, () => target.SetParameters(name, changes));
        }, PluginControls.UiOf(target.Parsed?.Blocks.FirstOrDefault(b => b.Name == name), target.Parsed, target.ProjectParameterUi()),
            p => target.ConfigureControl(name, plugin, p), SongLearn.For(target, name), name));
        return AddSpanning(table, row, "Controls", panel);
    }

    // the state or the notice of a plugin block goes first in the panel, above the rows, so it is never cut off; text and buttons wrap
    partial void AddPluginStatusRow(Grid table, ref int row)
    {
        if (PluginOfBlock() is not { BuiltIn: false } plugin || owner is not { } target) return;
        string name = block!;
        if (target.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is not { } node
            || new StandardHost().Status(node, target.ProjectRoot, AmpleVersions.Of(target.Parsed.Project)) is not { State: not "ok" } status) return;
        FrameworkElement shown = status.State == "notice"
            ? NoticeBox(plugin, target.ProjectRoot, status.Text)
            : new TextBlock
            {
                Text = status.State.ToUpperInvariant() + ": " + status.Text,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 4, 6, 4),
                Foreground = System.Windows.Media.Brushes.Orange,
            };
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(shown, row++);
        Grid.SetColumnSpan(shown, 2);
        Panel.SetZIndex(shown, 2);
        table.Children.Add(shown);
    }

    // the notice of a plugin (a list entry or a failed check) with the two ways to silence it for this project
    private static StackPanel NoticeBox(InstalledPlugin plugin, string projectRoot, string text)
    {
        StackPanel box = new() { Margin = new Thickness(6, 4, 6, 0) };
        box.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.Orange });
        WrapPanel actions = new() { Margin = new Thickness(0, 4, 0, 0) };
        Button Action(string label, string? check, string? notice)
        {
            Button b = new() { Content = label, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 4) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(b, check is null ? "PluginNoticeHide" : "PluginNoticeCheckOff");
            b.Click += (_, _) =>
            {
                if (PluginRules.SetProject(projectRoot, plugin.Id, check, notice, plugin.Name)) box.Visibility = Visibility.Collapsed;
            };
            return b;
        }

        actions.Children.Add(Action("Don't warn for this plugin in this project", null, "hide"));
        actions.Children.Add(Action("Don't check this plugin in this project", "off", null));
        box.Children.Add(actions);
        return box;
    }
}
