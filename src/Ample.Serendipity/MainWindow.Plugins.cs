using System.Windows;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity;

/// <summary>Instrument plugins in the main window: the Toolbox items of the installed plugins, adding one, the avatars and the pictures of their windows.</summary>
public partial class MainWindow
{
    private static InstalledPlugin? PluginOfKey(string key) =>
        key.StartsWith("plugin:", StringComparison.Ordinal) ? PluginCatalog.Find(key["plugin:".Length..], string.Empty) : null;

    partial void DropPlugin(SongDocument doc, string key, Point? at, ref bool done)
    {
        if (PluginOfKey(key) is not { } plugin) return;
        doc.AddPlugin(plugin, at);
        done = true;
    }

    // the plugins installed on this computer, each as an item of its own (discovery)
    partial void AddInstalledPlugins(List<ToolboxItem> items)
    {
        foreach (InstalledPlugin plugin in PluginCatalog.Plugins.GroupBy(p => p.Id).Select(g => g.OrderByDescending(p => Version.Parse(p.Version)).First()))
        {
            string about = $"{plugin.Id} {plugin.Version}, {plugin.Licence}. Presets: {string.Join(", ", plugin.Presets.Keys)}.";
            items.Add(new ToolboxItem("plugin:" + plugin.Id, plugin.Name, "Installed plugins", about));
        }
    }

    // Tools > Plugins…: the plugins of this computer and the files that wait for approval
    partial void AddPluginMenuItem()
    {
        System.Windows.Controls.MenuItem item = new() { Name = "PluginsMenuItem", Header = "Pl_ugins…" };
        Hint.SetText(item, "The plugins on this computer, and which ones you allow");
        item.Click += (_, _) => new PluginManagerWindow { Owner = this, ProjectSettings = session is null ? null : ShowProjectPlugins }.Show();
        ToolsMenu.Items.Add(item);
    }

    partial void WireAvatars(SongDocument doc) => doc.Llamas.AvatarOf = doc.AvatarFor;

    partial void ShotPluginWindows(string path)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_CAT") is { Length: > 0 } catBlock && ActiveSong is { } catSong)
        {
            // a picture of the window of a miauw block: AMPLE_STUDIO_SHOT_CAT=block writes <shot>.cat.png
            CatWindow catWindow = catSong.OpenCatWindow(catBlock);
            catWindow.UpdateLayout();
            ShotWindow(catWindow, path + ".cat.png");
            catWindow.Close();
        }

        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PLUGIN")?.Split(':') is [var pluginBlock, .. var pluginTab] && ActiveSong is { } pluginSong)
        {
            // a picture of the editor window of a plugin instrument: AMPLE_STUDIO_SHOT_PLUGIN=block[:page] writes <shot>.plugin.png
            PluginEditorWindow editorWindow = pluginSong.OpenPluginEditor(pluginBlock);
            if (int.TryParse(pluginTab.FirstOrDefault(), out int page)) editorWindow.ShowPage(page);
            editorWindow.UpdateLayout();
            ShotWindow(editorWindow, path + ".plugin.png");
            editorWindow.Close();
        }
    }
}
