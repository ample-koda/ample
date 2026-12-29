using System.CommandLine;
using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Plugins.Package;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Cli;

/// <summary>
/// The <c>ample tx</c> commands: an <c>.ampletx</c> package made in this process, without a server, by the code of the Studio (<see cref="TxExport"/>). The files come from
/// where <c>ample build</c> takes them (<see cref="BuildContext"/>): a project, a plain folder, and files and folders laid over it with --file, --folder and --packs.
/// </summary>
internal static class TxCommands
{
    private const string Zip = ".zip";
    private static readonly PhysicalFileSystem Fs = new();
    private static readonly SystemClock Clock = new();

    internal static Command Create(TextWriter output)
    {
        Argument<string> song = new("song") { Description = "The saved .amplet song file." };
        BuildInputs inputs = new();
        Option<string?> root = new("--root")
        {
            Description = "The folder with the song's files; a project in it is read, never written (default: the project of the song, else the folder of the song).",
        };
        Option<string?> outFile = new("--out")
        {
            Description = "The package to write: <name>.ampletx, or <name>.ampletx.zip for a compressed one (default: <song>-<mode>.ampletx in the current folder). "
            + "A file that is there is never replaced.",
        };
        Option<string> mode = new("--mode") { Description = "full: the song and every file it reads; derived: the sources as audio, the rest editable.", DefaultValueFactory = _ => "full" };
        mode.AcceptOnlyFromAmong("full", "derived");
        Option<bool> noMaster = new("--no-master") { Description = "Leave the rendered master out of the package." };
        Option<bool> wholeSets = new("--whole-sets") { Description = "Put whole sample sets and SoundFonts in (default: only what the song plays)." };
        Option<bool> json = new("--json") { Description = "Write the result as one JSON object." };
        Command export = new("export", "Makes an .ampletx package of a saved song, without a server. Nothing is written into the project or the folders it reads.")
        {
            song, root, outFile, mode, noMaster, wholeSets, json,
        };
        foreach (Option o in new Option[] { inputs.NoProject, inputs.Files, inputs.Folders, inputs.Packs, inputs.Set, inputs.Settings, inputs.Cache }) export.Options.Add(o);
        export.SetAction(async (p, t) => await ExportAsync(output, ContextRequest.From(p, inputs, p.GetValue(song)!, outGiven: true),
            p.GetValue(outFile), p.GetValue(mode)!, !p.GetValue(noMaster), p.GetValue(wholeSets), p.GetValue(json), t));
        Command tx = new("tx", "Portable packages (.ampletx) of a song and everything it needs.") { export };
        foreach (Command reads in TxReadCommands.Create(output)) tx.Subcommands.Add(reads);
        return tx;
    }

    /// <summary>The package file a person asked for, and whether it is a zip.</summary>
    /// <param name="asked">The value of --out.</param>
    /// <param name="song">The song.</param>
    /// <param name="mode">full or derived.</param>
    /// <returns>The full path of the package without .zip, and whether only the zip stays.</returns>
    /// <exception cref="AmpleException">AMP5285 for another ending.</exception>
    internal static (string Package, bool Zipped) TargetOf(string? asked, string song, string mode)
    {
        string full = Path.GetFullPath(asked ?? Path.GetFileNameWithoutExtension(song) + "-" + mode + ".ampletx");
        bool zipped = full.EndsWith(".ampletx" + Zip, StringComparison.OrdinalIgnoreCase);
        string package = zipped ? full[..^Zip.Length] : full;
        if (!package.EndsWith(".ampletx", StringComparison.OrdinalIgnoreCase) || Path.GetFileNameWithoutExtension(package).Length == 0)
        {
            throw new AmpleException("AMP5285", $"--out '{asked}': the name of a package ends in .ampletx, or in .ampletx.zip for a compressed one.");
        }

        return (package, zipped);
    }

    private static async Task<int> ExportAsync(TextWriter output, ContextRequest request, string? asked, string mode, bool master, bool wholeSets, bool json, CancellationToken token)
    {
        // with --json the one object is all there is on the output, so a program can read it
        TextWriter notes = json ? Console.Error : output;
        try
        {
            (string package, bool zipped) = TargetOf(asked, request.Song, mode);
            foreach (string there in new[] { package, package + Zip }.Where(File.Exists))   // before a long build
            {
                throw new AmpleException("AMP5435", $"There is already a file {there}. Choose another name: an existing package is never overwritten.");
            }

            if (!File.Exists(request.Song)) throw new AmpleException("AMP5285", $"The song '{request.Song}' does not exist.");
            CanWrite(package);
            _ = TempStores.Sweep(Path.GetTempPath(), DateTime.UtcNow, TempStores.StaleAfter);
            using BuildContext context = await BuildContext.OpenAsync(request, token);
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, context.StateRoot, readOnly: false, token);
            using Ample.Plugins.PluginHost host = new(Ample.Plugins.VaultSecretProvider.FromEnvironment(Ample.Storage.Library.Library.DefaultHome()));
            using CliTxProject project = await CliTxProject.OpenAsync(notes, context, open, host, token);
            TxExportRequest asks = new(project.SongPath, mode, master, zipped, null, null, wholeSets) { Target = package, ZipOnly = zipped };
            TxPrepared prepared = await TxExport.PrepareAsync(project, asks, token);
            JsonObject written;
            try
            {
                context.VerifyUntouched();   // before the package: it may be asked for in the folder of the song
                written = await TxExport.WriteAsync(project, prepared, token);
            }
            finally
            {
                TxExport.DropTemp(prepared);
            }

            Tell(output, prepared, written, zipped ? package + Zip : package, zipped, json);
            return 0;
        }
        catch (AmpleException ex)
        {
            notes.WriteLine($"error {ex.DiagnosticCode}: {ex.Message}");
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notes.WriteLine($"error: {ex.Message}");   // a full disk, a folder that went away: beside the object of --json, never in it
            return 1;
        }
    }

    // said before a long build. The folder may still have to be made: then the nearest one above it that is there must take a new file. Nothing stays behind
    private static void CanWrite(string package)
    {
        string? folder = Path.GetDirectoryName(package);
        while (folder is not null && !Directory.Exists(folder)) folder = File.Exists(folder) ? null : Path.GetDirectoryName(folder);
        try
        {
            if (folder is null) throw new IOException("a file has the name of its folder, or the drive is not there.");
            using FileStream probe = new(Path.Combine(folder, ".ample-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AmpleException("AMP5285", $"The package cannot be written to {package}: {ex.Message}");
        }
    }

    private static void Tell(TextWriter output, TxPrepared prepared, JsonObject written, string file, bool zipped, bool json)
    {
        string sha = written[zipped ? "zipSha256" : "sha256"]!.GetValue<string>();
        long size = written[zipped ? "zipSize" : "size"]!.GetValue<long>();
        if (json)
        {
            output.WriteLine(new JsonObject
            {
                ["path"] = file,
                ["sha256"] = sha,
                ["size"] = size,
                ["mode"] = prepared.Request.Mode,
                ["masterIncluded"] = written["masterIncluded"]!.GetValue<bool>(),
                ["files"] = new JsonArray([.. prepared.Assets.Select(a => (JsonNode)new JsonObject { ["path"] = a.EntryPath, ["sha256"] = a.Sha256, ["size"] = a.Size })]),
                ["warnings"] = new JsonArray([.. prepared.Warnings.Select(w => (JsonNode)w)]),
            }.ToJsonString());
            return;
        }

        foreach (string warning in prepared.Warnings) output.WriteLine("warning: " + warning);
        foreach (TxAsset a in prepared.Assets) output.WriteLine($"  {a.EntryPath}  {a.Size.ToString(CultureInfo.InvariantCulture)} bytes");
        foreach (TxDerivedAsset a in prepared.DerivedAssets) output.WriteLine($"  {a.File}  {a.Size.ToString(CultureInfo.InvariantCulture)} bytes, the sound of {string.Join(", ", a.Keys)}");
        output.WriteLine($"package: {written["entries"]} entries, {size.ToString(CultureInfo.InvariantCulture)} bytes, sha256 {sha}; written to {file}");
    }
}

/// <summary>
/// The song of a command as the export of a package sees it: no editor, so nothing is unsaved. Files are read as <c>ample build</c> reads them; takes and temporary files go to the
/// state folder of the context, a temp or --cache folder, so a project that is open in a Studio is only read. As in <c>ample build</c>, takes and seeds chosen in a Studio do not count.
/// </summary>
internal sealed class CliTxProject : ITxProject, IDisposable
{
    private readonly BuildContext context;
    private readonly TextWriter notes;
    private readonly Ample.Plugins.PluginHost host;
    private readonly ModuleService modules;

    private CliTxProject(TextWriter notes, BuildContext context, Ample.Plugins.PluginHost host, ProjectManifest manifest)
    {
        this.notes = notes;
        this.context = context;
        this.host = host;
        Manifest = manifest;
        SpecRoot app = SpecRoot.Find();
        AmpleRoot = app.Path;
        Spec = app.LoadSpecData();
        Bank = Takebank.Open(Fs, Clock, context.StateRoot);
        Takebank? projectTakes = context.TakesFrom is { } from && File.Exists(Path.Combine(from, ProjectLayout.AmpleFolder, "history.db")) ? Takebank.OpenReadOnly(Fs, Clock, from) : null;
        Engine = new BuildEngine(Bank, Spec, manifest.Id, Root, AmpleRoot, projectTakes) { ShowProjectPaths = true };
        modules = ModuleService.WithUserLibrary(Root, Clock);
        string within = Path.GetRelativePath(context.SourceFolder ?? Root, context.Song).Replace('\\', '/');
        SongPath = Path.IsPathRooted(within) || within.Split('/')[0] == ".." ? Path.GetFileName(context.Song) : within;
    }

    /// <summary>Gets the place of the song in the package: its path in the folder of the files, or only its name when it lies elsewhere.</summary>
    public string SongPath { get; }

    /// <inheritdoc />
    public string Root => context.ReadRoot;

    /// <inheritdoc />
    public string AmpleRoot { get; }

    /// <inheritdoc />
    public Takebank Bank { get; }

    /// <inheritdoc />
    public SpecData Spec { get; }

    /// <inheritdoc />
    public BuildEngine Engine { get; }

    /// <inheritdoc />
    public ProjectManifest Manifest { get; }

    /// <inheritdoc />
    public PhysicalFileSystem Fs { get; } = new();

    /// <inheritdoc />
    public SystemClock Clock { get; } = new();

    /// <inheritdoc />
    public string TempRoot => Path.Combine(context.StateRoot, ProjectLayout.AmpleFolder, "tmp");

    /// <inheritdoc />
    public TakeStore Store => context.ThrowAway ? TakeStore.ThrowAway : TakeStore.AsConfigured;

    /// <summary>Opens the song of a context.</summary>
    /// <param name="notes">Where a note about the plugins goes.</param>
    /// <param name="context">Where the files are and where the state goes.</param>
    /// <param name="open">The opened state folder.</param>
    /// <param name="host">The plugins.</param>
    /// <param name="token">Stops it.</param>
    /// <returns>The song.</returns>
    public static async Task<CliTxProject> OpenAsync(TextWriter notes, BuildContext context, OpenProject open, Ample.Plugins.PluginHost host, CancellationToken token)
    {
        ProjectManifest manifest = context.TakesFrom is { } from
            ? await ProjectFile.LoadAsync(Path.Combine(from, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), token)
            : open.Manifest;
        return new CliTxProject(notes, context, host, manifest);
    }

    /// <inheritdoc />
    public string SongFile(string relative) => context.Song;

    /// <inheritdoc />
    public async Task<TxDoc> TxDocAsync(string relative, CancellationToken cancellationToken)
    {
        string saved = await File.ReadAllTextAsync(context.Song, cancellationToken);
        return new TxDoc(saved, saved);
    }

    /// <inheritdoc />
    public bool IsDocDirty(string relative) => false;

    /// <inheritdoc />
    public IReadOnlyList<string> DirtyDocs() => [];

    /// <inheritdoc />
    public AmpleDocument ParseExpanded(string text) => modules.ParseExpanded(text, Spec);

    /// <inheritdoc />
    public async Task<IReadOnlyList<IBlockRenderer>> RenderersAsync(CancellationToken cancellationToken)
    {
        (IReadOnlyList<Ample.Plugins.DiscoveredPlugin> plugins, _) = PluginCommands.Find(null, null);
        return await BuildCommands.RenderersAsync(notes, host, plugins, Manifest, Root, context.StateRoot, cancellationToken);
    }

    /// <inheritdoc />
    public ControlService NewControl(AmpleDocument doc, IReadOnlyList<IBlockRenderer> renderers) =>
        ControlService.ForBuild(Clock, context.StateRoot, Bank, Engine, doc.Project?.MasterSeed ?? 0);

    /// <inheritdoc />
    public ModuleService Modules() => modules;

    /// <inheritdoc />
    public Task<string> BuildStagedMasterAsync(string stage, string songPath, string songText, IReadOnlyDictionary<string, string> extraFiles, string output, CancellationToken ct) =>
        throw new AmpleException("AMP5462", "The FLAC listening test of a Derived export runs in the web Studio; export without FLAC here.");

    /// <inheritdoc />
    public void Dispose() => modules.Dispose();
}
