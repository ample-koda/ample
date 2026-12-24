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
        if (!plugin.BuiltIn && target.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is { } node
            && new StandardHost().Status(node, target.ProjectRoot, AmpleVersions.Of(target.Parsed.Project)) is { State: not "ok" } status)
        {
            panel.Children.Add(new TextBlock
            {
                Text = status.State.ToUpperInvariant() + ": " + status.Text,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 4, 6, 0),
                Foreground = System.Windows.Media.Brushes.Orange,
            });
        }

        panel.Children.Add(PluginControls.Build(plugin, PluginControls.QuickSections(plugin), Line, changes =>
        {
            Write(target, made, () => target.SetParameters(name, changes));
        }, PluginControls.UiOf(target.Parsed?.Blocks.FirstOrDefault(b => b.Name == name), target.Parsed, target.ProjectParameterUi()),
            p => target.ConfigureControl(name, plugin, p), SongLearn.For(target, name), name));
        return AddSpanning(table, row, "Controls", panel);
    }
}
