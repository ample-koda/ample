using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Package;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Plugins.Package;

/// <summary>What the user asks for when exporting an <c>.ampletx</c> package.</summary>
/// <param name="Path">The saved song to export.</param>
/// <param name="Mode"><c>full</c> or <c>derived</c>.</param>
/// <param name="IncludeMaster">Whether the final master goes in as a preview.</param>
/// <param name="Compress">Whether the package is also put in a zip.</param>
/// <param name="Folder">The project folder the package is written to (default <c>exports</c>).</param>
/// <param name="Name">The file name without extension.</param>
/// <param name="WholeSets">Whether whole sample sets and SoundFonts go in; by default only what this build uses (the presets, instruments and samples it played).</param>
/// <param name="Flac">Whether the rendered audio inputs of a Derived export are stored as FLAC (needs the approval of a listening test; there is no guarantee that the audio stays identical).</param>
/// <param name="FlacApproval">The id of the approved FLAC listening test.</param>
internal sealed record TxExportRequest(string Path, string Mode, bool IncludeMaster, bool Compress, string? Folder, string? Name,
    bool WholeSets = false, bool Flac = false, string? FlacApproval = null)
{
    /// <summary>Gets the package file to write, a full path that may lie outside the project (the command line, where a person names it); null: in the project, by Folder and Name.</summary>
    public string? Target { get; init; }

    /// <summary>Gets whether only the zip stays (with Compress).</summary>
    public bool ZipOnly { get; init; }
}

/// <summary>One file that goes into the package.</summary>
internal sealed class TxAsset
{
    public string EntryPath { get; init; } = string.Empty;

    public string FullPath { get; init; } = string.Empty;

    public string OriginalPath { get; init; } = string.Empty;

    public string Role { get; init; } = AmpleTx.Roles.Source;

    public string Kind { get; init; } = "project";

    public long Size { get; set; }

    public string Sha256 { get; set; } = string.Empty;

    public SortedSet<string> UsedBy { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets whether the file belongs to a sample set (a folder that is played by note or by name).</summary>
    public bool IsSetFile { get; set; }

    /// <summary>Gets or sets a value indicating whether a block reads this file by its own name: it stays in the package, also when it lies in the folder of a set that does not play it.</summary>
    public bool ReadByName { get; set; }

    /// <summary><c>whole</c> or <c>needed</c> (only the part of it this build uses).</summary>
    public string Selection { get; set; } = "whole";

    /// <summary>Gets or sets why the whole file is in although only a part is needed.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>The SoundFont made of the needed presets, when the file is a subset.</summary>
    public string? SubsetFile { get; set; }

    /// <summary>Gets or sets the SHA-256 of the original SoundFont when the file in the package is a subset of it.</summary>
    public string? SubsetOf { get; set; }

    public long OriginalSize { get; set; }

    public string OriginalFileName { get; set; } = string.Empty;

    public int SubsetInstruments { get; set; }

    public int SubsetSamples { get; set; }

    public List<string> Presets { get; } = [];

    /// <summary>Gets or sets whether an imported song uses the file too: what that song needs of it is not traced, so the whole file goes in.</summary>
    public bool Nested { get; set; }

    /// <summary>The file the package reads its content from.</summary>
    public string Source => SubsetFile ?? FullPath;
}

/// <summary>One rendered file of a Derived export.</summary>
internal sealed class TxDerivedAsset
{
    public TxCut Cut { get; init; } = null!;

    public string InputName { get; init; } = string.Empty;

    public string File { get; init; } = string.Empty;

    public string TempFile { get; set; } = string.Empty;

    public string DataId { get; init; } = string.Empty;

    public string Sha256 { get; set; } = string.Empty;

    public long Size { get; set; }

    public int Bars { get; set; }

    /// <summary>Gets the bar of the song where the sound starts.</summary>
    public int At { get; init; } = 1;

    /// <summary>Gets or sets the bars the sound lasts, also after the end of the song.</summary>
    public int SoundBars { get; set; }

    /// <summary>Gets the bars it sounds on after its placement, into the tail of the master.</summary>
    public int TailBars => Math.Max(0, SoundBars - Bars);

    public double Seconds { get; set; }

    public bool Identity { get; set; }

    /// <summary>Whether plugins of this computer are in the sound.</summary>
    public bool Frozen { get; init; }

    public List<string> Baked { get; set; } = [];

    public List<string> Keys { get; } = [];
}

/// <summary>Everything an export knows before it writes: it is the same for the preview and for the real export, so the preview never promises something else.</summary>
internal sealed class TxPrepared
{
    public TxExportRequest Request { get; init; } = null!;

    public TxDoc Doc { get; init; } = null!;

    public AmpleDocument Parsed { get; init; } = null!;

    /// <summary>Gets the song as the build read it (<see cref="Parsed"/> can be the text with every module written out).</summary>
    public AmpleDocument Built { get; init; } = null!;

    public TxGraph Graph { get; init; } = null!;

    public TxMarks Marks { get; init; } = null!;

    public BuildReport Report { get; init; } = null!;

    public string SongText { get; set; } = string.Empty;

    public List<TxAsset> Assets { get; } = [];

    public TxDerivedPlan? Derived { get; set; }

    public List<TxDerivedAsset> DerivedAssets { get; } = [];

    public List<string> Warnings { get; } = [];

    public string? MasterDataId { get; set; }

    public string? MasterTakeId { get; set; }

    public string TempFolder { get; set; } = string.Empty;

    public IReadOnlyList<IBlockRenderer> Renderers { get; set; } = [];

    public ControlService Control { get; set; } = null!;

    public List<TxAsset> Left { get; } = [];

    /// <summary>Gets or sets the blocks that play plugins of this computer.</summary>
    public IReadOnlyList<TxPluginBlock> PluginBlocks { get; set; } = [];

    /// <summary>Gets the trackers that play plugins of this computer.</summary>
    public List<TxTrackerPlugins> TrackerPlugins { get; } = [];
}

/// <summary>The export side of <c>.ampletx</c>: eligibility, the build-critical check, the assets, the Derived graph, the preview of the impact and the writing of the package.</summary>
internal static class TxExport
{
    private static readonly string[] TextExtensions = [".amplet", ".amplec", ".ampleseq", ".ampletracker", ".seq", ".lyr", ".module", ".json", ".txt", ".md", ".tsv", ".csv", ".settings"];

    /// <summary>Checks that the export is allowed and works out everything it will do. Nothing is written to the project.</summary>
    public static async Task<TxPrepared> PrepareAsync(ITxProject s, TxExportRequest request, CancellationToken ct)
    {
        if (request.Mode is not ("full" or "derived"))
        {
            throw new AmpleException("AMP5285", "The export mode must be full or derived.");
        }

        TxDoc d = await s.TxDocAsync(request.Path, ct).ConfigureAwait(false);
        if (d.Text != d.Saved || s.IsDocDirty(request.Path))
        {
            throw new AmpleException("AMP5430", "The song has changes that are not saved. Save it first: a package is made from the saved song only.");
        }

        // the package also holds the modules and other songs the project has: unsaved changes in any of them would be left out without a word
        string[] others = [.. s.DirtyDocs().Where(x => !string.Equals(x, request.Path, StringComparison.OrdinalIgnoreCase))];
        if (others.Length > 0)
        {
            throw new AmpleException("AMP5430", "These files of the project have changes that are not saved: " + string.Join(", ", others.Take(5)) + (others.Length > 5 ? $" and {others.Length - 5} more" : string.Empty) + ". Save them first: a package is made from the saved files only.");
        }

        string onDisk = await File.ReadAllTextAsync(s.SongFile(request.Path), ct).ConfigureAwait(false);
        if (onDisk != d.Saved)
        {
            throw new AmpleException("AMP5430", "The file on disk is not the saved song of this session. Reload the song and save it first.");
        }

        AmpleDocument parsed = s.ParseExpanded(d.Text);
        TxGraph graph = new(parsed, s.Spec);
        if (graph.Master is null)
        {
            throw new AmpleException("AMP5431", "The song has no final output (a master block) to export.");
        }

        IReadOnlyList<string> gone = TxTrackers.CheckFiles(s, parsed, graph.Active, ct);   // before the errors of the song: it says what the package would lack

        // only the blocks that contribute to the final output can stop the export
        List<string> problems = [];
        foreach (Diagnostic diag in parsed.Diagnostics.Where(x => x.Severity == Severity.Error))
        {
            BlockNode? owner = parsed.Blocks.FirstOrDefault(b => diag.Line - 1 >= b.Line && diag.Line - 1 <= (b.CloseLine < 0 ? b.Line : b.CloseLine));
            if (owner is null || graph.Active.Contains(owner.Name))
            {
                problems.Add($"line {diag.Line}: {diag.Code} {diag.Message}" + (owner is null ? string.Empty : $" (block {owner.Name})"));
            }
        }

        if (problems.Count > 0)
        {
            throw new AmpleException("AMP5431", "The song cannot be built, so it cannot be exported: " + string.Join("; ", problems));
        }

        // what the build is about to read: a file that changes before it is packed would be another sound than the master
        string reads = BlockFiles.Stamp(TxFiles.Reads(s, parsed, d.Saved, ct));
        IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(ct).ConfigureAwait(false);
        ControlService control = s.NewControl(parsed, renderers);
        BuildReport report = await s.Engine.BuildAsync(parsed, new BuildOptions("bake", null, null, 0, renderers, null, control, null, null) { Store = s.Store }, ct).ConfigureAwait(false);
        List<string> failed = [];
        foreach (string name in graph.Active.Order(StringComparer.Ordinal))
        {
            BlockResult? result = report.Blocks.FirstOrDefault(b => b.Block == name);
            if (result is null || result.TakeId is null || result.Status is not ("rendered" or "cached"))
            {
                BlockNode? b = graph.Block(name);
                failed.Add($"{name} ({result?.Status ?? "not built"}{(string.IsNullOrEmpty(result?.Message) ? string.Empty : ": " + result!.Message)}; line {(b?.Line ?? 0) + 1})");
            }
        }

        if (failed.Count > 0)
        {
            throw new AmpleException("AMP5432", "A block of the final result does not build, so the song cannot be exported: " + string.Join("; ", failed));
        }

        string fallback = string.Empty;
        AmpleDocument built = parsed;
        string songText = d.Saved;
        if (request.Mode == "derived")
        {
            // module instances (use ... as ...) are cut like ordinary blocks: the Derived song is made from the text in which every use is expanded into its blocks
            ExpandedSong expanded = s.Modules().Expand(d.Saved, s.Spec);
            if ((expanded.Used.Count > 0 || expanded.Components is { Count: > 0 }) && !expanded.Diagnostics.Any(x => x.Severity == Severity.Error))
            {
                songText = expanded.Text;
                parsed = Parser.Parse(songText, s.Spec);
                graph = new TxGraph(parsed, s.Spec);
                fallback = "The module and component instances (use ... as ...) are written out as ordinary blocks in this Derived package, so the package needs no files for them.";
            }
        }

        TxPrepared p = new()
        {
            Renderers = renderers,
            Control = control,
            Request = request,
            Doc = d,
            Parsed = parsed,
            Built = built,
            Graph = graph,
            Marks = TxMarks.Parse(songText),
            Report = report,
            SongText = songText,
            MasterTakeId = report.MasterTakeId
        };
        if (report.MasterTakeId is not null)
        {
            p.MasterDataId = AudioData(s.Bank, report.MasterTakeId, null);
        }

        if (fallback.Length > 0)
        {
            p.Warnings.Add(fallback);
        }

        p.Warnings.AddRange(gone);
        p.TrackerPlugins.AddRange(TxTrackers.WithPlugins(s, parsed, ct));
        if (request.Mode == "full" && p.TrackerPlugins.Count > 0)
        {
            p.Warnings.Add("Plugins of this computer play in " + string.Join(", ", p.TrackerPlugins.Select(t => t.Block))
                + ": where they are not installed this song does not build. A Derived package holds the frozen sound of these trackers and plays anywhere.");
        }

        p.TempFolder = Path.Combine(s.TempRoot, "tx-" + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            await PrepareFilesAsync(s, p, ct).ConfigureAwait(false);
            if (BlockFiles.Stamp(TxFiles.Reads(s, p.Built, d.Saved, ct)) != reads)
            {
                throw new AmpleException("AMP5436", "A file of the song changed while the package was made. Nothing was written; export again.");
            }

            if (request.Mode == "derived") await TxDerivedCheck.AddAsync(s, p, ct).ConfigureAwait(false);
            p.PluginBlocks = TxPlugins.Of(s, p);
            p.Warnings.AddRange(TxPlugins.Warnings(p.PluginBlocks));
        }
        catch
        {
            DropTemp(p);
            throw;
        }

        foreach (BlockNode b in graph.All.Where(b => !graph.Active.Contains(b.Name) && !graph.Needed.Contains(b.Name)))
        {
            p.Warnings.Add($"{b.Name} is not part of the final result: it is {(request.Mode == "derived" ? "left out" : "kept in the package, but not built")}.");
        }

        return p;
    }

    /// <summary>Removes the temporary files of an export.</summary>
    /// <param name="p">The export.</param>
    public static void DropTemp(TxPrepared p)
    {
        try
        {
            if (Directory.Exists(p.TempFolder)) Directory.Delete(p.TempFolder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temporary folder that cannot be removed now is removed with .ample/tmp later
        }
    }

    private static async Task PrepareFilesAsync(ITxProject s, TxPrepared p, CancellationToken ct)
    {
        TxExportRequest request = p.Request;
        if (request.Mode == "derived")
        {
            await PrepareDerivedAsync(s, p, ct).ConfigureAwait(false);
        }

        TxFiles.Collect(s, p, ct);
        foreach (TxAsset a in p.Assets)
        {
            FileInfo info = new(a.FullPath);
            a.Size = info.Length;
            a.OriginalSize = info.Length;
            a.OriginalFileName = info.Name;
            await using FileStream stream = new(a.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            a.Sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
        }

        if (!request.WholeSets && p.Assets.Any(a => a.IsSetFile || a.EntryPath.EndsWith(".sf2", StringComparison.OrdinalIgnoreCase)))
        {
            UsageTrace? trace = null;
            try
            {
                trace = await TraceAsync(s, p, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                p.Warnings.Add("What the song needs could not be found out (" + ex.Message + "), so the whole sets are included.");
            }

            if (trace is not null)
            {
                await SelectNeededAsync(p, trace, ct).ConfigureAwait(false);
            }
        }

        foreach (IGrouping<string, TxAsset> same in p.Assets.GroupBy(a => a.EntryPath, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            p.Warnings.Add($"{string.Join(" and ", same.Select(a => a.EntryPath))} differ only in capitals. A package cannot hold both, because many computers see one file: "
                + "give one of them another name first.");
        }
    }

    /// <summary>The id of the sound of a take: the output with this role, or the main one.</summary>
    internal static string? AudioData(Takebank bank, string takeId, string? role)
    {
        TakeRead take = bank.ReadTake(bank.ResolveTakeId(takeId));
        string[] preferred = ["master", "mix", "mixed", "audio", "out"];
        IEnumerable<TakeDataRef> data = role is not null ? take.Take.Data.Where(x => x.Role == role) : take.Take.Data.OrderBy(x => { int i = Array.IndexOf(preferred, x.Role); return i < 0 ? preferred.Length : i; });
        foreach (TakeDataRef d in data)
        {
            using Stream st = bank.OpenData(d.DataId);
            byte[] head = new byte[4];
            if (st.Read(head, 0, 4) == 4 && head[0] == 'R' && head[1] == 'I' && head[2] == 'F' && head[3] == 'F')
            {
                return d.DataId;
            }
        }

        return null;
    }

    private static async Task PrepareDerivedAsync(ITxProject s, TxPrepared p, CancellationToken ct)
    {
        TxDerivedPlan plan = p.Graph.PlanDerived(
            p.Marks,
            // a plugin block goes along with its sound
            b => p.TrackerPlugins.Any(t => t.Block == b.Name) || (!TxPlugins.Is(b) && BlockFiles.Of(s.Root, s.AmpleRoot, p.Parsed, b, null, s.Spec, ct).Count > 0));
        p.Derived = plan;
        if (plan.Conflicts.Count > 0)
        {
            throw new AmpleException("AMP5434", "The Derived export has conflicts that must be resolved first: " + string.Join("; ", plan.Conflicts));
        }

        Directory.CreateDirectory(p.TempFolder);
        Dictionary<string, TxDerivedAsset> byData = new(StringComparer.Ordinal);
        Dictionary<string, TxInput> inputs = new(StringComparer.Ordinal);
        HashSet<string> names = new(p.Graph.All.Select(b => b.Name), StringComparer.OrdinalIgnoreCase);
        int songBars = s.Engine.SongBars(p.Parsed);
        foreach (TxCut cut in plan.Cuts)
        {
            BlockResult result = p.Report.Blocks.First(b => b.Block == cut.Block);
            string dataId = AudioData(s.Bank, result.TakeId!, cut.Port) ?? throw new AmpleException("AMP5433",
                $"The output {cut.Key} has no audio that can be rendered, so it cannot be a Derived boundary.");
            BlockNode? cutNode = p.Graph.Block(cut.Block);
            int at = cutNode is null ? 1 : BuildEngine.FirstBarOf(p.Parsed, cutNode);
            string place = FormattableString.Invariant($"{dataId}|{at}");   // the same sound at two places of the song is two inputs
            if (!byData.TryGetValue(place, out TxDerivedAsset? asset))
            {
                // the sound of plugins that another computer may not have is called what it is: frozen
                bool frozen = p.TrackerPlugins.Any(t => t.Block == cut.Block || p.Graph.Reaches(t.Block, null, cut.Block));
                string wanted = Safe((frozen ? "frozen_" : "derived_") + cut.Block + (cut.Port is "out" or "audio" ? string.Empty : "_" + cut.Port)), name = wanted;
                for (int n = 2; !names.Add(name); n++) name = FormattableString.Invariant($"{wanted}_{n}");   // never the name of a block that stays
                string tempFile = Path.Combine(p.TempFolder, name + ".wav");
                await using (Stream source = s.Bank.OpenData(dataId))
                await using (FileStream target = new(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    await source.CopyToAsync(target, ct).ConfigureAwait(false);
                }

                (int rate, int channels, int bits, double seconds) = WavInfo(tempFile);
                _ = (rate, channels, bits);
                asset = new TxDerivedAsset
                {
                    Cut = cut,
                    Frozen = frozen,
                    InputName = name,
                    File = "derived/" + name + ".wav",
                    TempFile = tempFile,
                    DataId = dataId,
                    Seconds = seconds,
                    At = at,
                    // placed no longer than the song, or it would make the song longer; what sounds after its end goes into the tail of the master
                    SoundBars = BarsOf(p.Parsed, at, seconds),
                    Bars = Math.Max(1, Math.Min(BarsOf(p.Parsed, at, seconds), songBars - at + 1)),
                };
                FileInfo info = new(tempFile);
                asset.Size = info.Length;
                await using FileStream hashed = new(tempFile, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
                asset.Sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(hashed, ct).ConfigureAwait(false));
                asset.Baked = [.. p.Graph.BakedBy(cut, plan.Live)];
                byData[place] = asset;
                p.DerivedAssets.Add(asset);
            }

            asset.Keys.Add(cut.Key);
        }

        // what said how long the song is can be in the sound now: the input that ends last then lasts until the end of the song
        string Text()
        {
            foreach (TxDerivedAsset a in p.DerivedAssets)
            {
                foreach (string key in a.Keys) inputs[key] = new TxInput(a.InputName, a.File, a.At, a.Bars, a.TailBars);
            }

            return p.Graph.DerivedText(plan, inputs);
        }

        AmpleDocument Read(string text) => Parser.Parse(text, s.Spec, new ParseOptions { RequireProjectLine = true });
        p.SongText = Text();
        if (p.DerivedAssets.MaxBy(a => a.At + a.Bars) is { } last && s.Engine.SongBars(Read(p.SongText)) < songBars)
        {
            last.Bars = songBars - last.At + 1;
            p.SongText = Text();
        }

        foreach (TxDerivedAsset a in p.DerivedAssets)
        {
            TxCut cut = a.Cut;
            BlockNode? cutBlock = p.Graph.Block(cut.Block);
            if (cut.RawSource)
            {
                a.Identity = true;
                p.Warnings.Add($"{cut.Key}: this source has no transformed Derived boundary. The exported audio is effectively identical to the output of the source ({cut.Key}); the path goes straight into {string.Join(", ", p.Graph.Consumers(cut.Block, cut.Port).Select(e => e.ToBlock + "." + e.ToInput))}. Mark a block further down as a boundary, or choose Always include as-is.");
            }
            else if (cutBlock is not null && p.Graph.MainIn(cutBlock) is { } mainIn)
            {
                TxEdge? feeder = p.Graph.Edges.FirstOrDefault(e => e.ToBlock == cut.Block && e.ToInput == mainIn && !e.Disabled);
                if (feeder is not null && p.Report.Blocks.FirstOrDefault(b => b.Block == feeder.FromBlock)?.TakeId is { } feederTake && AudioData(s.Bank, feederTake, feeder.FromPort) == a.DataId)
                {
                    a.Identity = true;
                    p.Warnings.Add($"{cut.Key}: the boundary changed nothing audible; the exported audio is identical to the audio that went in ({feeder.FromBlock}.{feeder.FromPort}).");
                }
            }
        }

        AmpleDocument reparsed = Read(p.SongText);
        string[] errors = [.. reparsed.Diagnostics.Where(x => x.Severity == Severity.Error).Select(x => $"line {x.Line}: {x.Message}")];
        if (errors.Length > 0)
        {
            throw new AmpleException("AMP5433", "The Derived song could not be made correctly: " + string.Join("; ", errors));
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, UsageTrace> Traces = new(StringComparer.Ordinal);

    /// <summary>Runs the build once more with a recorder, so it is known which samples were played and which SoundFont presets were used (the result is kept for this saved state).</summary>
    private static async Task<UsageTrace> TraceAsync(ITxProject s, TxPrepared p, CancellationToken ct)
    {
        string key = (p.MasterTakeId ?? string.Empty) + "|" + Sha(p.Doc.Saved);
        if (Traces.TryGetValue(key, out UsageTrace? known))
        {
            return known;
        }

        UsageTrace trace = new();
        // the traced build goes into a temporary takebank, so the project's own takes stay untouched
        string scratch = Path.Combine(p.TempFolder, "trace-project");
        using (OpenProject created = await ProjectStore.CreateAsync(s.Fs, s.Clock, new GuidV7Generator(), scratch, "trace", null, ct).ConfigureAwait(false))
        {
            _ = created;
        }

        BuildEngine engine = new(Takebank.Open(s.Fs, s.Clock, scratch), s.Spec, s.Manifest.Id, s.Root, s.AmpleRoot);
        BuildReport again = await engine.BuildAsync(p.Parsed, new BuildOptions("bake", null, null, 0, p.Renderers, null, p.Control, null, null) { Trace = trace }, ct).ConfigureAwait(false);
        string[] failed = [.. p.Graph.Active.Where(n => again.Blocks.FirstOrDefault(b => b.Block == n) is not { Status: "rendered" or "cached" })];
        if (failed.Length > 0)
        {
            throw new AmpleException("AMP5432", "The traced build did not finish, so what the song needs could not be found out: " + string.Join(", ", failed) + ". Export with the whole sets to skip this step.");
        }

        Traces[key] = trace;
        return trace;
    }

    /// <summary>Keeps in the package only what the build used: the presets of a SoundFont (as a smaller SoundFont) and the samples of a set that were played (with all their variants).</summary>
    private static Task SelectNeededAsync(TxPrepared p, UsageTrace trace, CancellationToken ct)
    {
        Directory.CreateDirectory(p.TempFolder);
        bool Traced(TxAsset a) => !a.Nested && a.UsedBy.All(b => p.Graph.Active.Contains(b));
        static string Untraced(IEnumerable<TxAsset> of, string what) =>
            of.Any(a => a.Nested) ? $"a song that this song imports also uses {what}" : $"a block that is not part of the final result also uses {what}";
        List<TxAsset> drop = [];
        foreach (TxAsset a in p.Assets.Where(x => x.EntryPath.EndsWith(".sf2", StringComparison.OrdinalIgnoreCase)))
        {
            ct.ThrowIfCancellationRequested();
            if (!Traced(a))
            {
                a.Reason = Untraced([a], "it");
                continue;
            }

            List<(int Bank, int Program)> presets = [.. a.UsedBy.SelectMany(b => trace.PresetsOf(b)).Where(x => string.Equals(Path.GetFullPath(x.Path), a.FullPath, StringComparison.OrdinalIgnoreCase)).Select(x => (x.Bank, x.Program)).Distinct()];
            if (presets.Count == 0)
            {
                a.Reason = "the build did not report which presets it used";
                continue;
            }

            string subset = System.IO.Path.Combine(p.TempFolder, "subset-" + a.Sha256[..12] + ".sf2");
            Ample.Audio.Instruments.Sf2Subset.Result made = Ample.Audio.Instruments.Sf2Subset.Write(a.FullPath, presets, subset, $"A subset of {System.IO.Path.GetFileName(a.FullPath)} (SHA-256 {a.Sha256}) with the presets this song uses; made by AMPLE for an .ampletx package.");
            a.SubsetFile = subset;
            a.SubsetOf = a.Sha256;
            a.Selection = "needed";
            a.Presets.AddRange(made.Presets);
            a.SubsetInstruments = made.Instruments;
            a.SubsetSamples = made.Samples;
            a.Size = made.SubsetBytes;
            using FileStream stream = new(subset, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            a.Sha256 = Convert.ToHexStringLower(SHA256.HashData(stream));
        }

        foreach (IGrouping<string, TxAsset> folder in p.Assets.Where(x => x.IsSetFile && x.EntryPath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)).GroupBy(x => System.IO.Path.GetDirectoryName(x.FullPath)!, StringComparer.OrdinalIgnoreCase))
        {
            if (!folder.All(Traced))
            {
                foreach (TxAsset a in folder)
                {
                    a.Reason = Untraced(folder, "this set");
                }

                continue;
            }

            HashSet<string> played = new(StringComparer.Ordinal);
            foreach (string block in folder.SelectMany(x => x.UsedBy).Distinct())
            {
                played.UnionWith(trace.SamplesOf(block));
            }

            HashSet<string> keptNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (TxAsset a in folder.Where(x => played.Contains("sha256:" + x.Sha256)))
            {
                keptNames.Add(Ample.Audio.Engine.Instrument.ParseName(System.IO.Path.GetFileNameWithoutExtension(a.FullPath).ToLowerInvariant()).Name);
            }

            foreach (TxAsset a in folder)
            {
                string name = Ample.Audio.Engine.Instrument.ParseName(System.IO.Path.GetFileNameWithoutExtension(a.FullPath).ToLowerInvariant()).Name;
                if (a.ReadByName || keptNames.Contains(name))
                {
                    a.Selection = "needed";
                }
                else
                {
                    drop.Add(a);
                }
            }
        }

        foreach (TxAsset a in drop)
        {
            p.Assets.Remove(a);
            p.Left.Add(a);
        }

        return Task.CompletedTask;
    }

    /// <summary>The place of a file in the package, by where it lies.</summary>
    internal static TxAsset Classify(string full, string root, IReadOnlyList<string> packs)
    {
        if (full.StartsWith(root, TxFiles.Compare))
        {
            string rel = full[root.Length..].Replace('\\', '/');
            return new TxAsset { EntryPath = rel, FullPath = full, OriginalPath = rel, Kind = "project" };
        }

        foreach (string pack in packs)
        {
            string prefix = Path.GetFullPath(pack).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (full.StartsWith(prefix, TxFiles.Compare))
            {
                string rel = full[prefix.Length..].Replace('\\', '/');
                string reference = rel == "licensed/musescore-general/MuseScore_General.sf2" ? "pack:musescore-general" : "pack:" + rel;
                return new TxAsset { EntryPath = "packs/" + rel, FullPath = full, OriginalPath = reference, Kind = "pack" };
            }
        }

        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..8];
        return new TxAsset { EntryPath = "external/" + hash + "/" + Path.GetFileName(full), FullPath = full, OriginalPath = Path.GetFileName(full), Kind = "external" };
    }

    private static string Safe(string name) => new([.. name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_')]);

    /// <summary>Sample rate, channels, bits and duration of a WAV file.</summary>
    internal static (int Rate, int Channels, int Bits, double Seconds) WavInfo(string path)
    {
        using FileStream f = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return WavInfo(f);
    }

    /// <exception cref="AmpleException">AMP5433 when the bytes are no WAV file.</exception>
    internal static (int Rate, int Channels, int Bits, double Seconds) WavInfo(Stream f)
    {
        Span<byte> head = stackalloc byte[16];
        if (f.ReadAtLeast(head[..12], 12, throwOnEndOfStream: false) < 12 || !head[..4].SequenceEqual("RIFF"u8)) throw NotWav();
        int rate = 0, channels = 0, bits = 0;
        while (f.Position + 8 <= f.Length)
        {
            f.ReadExactly(head[..8]);
            bool format = head[..4].SequenceEqual("fmt "u8), data = head[..4].SequenceEqual("data"u8);
            int size = BinaryPrimitives.ReadInt32LittleEndian(head[4..]);
            long left = f.Length - f.Position;
            if (data)
            {
                long length = size < 0 ? left : Math.Min(size, left);   // a size that was never filled in: the rest of the file, as the readers of the samples take it
                return (rate, channels, bits, rate <= 0 || channels <= 0 || bits < 8 ? 0 : length / (double)(channels * (bits / 8)) / rate);
            }

            // a chunk that goes back is read for ever, one that is too long points past the end (SA-14)
            if (size < 0 || size > left || (format && size < 16)) throw NotWav();
            if (format)
            {
                f.ReadExactly(head);
                channels = BinaryPrimitives.ReadInt16LittleEndian(head[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(head[4..]);
                bits = BinaryPrimitives.ReadInt16LittleEndian(head[14..]);
                size -= 16;
            }

            f.Seek(size + (size & 1), SeekOrigin.Current);
        }

        return (rate, channels, bits, 0);
    }

    private static AmpleException NotWav() => new("AMP5433", "The rendered audio is not a WAV file.");

    /// <summary>The preview of the impact of an export, in the words of the user interface.</summary>
    public static JsonObject Impact(ITxProject s, TxPrepared p)
    {
        JsonObject o = new()
        {
            ["mode"] = p.Request.Mode,
            ["song"] = p.Request.Path,
            ["includeMaster"] = p.Request.IncludeMaster,
            ["compress"] = p.Request.Compress,
            ["saved"] = true,
            ["build"] = new JsonObject { ["ok"] = true, ["blocksInFinalResult"] = p.Graph.Active.Count, ["blocksInSong"] = p.Graph.All.Count(), ["masterTake"] = p.MasterTakeId },
            ["marks"] = new JsonObject { ["bake"] = new JsonArray([.. p.Marks.Bake.Select(x => (JsonNode)x)]), ["asIs"] = new JsonArray([.. p.Marks.AsIs.Select(x => (JsonNode)x)]) },
            ["assets"] = new JsonArray([.. p.Assets.Select(a => (JsonNode)new JsonObject { ["path"] = a.EntryPath, ["kind"] = a.Kind, ["sha256"] = a.Sha256, ["size"] = a.Size, ["usedBy"] = new JsonArray([.. a.UsedBy.Select(x => (JsonNode)x)]), ["originalPath"] = a.OriginalPath, ["selection"] = a.Selection, ["originalSize"] = a.OriginalSize, ["presets"] = a.SubsetOf is null ? null : new JsonArray([.. a.Presets.Select(x => (JsonNode)x)]), ["whole"] = a.Reason.Length > 0 ? a.Reason : null })]),
            ["leftOut"] = new JsonObject { ["files"] = p.Left.Count, ["bytes"] = p.Left.Sum(x => x.OriginalSize), ["note"] = "Files of sample sets that this song never plays. Export with the whole sets to include them." },
            ["wholeSets"] = p.Request.WholeSets,
            ["suggestedMode"] = p.TrackerPlugins.Count > 0 ? "derived" : "full",
            ["trackerPlugins"] = TxTrackers.Manifest(p.TrackerPlugins),
            ["blockPlugins"] = TxPlugins.Manifest(p.PluginBlocks),
            ["warnings"] = new JsonArray([.. p.Warnings.Select(x => (JsonNode)x)]),
        };
        long total = p.Assets.Sum(a => a.Size) + p.DerivedAssets.Sum(a => a.Size)
            + p.PluginBlocks.DistinctBy(b => b.Key).Sum(b => b.Sounds.Sum(x => x.Size)) + (p.Request.IncludeMaster && p.MasterDataId is not null ? MasterSize(s, p) : 0);
        o["approximateBytes"] = (total + 2) / 3 * 4 + (total / 57 * 1);
        o["master"] = new JsonObject { ["included"] = p.Request.IncludeMaster && p.MasterDataId is not null, ["state"] = p.MasterDataId is null ? "none" : "current", ["takeId"] = p.MasterTakeId };
        if (p.Request.Mode == "derived" && p.Derived is { } plan)
        {
            JsonArray paths = [];
            foreach (TxDerivedAsset a in p.DerivedAssets)
            {
                paths.Add(new JsonObject
                {
                    ["generatedAsset"] = a.File,
                    ["inputBlock"] = a.InputName,
                    ["sha256"] = a.Sha256,
                    ["size"] = a.Size,
                    ["seconds"] = Math.Round(a.Seconds, 2),
                    ["boundary"] = a.Cut.Explicit ? "explicit" : a.Cut.RawSource ? "none (straight from the source)" : "automatic",
                    ["boundaryBlock"] = a.Cut.Block,
                    ["output"] = a.Cut.Key,
                    ["origin"] = a.Cut.Origin,
                    ["bakedBlocks"] = new JsonArray([.. a.Baked.Select(x => (JsonNode)x)]),
                    ["usedBy"] = new JsonArray([.. a.Keys.Select(x => (JsonNode)x)]),
                    ["identity"] = a.Identity,
                    ["frozen"] = a.Frozen,
                    ["originalSourceEmbedded"] = false,
                    ["fullUpstreamReconstructionAfterImport"] = false,
                    ["editableDownstream"] = new JsonArray([.. plan.Live.Where(n => p.Graph.Reaches(a.Cut.Block, a.Cut.Port, n) || p.Graph.Consumers(a.Cut.Block, a.Cut.Port).Any(e => e.ToBlock == n)).Select(x => (JsonNode)x)]),
                    ["includeAsIsOverride"] = false,
                });
            }

            JsonArray kept = [];
            foreach (string name in plan.KeptSources)
            {
                kept.Add(new JsonObject { ["block"] = name, ["originalSourceEmbedded"] = true, ["includeAsIsOverride"] = p.Marks.AsIs.Any(a => a.Split('.')[0] == name), ["files"] = new JsonArray([.. p.Assets.Where(a => a.UsedBy.Contains(name)).Select(a => (JsonNode)a.EntryPath)]) });
            }

            o["derived"] = new JsonObject
            {
                ["paths"] = paths,
                ["keptSources"] = kept,
                ["editableBlocks"] = new JsonArray([.. plan.Live.Select(x => (JsonNode)x)]),
                ["droppedBlocks"] = new JsonArray([.. p.Graph.All.Where(b => !plan.Live.Contains(b.Name)).Select(b => (JsonNode)b.Name)]),
            };
        }

        return o;
    }

    private static long MasterSize(ITxProject s, TxPrepared p)
    {
        using Stream st = s.Bank.OpenData(p.MasterDataId!);
        return st.Length;
    }

    /// <summary>Writes the package. The temporary files of the export are gone afterwards, whatever happens.</summary>
    public static async Task<JsonObject> WriteAsync(ITxProject s, TxPrepared p, CancellationToken ct)
    {
        try
        {
            return await WritePackageAsync(s, p, ct).ConfigureAwait(false);
        }
        finally
        {
            DropTemp(p);
        }
    }

    private static async Task<JsonObject> WritePackageAsync(ITxProject s, TxPrepared p, CancellationToken ct)
    {
        TxExportRequest r = p.Request;
        string folder = (r.Folder ?? "exports").Replace('\\', '/').Trim('/');
        string songName = System.IO.Path.GetFileNameWithoutExtension(r.Path);
        string name = Safe(string.IsNullOrWhiteSpace(r.Name) ? $"{songName}-{r.Mode}" : r.Name!);
        string relative = r.Target ?? (folder.Length == 0 ? name : folder + "/" + name) + ".ampletx";
        string target = r.Target ?? ProjectPath.Resolve(s.Fs, s.Root, relative);
        if (File.Exists(target) || File.Exists(target + ".zip"))
        {
            throw new AmpleException("AMP5435", $"There is already a package called {relative}. Choose another name: an existing package is never overwritten.");
        }

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        List<TxSource> sources = [];
        sources.Add(new TxSource(r.Path, AmpleTx.Roles.Song, "text/plain", System.IO.Path.GetFileName(r.Path), r.Path, Text: p.SongText, Info: r.Mode == "derived" ? new JsonObject { ["derivedFrom"] = Sha(p.Doc.Saved), ["note"] = "The song of a Derived export: the graph before the audio inputs below is not in this package." } : null));
        foreach (TxAsset a in p.Assets)
        {
            sources.Add(new TxSource(a.EntryPath, a.Role, MediaOf(a.EntryPath), System.IO.Path.GetFileName(a.FullPath), a.OriginalPath, File: a.Source, Info: AssetInfo(a),
                ExpectedSha256: a.Sha256));
        }

        FlacPreview? flac = r.Flac && r.Mode == "derived" ? await TxFlac.ApprovedAsync(r.FlacApproval, s, p, ct).ConfigureAwait(false) : null;
        foreach (TxDerivedAsset a in p.DerivedAssets)
        {
            FlacStem? stem = flac?.Stems.FirstOrDefault(x => x.File == a.File && x.Supported);
            string entryPath = stem is null ? a.File : System.IO.Path.ChangeExtension(a.File, ".flac").Replace('\\', '/');
            sources.Add(new TxSource(entryPath, AmpleTx.Roles.Derived, stem is null ? "audio/wav" : "audio/flac", System.IO.Path.GetFileName(entryPath), a.Cut.Key, File: stem?.FlacFile ?? a.TempFile, Info: new JsonObject
            {
                ["codec"] = stem is null ? "wav" : "flac",
                ["bitDepth"] = stem is null ? null : TxFlac.BitsOf(a.TempFile),
                ["decodedPath"] = stem is null ? null : a.File,
                ["wavSha256"] = stem is null ? null : a.Sha256,
                ["wavSize"] = stem is null ? null : a.Size,
                ["samplesSha256"] = stem is null ? null : TxFlac.DataSha(a.TempFile),
                ["decodedIdentical"] = stem?.IdenticalFile,
                ["samplesIdentical"] = stem?.IdenticalSamples,
                ["flacNote"] = stem is null ? null : "Stored as FLAC at the owner's request after listening to the result before and after; there is no guarantee that the decoded audio equals the original file.",
                ["renderedFrom"] = a.Cut.Key,
                ["boundary"] = a.Cut.Explicit ? "explicit" : a.Cut.RawSource ? "source" : "automatic",
                ["bakedBlocks"] = new JsonArray([.. a.Baked.Select(x => (JsonNode)x)]),
                ["inputBlock"] = a.InputName,
                ["identity"] = a.Identity,
                ["seconds"] = Math.Round(a.Seconds, 3),
                ["bars"] = a.Bars,
                ["tailBars"] = a.TailBars,
                ["at"] = a.At,
            }, ExpectedSha256: stem?.FlacSha256 ?? a.Sha256));
        }

        sources.AddRange(await TxPlugins.SourcesAsync(s, p.PluginBlocks, System.IO.Path.Combine(p.TempFolder, "plugin-sounds"), ct).ConfigureAwait(false));
        JsonObject? masterInfo = null;
        string? masterTemp = null;
        if (r.IncludeMaster && p.MasterDataId is not null)
        {
            masterTemp = System.IO.Path.Combine(p.TempFolder, "master.wav");
            Directory.CreateDirectory(p.TempFolder);
            await using (Stream source = s.Bank.OpenData(p.MasterDataId))
            await using (FileStream copy = new(masterTemp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            {
                await source.CopyToAsync(copy, ct).ConfigureAwait(false);
            }

            (int rate, int channels, int bits, double seconds) = WavInfo(masterTemp);
            TakeRead take = s.Bank.ReadTake(s.Bank.ResolveTakeId(p.MasterTakeId!));
            masterInfo = new JsonObject
            {
                ["entry"] = "master/" + songName + ".wav",
                ["format"] = "wav",
                ["codec"] = bits == 16 ? "pcm_s16le" : "pcm",
                ["sampleRate"] = rate,
                ["bitDepth"] = bits,
                ["channels"] = channels,
                ["channelLayout"] = channels == 2 ? "stereo" : channels == 1 ? "mono" : channels + " channels",
                ["durationSeconds"] = Math.Round(seconds, 3),
                ["renderedAt"] = take.Take.Created.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                ["takeId"] = p.MasterTakeId,
                ["belongsToState"] = StateHash(p),
                ["stateKind"] = "the saved song of this package, built from exactly the files in it",
            };
            sources.Add(new TxSource("master/" + songName + ".wav", AmpleTx.Roles.Master, "audio/wav", songName + ".wav", "master", File: masterTemp, Info: masterInfo));
        }

        JsonObject manifest = Manifest(s, p, masterInfo);
        if (flac is not null)
        {
            manifest["flac"] = true;
        }

        string sha = TxWriter.Write(target, r.Mode, manifest, sources, ct);

        JsonObject result = new() { ["path"] = relative, ["sha256"] = sha, ["size"] = new FileInfo(target).Length, ["mode"] = r.Mode, ["masterIncluded"] = masterInfo is not null, ["entries"] = sources.Count };
        if (r.Compress)
        {
            string zip;
            try
            {
                zip = TxPackage.Compress(target);
            }
            finally
            {
                if (r.ZipOnly) File.Delete(target);   // made just above
            }

            result["zip"] = relative + ".zip";
            result["zipSize"] = new FileInfo(zip).Length;
            result["zipSha256"] = TxFiles.Sha(zip);
        }

        return result;
    }

    private static JsonObject AssetInfo(TxAsset a)
    {
        JsonObject o = new() { ["usedBy"] = new JsonArray([.. a.UsedBy.Select(x => (JsonNode)x)]), ["kind"] = a.Kind, ["selection"] = a.Selection };
        if (a.SubsetOf is not null)
        {
            o["subsetOf"] = a.SubsetOf;
            o["originalFileName"] = a.OriginalFileName;
            o["originalSize"] = a.OriginalSize;
            o["presets"] = new JsonArray([.. a.Presets.Select(x => (JsonNode)x)]);
            o["instruments"] = a.SubsetInstruments;
            o["samples"] = a.SubsetSamples;
        }

        if (a.Reason.Length > 0)
        {
            o["whole"] = a.Reason;
        }

        return o;
    }

    private static JsonObject? executable;

    /// <summary>The file name and SHA-256 of the program that made the package (the entry assembly), kept for later comparison; nothing reads it back yet.</summary>
    private static JsonObject ExecutableInfo()
    {
        if (executable is not null)
        {
            return (JsonObject)executable.DeepClone();
        }

        // Assembly.Location is empty in a single-file program; the entry assembly name next to the program, else the program itself.
        string? path = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name is { } entryName ? Path.Combine(AppContext.BaseDirectory, entryName + ".dll") : null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            path = Environment.ProcessPath ?? throw new InvalidOperationException("The program file is unknown.");
        }

        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        executable = new JsonObject { ["file"] = System.IO.Path.GetFileName(path), ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(stream)) };
        return (JsonObject)executable.DeepClone();
    }

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string MediaOf(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".wav" => "audio/wav",
        ".flac" => "audio/flac",
        ".mp3" => "audio/mpeg",
        ".ogg" => "audio/ogg",
        ".mid" or ".midi" => "audio/midi",
        ".sf2" or ".sf3" => "audio/x-soundfont",
        var e when TextExtensions.Contains(e) => "text/plain",
        _ => "application/octet-stream",
    };

    /// <summary>The state the package is made from: the song of the package and the hash of every file in it.</summary>
    internal static string StateHash(TxPrepared p)
    {
        StringBuilder text = new();
        text.Append(Sha(p.SongText)).Append('\n');
        foreach (TxAsset a in p.Assets.OrderBy(x => x.EntryPath, StringComparer.Ordinal))
        {
            text.Append(a.EntryPath).Append(':').Append(a.Sha256).Append('\n');
        }

        foreach (TxDerivedAsset a in p.DerivedAssets.OrderBy(x => x.File, StringComparer.Ordinal))
        {
            text.Append(a.File).Append(':').Append(a.Sha256).Append('\n');
        }

        return Sha(text.ToString());
    }

    // how many bars a sound lasts, from the bar where it starts
    private static int BarsOf(AmpleDocument doc, int origin, double seconds)
    {
        double end = SongPlaces.BarsAt(doc.Project, SongPlaces.SecondsAt(doc.Project, origin) + seconds);
        return Math.Max(1, (int)Math.Ceiling(end - origin - 1e-6));
    }

    private static string MeterText(ProjectInfo? project)
    {
        (int top, int bottom) = (project?.MeterNumerator ?? 4, project?.MeterDenominator ?? 4);
        TimelineEntry[] later = [.. (project?.Timeline?.Entries ?? []).Where(e => e.IsMeter)];
        return $"{top}/{bottom}" + string.Concat(later.Select(e => $", {e.Numerator}/{e.Denominator} from bar {e.Bar}"));
    }

    private static string TempoText(ProjectInfo? project)
    {
        TimelineEntry[] later = [.. (project?.Timeline?.Entries ?? []).Where(e => !e.IsMeter)];
        if (later.Length == 0) return "one tempo for the whole song";
        return project!.Tempo.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + string.Concat(later.Select(e => ", " + e.Value()));
    }

    private static JsonObject Manifest(ITxProject s, TxPrepared p, JsonObject? master)
    {
        AmpleDocument doc = p.Parsed;
        ProjectManifest pm = ProjectFile.Load(System.IO.Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile));
        string version = typeof(TxExport).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false).OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "unknown";
        JsonObject song = new()
        {
            ["name"] = doc.Project?.Name,
            ["tempo"] = doc.Project?.Tempo,
            ["masterSeed"] = doc.Project?.MasterSeed.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["features"] = new JsonObject([.. doc.Features.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value))]),
            ["lint"] = new JsonObject([.. doc.Lint.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value))]),
            ["assist"] = doc.Assist,
            ["pluginSettings"] = new JsonObject([.. doc.Settings.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value))]),
            ["timeSignature"] = MeterText(doc.Project),
            ["tempoMap"] = TempoText(doc.Project),
        };
        JsonObject projectSettings = new()
        {
            ["masterSeed"] = pm.MasterSeed.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["defaultEngine"] = pm.Settings.DefaultEngine,
        };
        (int rate, int channels, int bits) = (44100, 2, 16);
        if (master is not null)
        {
            rate = master["sampleRate"]!.GetValue<int>();
            channels = master["channels"]!.GetValue<int>();
            bits = master["bitDepth"]!.GetValue<int>();
        }

        JsonObject render = new() { ["sampleRate"] = rate, ["channels"] = channels, ["bitDepth"] = bits, ["dsp"] = "integer", ["container"] = "wav", ["resampler"] = "built-in (AMPLE)", ["outputCodec"] = "pcm_s" + bits + "le" };
        JsonObject settings = new() { ["song"] = song, ["project"] = projectSettings, ["render"] = render };
        string settingsFingerprint = Sha(settings.ToJsonString());

        // a Derived package asks only for what is in it: a baked block needs no renderer or plugin any more
        bool InPackage(BlockNode b) => p.Derived is null || p.Derived.Live.Contains(b.Name);
        JsonArray blocks = [];
        SortedDictionary<string, JsonObject> renderers = new(StringComparer.Ordinal);
        SortedSet<string> toolprints = new(StringComparer.Ordinal);
        foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped && InPackage(b)).OrderBy(b => b.Name, StringComparer.Ordinal))
        {
            JsonObject entry = new() { ["name"] = b.Name, ["type"] = b.Type, ["class"] = b.Class, ["version"] = b.Version, ["inFinalResult"] = p.Graph.Active.Contains(b.Name) };
            if (s.Spec.Templates.TryGetValue(b.Type, out TemplateSpec? template))
            {
                entry["templateVersion"] = template.Class + "@" + template.Version;
                if (template.Plugin is not null)
                {
                    entry["plugin"] = template.Plugin;
                }
            }

            BlockResult? result = p.Report.Blocks.FirstOrDefault(x => x.Block == b.Name);
            if (result?.TakeId is not null)
            {
                JsonNode? plan = JsonNode.Parse(s.Bank.ReadTake(s.Bank.ResolveTakeId(result.TakeId)).Plan.CanonicalJson);
                if (plan?["plugin"] is JsonObject pl)
                {
                    entry["renderer"] = pl.DeepClone();
                    renderers[pl["id"]!.GetValue<string>()] = (JsonObject)pl.DeepClone();
                }

                if (plan?["toolprint"] is { } tp)
                {
                    entry["toolprint"] = tp.DeepClone();
                    toolprints.Add(tp.ToJsonString());
                }
            }

            blocks.Add(entry);
        }

        foreach (TxDerivedAsset a in p.DerivedAssets)
        {
            TemplateSpec? template = s.Spec.Templates.GetValueOrDefault("import-audio");
            blocks.Add(new JsonObject
            {
                ["name"] = a.InputName,
                ["type"] = "import-audio",
                ["templateVersion"] = template is null ? null
                : template.Class + "@" + template.Version,
                ["inFinalResult"] = true
            });
        }

        JsonArray plugins = [];
        IEnumerable<string> usedPlugins = p.Graph.All.Where(b => p.Graph.Active.Contains(b.Name) && InPackage(b)
            && s.Spec.Templates.TryGetValue(b.Type, out TemplateSpec? t) && t.Plugin
            is not null).Select(b => s.Spec.Templates[b.Type].Plugin!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        (IReadOnlyList<Ample.Plugins.DiscoveredPlugin> found, _) = Ample.Plugins.PluginHost.Discover(Ample.Plugins.Analysis.AudioTranscriptionJob.InstalledPluginFolders(s.AmpleRoot));
        foreach (string id in usedPlugins)
        {
            Ample.Plugins.DiscoveredPlugin? plugin = found.FirstOrDefault(x => x.Manifest.Id == id);
            plugins.Add(new JsonObject { ["id"] = id, ["version"] = plugin?.Manifest.Version, ["installed"] = plugin is not null, ["fingerprint"] = plugin is null ? null : Sha(plugin.Manifest.Id + "@" + plugin.Manifest.Version + "/" + plugin.Manifest.Determinism + "/" + string.Join(",", plugin.Manifest.Blocks)) });
        }

        JsonArray models = [];
        foreach (TxAsset a in p.Assets.Where(a => a.EntryPath.EndsWith(".sf2", StringComparison.OrdinalIgnoreCase)))
        {
            models.Add(new JsonObject { ["kind"] = "soundfont", ["reference"] = a.OriginalPath, ["file"] = a.EntryPath, ["sha256"] = a.Sha256, ["size"] = a.Size, ["selection"] = a.Selection, ["subsetOf"] = a.SubsetOf, ["originalFileName"] = a.SubsetOf is null ? null : a.OriginalFileName, ["presets"] = a.SubsetOf is null ? null : new JsonArray([.. a.Presets.Select(x => (JsonNode)x)]), ["instruments"] = a.SubsetOf is null ? null : a.SubsetInstruments, ["samples"] = a.SubsetOf is null ? null : a.SubsetSamples });
        }

        JsonObject m = new()
        {
            ["format"] = new JsonObject { ["ampletx"] = AmpleTx.FormatVersion, ["amplet"] = ProjectLayout.CurrentFormatVersion, ["spec"] = s.Spec.Version },
            ["application"] = new JsonObject { ["name"] = "AMPLE", ["version"] = version, ["executable"] = ExecutableInfo() },
            ["created"] = s.Clock.UtcNow.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["mode"] = p.Request.Mode,
            ["project"] = new JsonObject { ["id"] = pm.Id.ToString("D"), ["name"] = pm.Name, ["song"] = p.Request.Path, ["savedSongSha256"] = Sha(p.Doc.Saved), ["packageSongSha256"] = Sha(p.SongText), ["stateSha256"] = StateHash(p) },
            ["settings"] = settings,
            ["settingsFingerprint"] = settingsFingerprint,
            ["dependencies"] = new JsonObject
            {
                ["blocks"] = blocks,
                ["renderers"] = new JsonArray([.. renderers.Values.Select(x => (JsonNode)x)]),
                ["toolprints"] = new JsonArray([.. toolprints.Select(x => JsonNode.Parse(x)!)]),
                ["plugins"] = plugins,
                ["trackerPlugins"] = TxTrackers.Manifest(p.TrackerPlugins.Where(t => p.Derived is null || p.Derived.Live.Contains(t.Block))),
                ["blockPlugins"] = TxPlugins.Manifest(p.PluginBlocks),
                ["models"] = models,
                ["assets"] = new JsonArray([.. p.Assets.Select(a => (JsonNode)new JsonObject { ["path"] = a.EntryPath, ["sha256"] = a.Sha256, ["size"] = a.Size })]),
            },
            ["master"] = master?.DeepClone(),
            ["warnings"] = new JsonArray([.. p.Warnings.Select(x => (JsonNode)x)]),
        };
        if (p.Request.Mode == "derived" && p.Derived is { } plan2)
        {
            m["derived"] = new JsonObject
            {
                ["note"] = "A Derived package starts at its audio inputs: what was baked into them is not in this package and is not rebuilt by an import.",
                ["originalSongSha256"] = Sha(p.Doc.Saved),
                ["marks"] = new JsonObject { ["bake"] = new JsonArray([.. p.Marks.Bake.Select(x => (JsonNode)x)]), ["asIs"] = new JsonArray([.. p.Marks.AsIs.Select(x => (JsonNode)x)]) },
                ["inputs"] = new JsonArray([.. p.DerivedAssets.Select(a => (JsonNode)new JsonObject { ["inputBlock"] = a.InputName, ["file"] = a.File, ["sha256"] = a.Sha256, ["renderedFrom"] = a.Cut.Key, ["boundary"] = a.Cut.Explicit ? "explicit" : a.Cut.RawSource ? "source" : "automatic", ["bakedBlocks"] = new JsonArray([.. a.Baked.Select(x => (JsonNode)x)]), ["identity"] = a.Identity })]),
                ["keptSources"] = new JsonArray([.. plan2.KeptSources.Select(x => (JsonNode)x)]),
                ["editableBlocks"] = new JsonArray([.. plan2.Live.Select(x => (JsonNode)x)]),
                ["bakedFrom"] = new JsonArray([.. p.Graph.All.Where(b => !plan2.Live.Contains(b.Name)
                    && p.DerivedAssets.Any(a => a.Baked.Contains(b.Name))).OrderBy(b => b.Name, StringComparer.Ordinal)
                    .Select(b => (JsonNode)new JsonObject { ["name"] = b.Name, ["type"] = b.Type, ["class"] = b.Class, ["version"] = b.Version })]),
                ["droppedBlocks"] = new JsonArray([.. p.Graph.All.Where(b => !plan2.Live.Contains(b.Name)).Select(b => (JsonNode)b.Name)]),
            };
        }

        return m;
    }
}
