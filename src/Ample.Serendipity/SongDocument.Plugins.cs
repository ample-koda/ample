using System.IO;
using System.Windows;
using Ample.Language;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity;

/// <summary>Plugin instruments and the built-in cat (miauw) on the board: the card menu, the editor window, adding an installed plugin, and the avatar.</summary>
public sealed partial class SongDocument
{
    private readonly Dictionary<string, PluginEditorWindow> pluginEditors = new(StringComparer.Ordinal);

    private Action? pluginRescan;

    // a scan that ended changes which plugins exist: the song is checked again, so a warning about a plugin that was not there yet goes away
    partial void WirePluginRescan()
    {
        pluginRescan = () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!closed && Parsed is not null) _ = RecheckAfterScanAsync();
        }));
        PluginCatalog.Scanned += pluginRescan;
    }

    partial void UnwirePluginRescan()
    {
        if (pluginRescan is not null) PluginCatalog.Scanned -= pluginRescan;
        pluginRescan = null;
    }

    private Task RecheckAfterScanAsync()
    {
        checkedText = null;
        return CheckNowAsync();
    }

    partial void AddPluginItems(GraphNode node, List<(string Header, string Gesture, Action Run)> items) => items.AddRange(PluginItems(node));

    private IEnumerable<(string Header, string Gesture, Action Run)> PluginItems(GraphNode node)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { Type: "plugin-instrument" or "plugin-effect" or MiauwPlugin.BlockType } block) yield break;
        bool cat = block.Type == MiauwPlugin.BlockType;
        yield return cat ? ("Miauw…", string.Empty, () => OpenCatWindow(node.Name)) : ("Plugin editor…", string.Empty, () => OpenPluginEditor(node.Name));
        if (!cat)
        {
            foreach ((string, string, Action) more in PluginWindowItems(block)) yield return more;
        }

        if (!cat && InstalledFor(block)?.AvatarPath is null) yield break;
        bool out_ = llamaLayer.Out.Contains(node.Name);
        yield return (out_ ? "Put the avatar away" : "Call the avatar out", string.Empty, () => llamaLayer.Toggle(node.Name));
        yield return ("Resize the avatar…", string.Empty, () => llamaLayer.StartResize(node.Name));
    }

    /// <summary>The installed plugin a block asks for, the description of the built-in cat for a miauw block, or null.</summary>
    internal InstalledPlugin? InstalledFor(BlockNode block) => FindsPlugin is { } finds ? finds(block) : block.Type == MiauwPlugin.BlockType
        ? MiauwPlugin.Description
        : PluginCatalog.Find(block, AmpleVersions.Of(Parsed?.Project), ProjectRoot);

    /// <summary>For a test: finds the plugin of a block, in place of the ones on this computer.</summary>
    internal Func<BlockNode, InstalledPlugin?>? FindsPlugin { get; set; }

    private readonly Dictionary<string, CatWindow> catWindows = new(StringComparer.Ordinal);

    /// <summary>Opens (or brings forward) the window of a miauw block (the cat, made like the Delay Llama window).</summary>
    internal CatWindow OpenCatWindow(string block)
    {
        if (catWindows.TryGetValue(block, out CatWindow? open))
        {
            open.Activate();
            return open;
        }

        CatWindow window = new(this, block) { Owner = Window.GetWindow(this) };
        catWindows[block] = window;
        window.Closed += (_, _) => catWindows.Remove(block);
        window.Show();
        return window;
    }

    /// <summary>Opens (or brings forward) the editor window of a plugin instrument.</summary>
    internal PluginEditorWindow OpenPluginEditor(string block)
    {
        if (pluginEditors.TryGetValue(block, out PluginEditorWindow? open))
        {
            open.Activate();
            return open;
        }

        PluginEditorWindow window = new(this, block) { Owner = Window.GetWindow(this) };
        pluginEditors[block] = window;
        window.Closed += (_, _) => pluginEditors.Remove(block);
        window.Show();
        return window;
    }

    /// <summary>Opens the dialog of one control and writes what it decides at the block, the song or the project.</summary>
    /// <param name="blockName">The block.</param>
    /// <param name="plugin">Its plugin.</param>
    /// <param name="p">The parameter.</param>
    internal void ConfigureControl(string blockName, InstalledPlugin plugin, PluginParam p)
    {
        BlockNode? node = Parsed?.Blocks.FirstOrDefault(b => b.Name == blockName);
        string key = plugin.Id + "/" + p.Id;
        string WordsAt(string level) => level switch
        {
            "block" => node?.Sections.Where(s => s.Kind == "ui").SelectMany(s => s.Parameters).LastOrDefault(l => l.Name == p.Id)?.Value.Trim() ?? string.Empty,
            "song" => Parsed?.ParameterUi.GetValueOrDefault(plugin.Id)?.GetValueOrDefault(p.Id) ?? string.Empty,
            _ => ProjectParameterUi().GetValueOrDefault(key) ?? string.Empty,
        };
        PluginControlDialog dialog = new(p, plugin.Id, WordsAt) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Choice is not { } choice) return;
        switch (choice.Level)
        {
            case "block":
                SetParameter(blockName, "ui." + p.Id, choice.Words ?? string.Empty);
                break;
            case "song":
                ApplyEdit((doc, text) => (PluginUi.WithSongLine(text, plugin.Id, p.Id, choice.Words), null), $"{p.Name}: control in the song");
                break;
            default:
                WriteProjectParameterUi(key, choice.Words);
                break;
        }
    }

    // project.json is written by itself (no Undo step); the card shows the new look when it is built again
    private void WriteProjectParameterUi(string key, string? words)
    {
        if (Refused("Write the project's settings")) return;
        string file = System.IO.Path.Combine(session.ProjectRoot, Ample.Storage.Projects.ProjectLayout.AmpleFolder, Ample.Storage.Projects.ProjectLayout.ProjectFile);
        try
        {
            Ample.Storage.Projects.ProjectManifest manifest = Ample.Storage.Projects.ProjectFile.Load(file);
            Dictionary<string, string> map = new(manifest.Settings.ParameterUi, StringComparer.Ordinal);
            if (words is null) map.Remove(key);
            else map[key] = words;
            string json = Ample.Storage.Projects.ProjectFile.Serialize(manifest with { Settings = manifest.Settings with { ParameterUi = map } });
            Ample.Audio.IO.AtomicFile.ReplaceText(file, json);
            StatusChanged?.Invoke("Written in the project.");
            WindowAside.Start(this, RecheckAfterScanAsync, "check after the write");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            StatusChanged?.Invoke("The project file could not be written: " + ex.Message);
        }
    }

    // with two versions of the plugin here the new block names the one it is added with: the blocks that have takes keep the other one
    private static string VersionLine(InstalledPlugin plugin) =>
        PluginCatalog.Plugins.Any(p => p.Id == plugin.Id && p.Version != plugin.Version) ? plugin.Version : plugin.Version.Split('.')[0];

    /// <summary>Adds a block for an installed plugin: its id and its major version written, selected; one change.</summary>
    internal void AddPlugin(InstalledPlugin plugin, Point? where = null)
    {
        Point at = where ?? board.ViewCentre;
        string? made = null;
        ApplyEdit(
            (doc, text) =>
            {
                (string? next, string? error, string? name) =
                    BlockGraph.Added(doc, doc.Spec ?? session.Spec, text, plugin.Kind == "effect" ? "plugin-effect" : "plugin-instrument", at.X - (BlockGraph.NodeWidth / 2), at.Y - 30);
                if (next is null || name is null) return (null, error ?? "The block could not be added.");
                made = name;
                List<(string Line, string Value)> lines = [("plugin", "\"" + plugin.Id + "\""), ("version", "\"" + VersionLine(plugin) + "\"")];
                // a new block has the host the plugin was picked with, also in a song whose version has the other one
                if (Vst3Host.IsLegacy(plugin.Id, null, AmpleVersions.Of(doc)) != plugin.OldHost)
                {
                    lines.Add((Vst3Host.Parameter, plugin.OldHost ? Vst3Host.Legacy : Vst3Host.Fixed));
                }

                foreach ((string line, string value) in lines)
                {
                    EditResult set = Edits.SetParameter(session.Parse(next), name, line, value);
                    if (!set.Ok) return (null, set.Error);
                    next = Edits.Apply(next, set.Edits);
                }

                return (next, null);
            },
            plugin.Kind == "effect" ? $"Added {plugin.Name}; connect audio to it." : $"Added {plugin.Name}; connect notes to it.");
        views.SelectedIndex = 0;
        if (made is not null) Dispatcher.BeginInvoke(() => board.SelectBlock(made), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>The avatar of the plugin of a block, or null (none, or it cannot be read: the status bar says why).</summary>
    internal PluginAvatar? AvatarFor(BlockNode block)
    {
        try
        {
            if (block.Type == MiauwPlugin.BlockType) return MiauwPlugin.Avatar;
            return InstalledFor(block)?.AvatarPath is { } path ? PluginAvatar.Load(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            StatusChanged?.Invoke("The avatar could not be read: " + ex.Message);
            return null;
        }
    }
}
