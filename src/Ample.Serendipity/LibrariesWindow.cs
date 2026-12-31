using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Core.Abstractions;
using Ample.Engine.Library;
using Ample.Plugins;
using Ample.Serendipity.Playback;
using Ample.Storage.Library;

namespace Ample.Serendipity;

/// <summary>
/// M11: Tools > Linked folders and bundles. Linked folders (link, scan, relocate, read-only, unlink) with their sounds (try, import, describe), the bundles of the
/// library (save blocks of the song, place one, delete) and the plugins of this machine with their settings for this project.
/// </summary>
public sealed class LibrariesWindow : Window
{
    private const int MostShown = 500;
    private readonly StudioSession session;
    private readonly SongDocument? song;
    private readonly ListBox mounts = new() { Height = 110 };
    private readonly ListBox assets = new();
    private readonly TextBox search = new() { MinWidth = 220, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox projectOnly = new() { Content = "This project only", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox tags = new() { Width = 150 };
    private readonly TextBox license = new() { Width = 110 };
    private readonly TextBox credit = new() { Width = 150 };
    private readonly ListBox bundles = new() { Height = 130 };
    private readonly ListBox blocks = new() { SelectionMode = SelectionMode.Multiple };
    private readonly TextBox bundleName = new() { Width = 180 };
    private readonly TextBox bundleDescription = new() { Width = 260 };
    private readonly TextBox prefix = new() { Width = 120 };
    private readonly CheckBox withInputs = new() { Content = "With the blocks that feed them", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly ListBox plugins = new() { Width = 300 };
    private readonly StackPanel settings = new() { Margin = new Thickness(12, 0, 0, 0) };
    private readonly Dictionary<string, Func<string>> fields = new(StringComparer.Ordinal);
    private readonly Controls.PathTextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TakePlayer player = new();
    private bool playing;

    internal LibrariesWindow(StudioSession session, SongDocument? song, bool pluginSettings = false)
    {
        this.session = session;
        this.song = song;
        Title = pluginSettings ? "Plugins in this project" : "Linked folders and bundles";
        Width = 860;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        status.SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;

        TabControl tabs = new();
        // pages, not documents: tabs without a close button (there is no application in a test)
        if (Application.Current?.TryFindResource("PageTabs") is Style pages) tabs.Style = pages;
        if (!pluginSettings)
        {
            tabs.Items.Add(new TabItem { Header = "Linked folders", Content = FoldersPage() });
            tabs.Items.Add(new TabItem { Header = "Bundles", Content = BundlesPage() });
        }

        DockPanel root = new() { Margin = new Thickness(12) };
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        root.Children.Add(pluginSettings ? PluginsPage() : tabs);
        Content = root;
        AutomationProperties.SetName(this, Title);
        Closed += (_, _) => player.Dispose();
        Loaded += async (_, _) => await ReloadAsync();
    }

    /// <summary>Gets the number of linked folders, sounds and bundles listed (for a test).</summary>
    public (int Mounts, int Assets, int Bundles) Counts => (mounts.Items.Count, assets.Items.Count, bundles.Items.Count);

    private static string? Chosen(ListBox box) => (box.SelectedItem as ListBoxItem)?.Tag as string;

    private static ListBoxItem Item(string text, string tag)
    {
        ListBoxItem item = new() { Content = text, Tag = tag };
        AutomationProperties.SetName(item, text);
        return item;
    }

    private static WrapPanel Row(params UIElement[] items)
    {
        WrapPanel row = new() { Margin = new Thickness(0, 6, 0, 0) };   // a narrow window wraps the buttons instead of cutting them off
        foreach (UIElement item in items) row.Children.Add(item);
        return row;
    }

    private static TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };

    private static Button Make(string text, Action run)
    {
        Button button = new() { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
        button.Click += (_, _) => run();
        return button;
    }

    private DockPanel Page(UIElement fill, UIElement[] top, UIElement[] bottom)
    {
        DockPanel page = new() { Margin = new Thickness(6) };
        foreach (UIElement item in top)
        {
            DockPanel.SetDock(item, Dock.Top);
            page.Children.Add(item);
        }

        foreach (UIElement item in bottom.Reverse())
        {
            DockPanel.SetDock(item, Dock.Bottom);
            page.Children.Add(item);
        }

        page.Children.Add(fill);
        return page;
    }

    private DockPanel FoldersPage()
    {
        AutomationProperties.SetName(mounts, "Linked folders");
        AutomationProperties.SetName(assets, "Sounds in the linked folders");
        AutomationProperties.SetName(search, "Search the sounds");
        AutomationProperties.SetName(tags, "Tags");
        AutomationProperties.SetName(license, "License");
        AutomationProperties.SetName(credit, "Credit");
        mounts.SelectionChanged += (_, _) => ListAssets();
        search.TextChanged += (_, _) => ListAssets();
        assets.SelectionChanged += (_, _) => ShowAsset();
        WrapPanel folderActions = Row(
            Make("Link a folder…", Link), projectOnly, Make("Scan", () => OnMount((l, id) => Describe(l.Scan(id)))),
            Make("Moved? Point to it…", Relocate), Make("Read-only on/off", () => OnMount((l, id) => Access(l, id))), Make("Unlink", Unlink));
        WrapPanel find = Row(Label("Search"), search, Make("Play or stop", Play), Make("Import into the project", Import));
        WrapPanel describe = Row(Label("Tags"), tags, Label("License"), license, Label("Credit"), credit, Make("Save these", SaveAsset));
        return Page(assets, [mounts, folderActions, find], [describe]);
    }

    private DockPanel BundlesPage()
    {
        AutomationProperties.SetName(bundles, "Bundles");
        AutomationProperties.SetName(blocks, "Blocks of the song");
        AutomationProperties.SetName(bundleName, "Bundle name");
        AutomationProperties.SetName(bundleDescription, "Bundle description");
        AutomationProperties.SetName(prefix, "Prefix of the new block names");
        WrapPanel use = Row(Label("Prefix"), prefix, Make("Add to the song", PlaceBundle), Make("Delete", DeleteBundle));
        WrapPanel save = Row(Label("Name"), bundleName, Label("About"), bundleDescription, withInputs, Make("Save the chosen blocks", SaveBundle));
        TextBlock hint = new()
        {
            Text = song is null ? "Open a song to save blocks or to add a bundle." : "Choose blocks of " + Path.GetFileName(song.Path) + " to save as a bundle:",
            Margin = new Thickness(0, 8, 0, 4),
        };
        return Page(blocks, [bundles, use, hint], [save]);
    }

    private DockPanel PluginsPage()
    {
        AutomationProperties.SetName(plugins, "Plugins");
        ScrollViewer.SetHorizontalScrollBarVisibility(plugins, ScrollBarVisibility.Disabled);
        plugins.SelectionChanged += (_, _) => ShowPlugin();
        DockPanel page = new() { Margin = new Thickness(6) };
        DockPanel.SetDock(plugins, Dock.Left);
        page.Children.Add(plugins);
        page.Children.Add(new ScrollViewer { Content = settings, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return page;
    }

    internal async Task ReloadAsync()
    {
        try
        {
            string? mount = Chosen(mounts);
            mounts.Items.Clear();
            mounts.Items.Add(Item("All linked folders", string.Empty));
            foreach (Mount m in await session.MountsAsync())
            {
                string kind = (m.ReadOnly ? "read-only" : "read-write") + (m.Scope == "project" ? ", this project" : string.Empty);
                mounts.Items.Add(Item($"{m.Name}  ({m.State}, {kind})  {UserFolderText.Shown(m.Path)}", m.Id));
            }

            mounts.SelectedItem = mounts.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == mount) ?? mounts.Items[0];
            ListAssets();
            bundles.Items.Clear();
            foreach (BundleInfo b in Bundles.List(session.LibraryHome))
            {
                bundles.Items.Add(Item($"{b.Name}  ({b.Blocks.Count} block(s))  {b.Description}", b.Id));
            }

            blocks.Items.Clear();
            foreach (string name in song?.Parsed?.Blocks.Select(b => b.Name) ?? []) blocks.Items.Add(Item(name, name));
            (IReadOnlyList<DiscoveredPlugin> found, IReadOnlyList<string> problems) = session.InstalledPlugins();
            plugins.Items.Clear();
            foreach (DiscoveredPlugin p in found)
            {
                string title = $"{p.Manifest.Title} {p.Manifest.Version}";
                ListBoxItem item = Item(title, p.Manifest.Id);
                item.Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
                plugins.Items.Add(item);
            }

            if (plugins.Items.Count > 0) plugins.SelectedIndex = 0;
            if (problems.Count > 0) status.Text = "Plugin problems: " + string.Join("; ", problems);
        }
        catch (Exception ex) when (Expected(ex))
        {
            status.Text = ex.Message;
        }
    }

    private void ListAssets()
    {
        try
        {
            using Library library = session.OpenLibrary();
            string? mount = Chosen(mounts) is { Length: > 0 } id ? id : null;
            HashSet<string> seen = [.. mounts.Items.OfType<ListBoxItem>().Select(i => (string)i.Tag)];
            List<AssetRecord> found = [.. library.Assets(mount, null, search.Text.Trim() is { Length: > 0 } t ? t : null).Where(a => seen.Contains(a.MountId))];
            assets.Items.Clear();
            foreach (AssetRecord a in found.Take(MostShown))
            {
                assets.Items.Add(Item($"{a.RelPath}  ({a.Kind}, {ReduxCleanup.Size(a.Size)})  {a.Tags} {a.License}", a.Uuid));
            }

            int duplicates = library.Duplicates().Count;
            status.Text = found.Count > MostShown ? $"The first {MostShown} of {found.Count} are shown; search to narrow them."
                : $"{found.Count} sound(s) and file(s){(duplicates > 0 ? $"; {duplicates} group(s) of duplicates" : string.Empty)}.";
        }
        catch (Exception ex) when (Expected(ex))
        {
            status.Text = ex.Message;
        }
    }

    private void ShowAsset()
    {
        if (Chosen(assets) is not { } id) return;
        using Library library = session.OpenLibrary();
        AssetRecord? a = library.Asset(id);
        tags.Text = a?.Tags ?? string.Empty;
        license.Text = a?.License ?? string.Empty;
        credit.Text = a?.Credit ?? string.Empty;
    }

    private static string Describe(ScanReport r) => $"Scanned: {r.Added} new, {r.Changed} changed, {r.Moved} moved, {r.Missing} missing, {r.Unchanged} the same.";

    private static string Access(Library library, string id)
    {
        Mount m = library.SetReadOnly(id, !library.GetMount(id).ReadOnly);
        return m.Name + (m.ReadOnly ? " is read-only." : " is read-write: AMPLE writes a marker file in it.");
    }

    private void OnMount(Func<Library, string, string> act)
    {
        if (Chosen(mounts) is not { Length: > 0 } id) { status.Text = "Choose a linked folder first."; return; }
        Run(() => Task.Run(() =>
        {
            using Library library = session.OpenLibrary();
            return act(library, id);
        }));
    }

    private void Link()
    {
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose a folder with sounds to link" };
        if (dialog.ShowDialog(this) != true) return;
        bool only = projectOnly.IsChecked == true;
        Run(async () => Describe(await session.LinkFolderAsync(dialog.FolderName, only, readOnly: true)));
    }

    private void Relocate()
    {
        if (Chosen(mounts) is not { Length: > 0 }) { status.Text = "Choose a linked folder first."; return; }
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose where the linked folder is now" };
        if (dialog.ShowDialog(this) == true) OnMount((l, id) => "Linked to " + l.Relocate(id, dialog.FolderName).Path + ". " + Describe(l.Scan(id)));
    }

    private void Unlink()
    {
        if (Chosen(mounts) is not { Length: > 0 }) { status.Text = "Choose a linked folder first."; return; }
        if (Ask("Unlink this folder? Its sounds leave the library list. No file is touched.", "Unlink"))
        {
            OnMount((l, id) =>
            {
                l.Unlink(id);
                return "Unlinked. No file was touched.";
            });
        }
    }

    private bool Ask(string question, string title) =>
        StudioMessage.Confirm(this, title, question, defaultIsNo: true);

    private void Play()
    {
        if (playing)
        {
            player.Stop();
            playing = false;
            return;
        }

        try
        {
            if (Chosen(assets) is not { } id || session.AssetFile(id) is not { } file) { status.Text = "Choose a sound that can be played."; return; }
            player.Play(new NAudio.Wave.AudioFileReader(file), TimeSpan.Zero);
            playing = true;
        }
        catch (Exception ex) when (Expected(ex) || ex is FormatException or System.Runtime.InteropServices.COMException or NAudio.MmException)
        {
            status.Text = "This sound could not be played: " + ex.Message;
        }
    }

    private void Import()
    {
        if (Chosen(assets) is not { } id) { status.Text = "Choose a sound first."; return; }
        Run(async () => "Imported as " + await session.ImportAssetAsync(id) + ".", reload: false);
    }

    private void SaveAsset()
    {
        if (Chosen(assets) is not { } id) { status.Text = "Choose a sound first."; return; }
        (string t, string l, string c) = (tags.Text, license.Text, credit.Text);
        Run(() => Task.Run(() =>
        {
            using Library library = session.OpenLibrary();
            library.Describe(id, t, l, c);
            return "Saved the tags, license and credit.";
        }));
    }

    private void SaveBundle()
    {
        List<string> chosen = [.. blocks.SelectedItems.OfType<ListBoxItem>().Select(i => (string)i.Tag)];
        if (song is null || chosen.Count == 0 || bundleName.Text.Trim().Length == 0) { status.Text = "Choose blocks and give the bundle a name."; return; }
        (string text, string name, string about, bool inputs) = (song.Text, bundleName.Text.Trim(), bundleDescription.Text.Trim(), withInputs.IsChecked == true);
        Run(async () =>
        {
            BundleInfo info = await session.SaveBundleAsync(text, chosen, name, about, inputs);
            int heard = info.Takes.Select(t => t.Block).Distinct().Count();
            return $"Saved {info.Name}: {info.Blocks.Count} block(s), {heard} with their audio.";
        });
    }

    private void PlaceBundle()
    {
        if (Chosen(bundles) is not { } id || song is null) { status.Text = "Open a song and choose a bundle."; return; }
        string before = prefix.Text.Trim();
        Run(async () =>
        {
            (BundlePlacement placement, string text) = await session.PlaceBundleAsync(song.Text, id, before);
            song.RestoreText(text, "Added a bundle. Undo takes it out again.");
            int adopted = await session.AdoptBundleAsync(text, id, placement);
            string dropped = placement.OpenInputs.Count > 0 ? " Connect these inputs yourself: " + string.Join(", ", placement.OpenInputs) + "." : string.Empty;
            string clash = placement.Conflicts.Count > 0 ? " Kept your own files: " + string.Join(", ", placement.Conflicts) + "." : string.Empty;
            return $"Added {placement.Names.Count} block(s), {adopted} with their saved audio.{dropped}{clash}";
        });
    }

    private void DeleteBundle()
    {
        if (Chosen(bundles) is not { } id) { status.Text = "Choose a bundle first."; return; }
        if (!Ask("Delete this bundle from your library? Songs that used it keep their blocks. This cannot be undone.", "Delete a bundle")) return;
        Run(() => Task.Run(() =>
        {
            Bundles.Delete(session.LibraryHome, id);
            return "Deleted the bundle.";
        }));
    }

    private DiscoveredPlugin? ChosenPlugin() =>
        Chosen(plugins) is { } id ? session.InstalledPlugins().Plugins.FirstOrDefault(p => p.Manifest.Id == id) : null;

    private void ShowPlugin()
    {
        settings.Children.Clear();
        fields.Clear();
        if (ChosenPlugin() is not { } plugin) return;
        PluginManifest m = plugin.Manifest;
        string blocksText = m.Blocks.Count > 0 ? "Blocks: " + string.Join(", ", m.Blocks) : "No blocks";
        settings.Children.Add(Wrapped($"{m.Title} ({m.Id}) {m.Version}, {m.Kind}, results: {m.Determinism}. {blocksText}."));
        settings.Children.Add(Wrapped("Folder: " + UserFolderText.Shown(plugin.Folder)));
        try
        {
            (IReadOnlyList<string> errors, string filled) = session.PluginSettings(plugin);
            using JsonDocument schema = JsonDocument.Parse(m.SettingsSchemaJson);
            using JsonDocument values = JsonDocument.Parse(filled);
            if (!schema.RootElement.TryGetProperty("properties", out JsonElement properties) || !properties.EnumerateObject().Any())
            {
                settings.Children.Add(Wrapped("This plugin has no settings."));
                return;
            }

            foreach (JsonProperty property in properties.EnumerateObject()) settings.Children.Add(Field(property, values.RootElement));
            if (errors.Count > 0) status.Text = string.Join("; ", errors);
            settings.Children.Add(Row(Make("Save for this project", () => SaveSettings(plugin))));
        }
        catch (Exception ex) when (Expected(ex) || ex is JsonException)
        {
            status.Text = ex.Message;
        }
    }

    private static TextBlock Wrapped(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), MaxWidth = 560 };

    // one setting of the schema: a check box, a list of choices or a text
    private StackPanel Field(JsonProperty property, JsonElement values)
    {
        JsonElement spec = property.Value;
        string current = values.TryGetProperty(property.Name, out JsonElement v) ? v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText() : string.Empty;
        FrameworkElement control;
        if (spec.TryGetProperty("type", out JsonElement type) && type.ValueKind == JsonValueKind.String && type.GetString() == "boolean")
        {
            CheckBox box = new() { IsChecked = current == "true" };
            fields[property.Name] = () => box.IsChecked == true ? "true" : "false";
            control = box;
        }
        else if (spec.TryGetProperty("enum", out JsonElement choices) && choices.ValueKind == JsonValueKind.Array)
        {
            ComboBox box = new() { MinWidth = 180 };
            foreach (JsonElement choice in choices.EnumerateArray()) box.Items.Add(choice.ToString());
            box.SelectedItem = current;
            fields[property.Name] = () => box.SelectedItem as string ?? string.Empty;
            control = box;
        }
        else
        {
            TextBox box = new() { MinWidth = 260, Text = current };
            fields[property.Name] = () => box.Text.Trim();
            control = box;
        }

        AutomationProperties.SetName(control, property.Name);
        StackPanel row = new() { Margin = new Thickness(0, 4, 0, 0) };
        row.Children.Add(new TextBlock { Text = property.Name });
        row.Children.Add(control);
        if (spec.TryGetProperty("description", out JsonElement about)) row.Children.Add(Wrapped(about.ToString()));
        return row;
    }

    private void SaveSettings(DiscoveredPlugin plugin)
    {
        Dictionary<string, string> values = fields.ToDictionary(f => f.Key, f => f.Value(), StringComparer.Ordinal);
        foreach (string empty in values.Where(v => v.Value.Length == 0).Select(v => v.Key).ToList()) values.Remove(empty);
        Run(
            async () =>
            {
                await session.SavePluginSettingsAsync(plugin, values);
                return "Saved the settings of " + plugin.Manifest.Title + ". Build again to use them.";
            },
            reload: false);
    }

    private async void Run(Func<Task<string>> work, bool reload = true)
    {
        IsEnabled = false;
        status.Text = "Working…";
        try
        {
            string done = await work();
            if (reload) await ReloadAsync();
            status.Text = done;
        }
        catch (Exception ex) when (Expected(ex))
        {
            status.Text = ex.Message;
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private static bool Expected(Exception ex) =>
        ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or InvalidDataException;
}
