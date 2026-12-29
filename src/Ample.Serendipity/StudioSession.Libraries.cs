using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Engine.Library;
using Ample.Language;
using Ample.Plugins;
using Ample.Storage.BlackBox;
using Ample.Storage.Library;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>M11: the linked folders, the bundles and the plugins, the same acts as the web's library view and <c>ample library</c>.</summary>
public sealed partial class StudioSession
{
    private const string PluginSettingsRelative = ".ample/plugin-settings.json";

    /// <summary>Gets or sets the folder of the person's library (a test gives its own).</summary>
    public string LibraryHome { get; set; } = Library.DefaultHome();

    /// <summary>Opens the library for one act; dispose it after.</summary>
    public Library OpenLibrary() => Library.Open(LibraryHome, Clock);

    /// <summary>Lists the linked folders this project sees.</summary>
    public async Task<IReadOnlyList<Mount>> MountsAsync(CancellationToken cancellationToken = default)
    {
        Guid id = await ProjectIdAsync(cancellationToken).ConfigureAwait(false);
        using Library library = OpenLibrary();
        return library.Mounts(id.ToString("D"));
    }

    /// <summary>Links a folder the person chose and scans it.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="thisProjectOnly">Visible to this project only.</param>
    /// <param name="readOnly">AMPLE never writes into a read-only link.</param>
    public async Task<ScanReport> LinkFolderAsync(string folder, bool thisProjectOnly, bool readOnly, CancellationToken cancellationToken = default)
    {
        Guid id = await ProjectIdAsync(cancellationToken).ConfigureAwait(false);
        using Library library = OpenLibrary();
        string name = Path.GetFileName(folder.TrimEnd('/', '\\')) is { Length: > 0 } last ? last : folder;
        Mount mount = library.LinkMount(name, folder, thisProjectOnly ? "project" : "global", thisProjectOnly ? id.ToString("D") : null, readOnly);
        if (thisProjectOnly) await RememberMountAsync(mount.Id, cancellationToken).ConfigureAwait(false);
        return await Task.Run(() => library.Scan(mount.Id, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Copies a library asset into the project (assets/), with its provenance file.</summary>
    /// <param name="asset">The asset.</param>
    public async Task<string> ImportAssetAsync(string asset, CancellationToken cancellationToken = default)
    {
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        using Journal journal = await Journal.OpenAsync(Fs, Clock, ProjectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        using Library library = OpenLibrary();
        CommandBus bus = new(journal, new CommandContext(Fs, ProjectRoot, Clock), "ui");
        return await library.ImportAsync(asset, ProjectRoot, bus, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The file of an asset, when it is audio inside its linked folder (never through a link that leads out), else null.</summary>
    /// <param name="asset">The asset.</param>
    public string? AssetFile(string asset)
    {
        using Library library = OpenLibrary();
        if (library.Asset(asset) is not { } record) return null;
        Mount mount = library.GetMount(record.MountId);
        if (mount.State != "online" || Path.GetExtension(record.RelPath).ToLowerInvariant() is not (".wav" or ".mp3" or ".aif" or ".aiff" or ".flac")) return null;
        string full = ProjectPath.Resolve(Fs, mount.Path, record.RelPath);
        return File.Exists(full) ? full : null;
    }

    /// <summary>Saves blocks of a song as a bundle in the library.</summary>
    /// <param name="songText">The song as it is.</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="name">The name of the bundle.</param>
    /// <param name="description">A line about it.</param>
    /// <param name="includeInputs">Whether the blocks that feed them go along.</param>
    public async Task<BundleInfo> SaveBundleAsync(
        string songText, IReadOnlyList<string> blocks, string name, string description, bool includeInputs, CancellationToken cancellationToken = default)
    {
        AmpleDocument doc = ParseForPlay(songText);   // components expanded, as a build reads them
        List<string> names = [.. blocks];
        for (int i = 0; includeInputs && i < names.Count; i++)
        {
            foreach (FromLine from in doc.Blocks.FirstOrDefault(b => b.Name == names[i])?.Froms ?? [])
            {
                if (!names.Contains(from.Block)) names.Add(from.Block);
            }
        }

        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        BuildEngine engine = new(bank, Spec, open.Manifest.Id, ProjectRoot) { ShowProjectPaths = true };
        using Journal journal = await Journal.OpenAsync(Fs, Clock, ProjectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        CommandBus bus = new(journal, new CommandContext(Fs, ProjectRoot, Clock), "ui");
        ControlService control = new(Clock, ProjectRoot, bank, engine, bus, doc.Project?.MasterSeed ?? 0);
        BuildReport status = await engine.BuildAsync(doc,
            await WithPluginsAsync(doc, new BuildOptions("bake", null, null) { Control = control, PlanOnly = true }, cancellationToken).ConfigureAwait(false),
            cancellationToken)
            .ConfigureAwait(false);
        ulong master = (ulong)(doc.Project?.MasterSeed ?? 0);
        return Bundles.Save(
            LibraryHome, ProjectRoot, FindAmpleRoot(), doc, Spec, names, name, description,
            block => control.SeedFor(block) ?? Ample.Audio.Random.SeedDeriver.Derive(master, "block", block, "seed", "seed"),
            block =>
            {
                string? takeId = status.Blocks.FirstOrDefault(r => r.Block == block && r.Status is "cached" or "frozen" or "adopted")?.TakeId;
                if (takeId is null) return null;
                List<(string Role, byte[] Data)> outputs = [];
                foreach (TakeDataRef data in bank.GetTake(takeId).Data)
                {
                    using Stream stream = bank.OpenData(data.DataId);
                    using MemoryStream copy = new();
                    stream.CopyTo(copy);
                    outputs.Add((data.Role, copy.ToArray()));
                }

                return outputs;
            },
            Clock.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
    }

    /// <summary>What placing a bundle in a song would add, with the files it brings already written into the project.</summary>
    /// <param name="songText">The song as it is.</param>
    /// <param name="id">The bundle.</param>
    /// <param name="prefix">What goes before every block name.</param>
    public async Task<(BundlePlacement Placement, string Song)> PlaceBundleAsync(
        string songText, string id, string prefix, CancellationToken cancellationToken = default)
    {
        AmpleDocument doc = Parser.Parse(songText, Spec);
        BundlePlacement placement = Bundles.Place(LibraryHome, id, ProjectRoot, Spec, [.. doc.Blocks.Select(b => b.Name)], prefix, null, null, false);
        EditResult edit = Edits.InsertBlocks(doc, placement.Text);
        if (!edit.Ok) throw new AmpleException("AMP5286", edit.Error!);
        if (placement.Files.Count > 0)
        {
            using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
            using Journal journal = await Journal.OpenAsync(Fs, Clock, ProjectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            CommandBus bus = new(journal, new CommandContext(Fs, ProjectRoot, Clock), "ui");
            foreach (BundleFileWrite file in placement.Files)
            {
                ProjectPath.Resolve(Fs, ProjectRoot, file.Path);   // a bundle is from outside: no path that leaves the project, also not through a link
                await bus.ExecuteAsync(new ImportFileCommand(file.Path, file.Data), cancellationToken).ConfigureAwait(false);
            }
        }

        return (placement, Edits.Apply(songText, edit.Edits));
    }

    /// <summary>Gives the placed blocks the seeds and the audio they were saved with.</summary>
    /// <param name="songText">The song with the blocks in it.</param>
    /// <param name="id">The bundle.</param>
    /// <param name="placement">What was placed.</param>
    /// <returns>How many blocks took their saved audio.</returns>
    public async Task<int> AdoptBundleAsync(string songText, string id, BundlePlacement placement, CancellationToken cancellationToken = default)
    {
        AmpleDocument doc = ParseForPlay(songText);   // components expanded, as a build reads them
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
        BuildEngine engine = new(bank, Spec, open.Manifest.Id, ProjectRoot) { ShowProjectPaths = true };
        using Journal journal = await Journal.OpenAsync(Fs, Clock, ProjectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        CommandBus bus = new(journal, new CommandContext(Fs, ProjectRoot, Clock), "ui");
        ControlService control = new(Clock, ProjectRoot, bank, engine, bus, doc.Project?.MasterSeed ?? 0);
        foreach ((string block, ulong value) in placement.Seeds)
        {
            control.GetSeed(block, "seed");   // makes the row; a new seed starts locked
            await control.UnlockSeedAsync(block, "seed").ConfigureAwait(false);
            await control.SetSeedAsync(block, "seed", value, "placed from the bundle " + id).ConfigureAwait(false);
            await control.LockSeedAsync(block, "seed").ConfigureAwait(false);
        }

        int adopted = 0;
        if (placement.Adoptable.Count == 0 || doc.Diagnostics.Any(d => d.Severity == Severity.Error)) return adopted;
        IReadOnlyDictionary<string, IReadOnlyList<RenderOutput>> saved = Bundles.LoadTakes(LibraryHome, id, placement.Names);
        foreach (string name in doc.Blocks.Select(b => b.Name).Where(placement.Adoptable.Contains))
        {
            BuildOptions options = new("bake", null, name) { Control = control, Adopt = block => saved.GetValueOrDefault(block) };
            BuildReport report = await engine.BuildAsync(doc, await WithPluginsAsync(doc, options, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            if (report.Blocks.Any(r => r.Block == name && r.Status is "adopted" or "cached")) adopted++;
        }

        return adopted;
    }

    /// <summary>The plugins of this machine (never one from inside a project) and the problems with them.</summary>
    /// <summary>What the installed plugins accept in a song's <c>settings</c> line (read once: the plugins do not change while the Studio runs).</summary>
    /// <returns>The hints.</returns>
    public IReadOnlyList<Ample.Language.SettingHint> SettingHints() => settingHints ??= PluginHost.SettingHints(InstalledPlugins().Plugins);

    private IReadOnlyList<Ample.Language.SettingHint>? settingHints;

    public (IReadOnlyList<DiscoveredPlugin> Plugins, IReadOnlyList<string> Problems) InstalledPlugins() =>
        PluginHost.Discover(Ample.Plugins.Analysis.AudioTranscriptionJob.InstalledPluginFolders(FindAmpleRoot()));

    /// <summary>What this project asks of this machine for its plugins and nobody approved yet.</summary>
    public IReadOnlyList<MachineRequest> PendingPluginApprovals() =>
        MachineSettings.Pending(ProjectRoot, InstalledPlugins().Plugins, id => MachineSettings.ProjectSettings(ProjectRoot, id));

    /// <summary>The settings of a plugin in this project, defaults filled in.</summary>
    /// <param name="plugin">The plugin.</param>
    public (IReadOnlyList<string> Errors, string Filled) PluginSettings(DiscoveredPlugin plugin) =>
        SettingsValidator.Validate(plugin.Manifest.SettingsSchemaJson, ReadPluginSettings()?[plugin.Manifest.Id]?.ToJsonString() ?? "{}");

    /// <summary>Checks and stores the settings of a plugin in the project.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="values">The values as text, by name.</param>
    public async Task SavePluginSettingsAsync(DiscoveredPlugin plugin, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default)
    {
        string json = SettingsValidator.FromStrings(plugin.Manifest.SettingsSchemaJson, values);
        (IReadOnlyList<string> errors, string filled) = SettingsValidator.Validate(plugin.Manifest.SettingsSchemaJson, json);
        if (errors.Count > 0) throw new AmpleException("AMP5279", "The settings are not valid: " + string.Join("; ", errors));
        JsonObject all = ReadPluginSettings() ?? throw new AmpleException("AMP5279", $"{PluginSettingsRelative} cannot be read, so it is not written over.");
        all[plugin.Manifest.Id] = JsonNode.Parse(filled);
        string full = ProjectPath.Resolve(Fs, ProjectRoot, PluginSettingsRelative);
        await WriteThroughJournalAsync(ProjectRoot, full, all.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n", cancellationToken)
            .ConfigureAwait(false);
    }

    // null: the file is there and cannot be read
    private JsonObject? ReadPluginSettings()
    {
        string file = ProjectPath.Resolve(Fs, ProjectRoot, PluginSettingsRelative);
        try
        {
            return File.Exists(file) && StrictJson.Parse(File.ReadAllText(file)) is JsonObject all ? all : [];
        }
        catch (JsonException)
        {
            return null;   // a damaged file: no settings
        }
    }

    private async Task<Guid> ProjectIdAsync(CancellationToken cancellationToken)
    {
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: true, cancellationToken).ConfigureAwait(false);
        return open.Manifest.Id;
    }

    // a link for this project only is noted in the project settings, as the server does
    private async Task RememberMountAsync(string mount, CancellationToken cancellationToken)
    {
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        if (open.Manifest.Settings.Mounts.Contains(mount)) return;
        using Journal journal = await Journal.OpenAsync(Fs, Clock, ProjectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        CommandBus bus = new(journal, new CommandContext(Fs, ProjectRoot, Clock), "ui");
        await bus.ExecuteAsync(new SetSettingsCommand(open.Manifest.Settings with { Mounts = [.. open.Manifest.Settings.Mounts, mount] }), cancellationToken)
            .ConfigureAwait(false);
    }
}
