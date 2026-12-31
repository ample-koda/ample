using System.Buffers.Binary;
using System.CommandLine;
using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Cli;

/// <summary>The <c>ample build</c>, <c>bake</c> and <c>play</c> commands.</summary>
internal static class BuildCommands
{
    /// <summary>The settings of a plugin from the project's .ample/plugin-settings.json (the same file the web UI writes); {} when there are none.</summary>
    private static string ProjectPluginSettings(string projectRoot, string pluginId)
    {
        string file = Path.Combine(projectRoot, ".ample", "plugin-settings.json");
        try
        {
            if (File.Exists(file))
            {
                using System.Text.Json.JsonDocument d = StrictJson.ParseDocument(File.ReadAllText(file));
                if (d.RootElement.TryGetProperty(pluginId, out System.Text.Json.JsonElement v))
                {
                    return v.GetRawText();
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // A damaged file means no settings.
        }

        return "{}";
    }

    private static readonly PhysicalFileSystem Fs = new();
    private static readonly SystemClock Clock = new();

    internal static IReadOnlyList<Command> Create(TextWriter output)
    {
        Argument<string> file = new("song") { Description = "The .amplet song file." };
        BuildInputs inputs = new();
        Option<string?> project = inputs.Project;
        Option<string?> root = new("--root")
        {
            Description = "The folder with the song's files; a project in it is read, never written (takes and ample.lock go to a temp folder "
            + "or --cache). An AMPLE folder here still works for one release: use --spec."
        };
        Option<string?> only = new("--block") { Description = "Build only this block and what it needs." };
        Option<string?> preview = new("--preview") { Description = "Preview: low quality, optionally a range, for example 5:4 (four bars from bar 5), or just 'all'." };
        Option<string?> outFile = new("--out") { Description = "Write the master here: a WAV file, or mp3 / flac when the name ends so (needs ffmpeg on the PATH; default: out/<song>.wav in the project). With --block: write that block's sound here." };
        Option<bool> throughInstance = new("--through-instance") { Description = "Use the running project's server when one is active, avoiding a second writer." };
        Option<bool> requireInstance = new("--require-instance") { Description = "With --through-instance, fail instead of building directly when no instance is running." };
        Option<string?> instanceProjectId = new("--instance-project-id") { Description = "Require this project ID for the running instance." };

        Option<bool> stats = new("--stats") { Description = "After the build: the takes by who needs them, and the memory the process used." };
        Option<string?> statsJson = new("--stats-json") { Description = "Like --stats, written as JSON to this file." };
        Command build = new("build", "Renders the song; blocks whose plan is unchanged come from the cache.") {
            file, root, only, preview, outFile, throughInstance, requireInstance, instanceProjectId, stats, statsJson,
        };
        foreach (Option o in inputs.All) build.Options.Add(o);
        build.SetAction(async (p, t) => await Run(output, ContextRequest.From(p, inputs, p.GetValue(file)!, p.GetValue(outFile) is not null),
            p.GetValue(only), p.GetValue(preview), p.GetValue(outFile), false, p.GetValue(throughInstance), p.GetValue(requireInstance),
            p.GetValue(instanceProjectId), t, p.GetValue(stats), p.GetValue(statsJson)));

        Command play = new("play", "Builds a preview and writes the WAV (no player is started).") { file, root, outFile };
        foreach (Option o in inputs.All) play.Options.Add(o);
        play.SetAction(async (p, t) => await Run(output,
            ContextRequest.From(p, inputs, p.GetValue(file)!, p.GetValue(outFile) is not null), null, "all", p.GetValue(outFile), false, false, false, null, t));

        Argument<string> block = new("block") { Description = "The block to bake." };
        Command bake = new("bake", "Renders a block at full quality and marks it baked in the song source.") { file, block, root, project };
        bake.SetAction(async (p, t) => await Run(output,
            ContextRequest.From(p, new BuildInputs(), p.GetValue(file)!, false) with { Project = p.GetValue(project), Keep = true },   // a baked take stays
            p.GetValue(block), null, null, true, false, false, null, t));

        return [build, play, bake];
    }

    /// <summary>
    /// Refuses a build that does not fit on the drive of its store (AMP5497) before it writes, instead of failing halfway with a disk I/O error
    /// (plan/takebank step 2): the blocks that will render (a plan-only pass) times the song length, the estimate of the Studio (BuildStats).
    /// AMPLE_SPACE_CHECK=off skips it.
    /// </summary>
    private static async Task CheckSpaceAsync(Takebank bank, SpecData spec, Guid projectId, string projectRoot, string stateRoot, AmpleDocument doc,
        BuildOptions options, FileStream? claim, CancellationToken token)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("AMPLE_SPACE_CHECK"), "off", StringComparison.OrdinalIgnoreCase)) return;
        BuildEngine planner = new(bank, spec, projectId, projectRoot);
        BuildReport plan = await planner.BuildAsync(doc, options with { PlanOnly = true }, token);
        Dictionary<string, string> types = [];
        foreach (BlockNode b in doc.Blocks) types[b.Name] = b.Type;
        List<string> rendering = [.. plan.Blocks.Where(b => Ample.Audio.Engine.BuildStats.WillRender(b.Status)).Select(b => types.GetValueOrDefault(b.Block, "mixer"))];
        long need = Ample.Audio.Engine.BuildStats.Load(stateRoot).Estimate(rendering, planner.SongSeconds(doc), doc.Project?.FloatTakes == true).Bytes;
        TempStores.CheckSpace(Path.GetTempPath(), stateRoot, need, claim, FreeBytes);
    }

    /// <summary>The renderers of the plugins for a build of the command line; none, with a note, when they do not start.</summary>
    internal static async Task<IReadOnlyList<IBlockRenderer>> RenderersAsync(TextWriter output, Ample.Plugins.PluginHost host,
        IReadOnlyList<Ample.Plugins.DiscoveredPlugin> plugins, ProjectManifest manifest, string projectRoot, string stateRoot, CancellationToken token)
    {
        try
        {
            string jobsFolder = Path.Combine(stateRoot, ".ample", "tmp", "jobs");
            IReadOnlyList<IBlockRenderer> local = await Ample.Plugins.PluginRenderer.CreateAsync(
                host, plugins.Where(p => p.Manifest.Id is not ("flaky" or "echo" or "analysis-fake")), jobsFolder,
                projectRoot: projectRoot, settingsFor: id => ProjectPluginSettings(projectRoot, id), cancellationToken: token);
            return Ample.Plugins.FaerRouting.Apply(local, manifest.Settings.Faer, jobsFolder);
        }
        catch (AmpleException ex)
        {
            output.WriteLine($"Note: the plugins could not be started ({ex.DiagnosticCode}: {ex.Message}); blocks that need one are skipped.");
            return [];
        }
    }

    private static long FreeBytes(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return long.MaxValue;   // an unknown drive is not a reason to refuse
        }
    }

    /// <summary>Builds a song in this process (a low-quality preview of everything), for the debug adapter, which sets its hook around the call.</summary>
    internal static Task<int> RunDirectAsync(TextWriter output, string songPath, string projectFolder, string outFile, CancellationToken token) =>
        Run(output, new ContextRequest(songPath, projectFolder, null, false, [], [], null, null, null, true) { Keep = true }, null, "all", outFile, false, false, false, null, token);

    /// <summary>Builds a song that a command made in a folder of its own and writes its master; nothing stays behind but that file.</summary>
    internal static Task<int> RenderAsync(TextWriter output, string songPath, string folder, string outFile, CancellationToken token) =>
        Run(output, new ContextRequest(songPath, null, folder, true, [], [], null, null, null, true), null, null, outFile, false, false, false, null, token);

    private static async Task<int> Run(TextWriter output, ContextRequest request,
        string? only, string? preview, string? outFile, bool bakeFlag, bool throughInstance, bool requireInstance,
        string? instanceProjectId, CancellationToken token, bool stats = false, string? statsJson = null)
    {
        try
        {
            // the temp stores of builds that were stopped (killed) stay behind: take them away before this build adds one
            (int swept, long sweptBytes) = TempStores.Sweep(Path.GetTempPath(), DateTime.UtcNow, TempStores.StaleAfter);
            if (swept > 0)
            {
                string gb = (sweptBytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture);
                output.WriteLine($"Removed {swept.ToString(CultureInfo.InvariantCulture)} temp folder(s) of stopped builds ({gb} GB).");
            }

            using BuildContext context = await BuildContext.OpenAsync(request, token);
            string song = context.Song;
            string projectRoot = context.ReadRoot;
            string stateRoot = context.StateRoot;
            string? rootFolder = null;
            if (context.Isolated) output.WriteLine($"Files are read from {context.SourceFolder}; nothing is written there.");

            if (throughInstance && only is null && preview is null && !bakeFlag && await BuildThroughInstanceAsync(output, song,
                projectRoot, outFile, requireInstance, instanceProjectId, token)) return 0;

            SpecData spec = SpecRoot.Find().LoadSpecData();
            using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(projectRoot, Clock);
            AmpleDocument doc = modules.ParseExpanded(await File.ReadAllTextAsync(song, token), spec);
            foreach (Diagnostic d in doc.Diagnostics.Where(d => d.Severity is Severity.Error or Severity.Warning))
            {
                output.WriteLine($"{song}({d.Line},{d.Col}): {(d.Severity == Severity.Error ? "error" : "warning")} {d.Code}: {d.Message}");
            }

            // AMP1153: a 16-bit block after a float block in a float song (info, never stops the build)
            foreach (Diagnostic d in FloatLint.Check(doc, spec))
            {
                output.WriteLine($"{song}({d.Line},{d.Col}): info {d.Code}: {d.Message}");
            }

            if (doc.Diagnostics.Any(d => d.Severity == Severity.Error))
            {
                output.WriteLine("The song has errors; fix them first (ample check).");
                return 1;
            }

            // the first time a song is built with a component, that component is pinned in ample.lock (a later change of its code is AMP2203)
            if (modules.LockWithNewComponents(modules.Expand(await File.ReadAllTextAsync(song, token), spec)) is { } pinned)
            {
                Ample.Audio.IO.ProjectText.Write(Path.Combine(projectRoot, Ample.Engine.Library.LockFile.FileName), pinned);
            }

            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, stateRoot, readOnly: false, token);
            Takebank bank = Takebank.Open(Fs, Clock, stateRoot);
            if (StorageFolders.HasPending(stateRoot))
            {
                output.WriteLine("This project names folders outside it for its takes. They are not used until you accept them here (ample storage folders); the takes stay in the project.");
            }

            // a build in a project without --keep: the project names the plans and gives its settings and takes, read only
            ProjectManifest manifest = context.TakesFrom is { } from
                ? await ProjectFile.LoadAsync(Path.Combine(from, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), token)
                : open.Manifest;
            Takebank? projectTakes = context.TakesFrom is { } takesFrom && File.Exists(Path.Combine(takesFrom, ProjectLayout.AmpleFolder, "history.db"))
                ? Takebank.OpenReadOnly(Fs, Clock, takesFrom)
                : null;
            BarRange? range = null;
            string intent = preview is null ? "bake" : "preview";
            if (preview is not null && preview != "all")
            {
                string[] parts = preview.Split(':');
                range = new BarRange(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
            }

            using Ample.Plugins.PluginHost host = new(Ample.Plugins.VaultSecretProvider.FromEnvironment(Ample.Storage.Library.Library.DefaultHome()));
            (IReadOnlyList<Ample.Plugins.DiscoveredPlugin> plugins, _) = PluginCommands.Find(rootFolder, null);
            IReadOnlyList<IBlockRenderer> renderers = await RenderersAsync(output, host, plugins, manifest, projectRoot, stateRoot, token);

            // the song folder lets AMP5350 say when a file is next to the song in a folder that is not the project
            // a temp store is deleted after the build: its takes are written plain, never packed and not flushed to the device (owner, 2026-12-19)
            TakeStore store = context.ThrowAway ? TakeStore.ThrowAway : TakeStore.AsConfigured;
            BuildOptions options = new(intent, range, only, ExtraRenderers: renderers) { SongFolder = Path.GetDirectoryName(song), Store = store };
            await CheckSpaceAsync(bank, spec, manifest.Id, projectRoot, stateRoot, doc, options, context.StoreClaim, token);
            BuildEngine engine = new(bank, spec, manifest.Id, projectRoot, null, projectTakes) { ShowProjectPaths = true };
            BuildReport report = await engine.BuildAsync(doc, options, token);
            context.VerifyUntouched();
            if (stats || statsJson is not null) BuildStats.Write(output, bank, doc, report, projectRoot, statsJson);
            foreach (BlockResult r in report.Blocks)
            {
                output.WriteLine($"{r.Status,-9} {r.Block}{(r.Message is null ? string.Empty : "  " + r.Message)}");
            }

            output.WriteLine(BuildTimings.Summarize(report).Describe());
            if (report.MemoryNote is { } memoryNote) output.WriteLine(memoryNote);
            output.WriteLine($"build: {report.Hits.ToString(CultureInfo.InvariantCulture)} from cache, {report.Misses.ToString(CultureInfo.InvariantCulture)} rendered, {report.Blocks.Count(b => b.Status == "skipped").ToString(CultureInfo.InvariantCulture)} skipped");
            if (report.Blocks.Any(b => b.Status is "failed" or "cancelled"))
            {
                return 1;
            }

            if (report.MasterTakeId is not null && only is null)
            {
                TakeRecord take = bank.GetTake(report.MasterTakeId);
                await using Stream data = bank.OpenData(take.Data[0].DataId);
                using MemoryStream ms = new();
                await data.CopyToAsync(ms, token);
                // both channels of a stereo master: a mono mixdown read 3 dB and more too low and could hide the peak of one side
                byte[] master = ms.ToArray();
                bool stereo = WavChannels(master) == 2;
                bool floatMaster = FloatTake.Is(master);
                short[][] channels = [];
                int rate = 0;
                if (!floatMaster) (channels, rate) = MasterChannels(master, stereo);
                float[][] floatChannels = [];
                if (floatMaster)
                {
                    // a float master (ample 3): the statistics are read from the floats, without a step to 16 bits
                    (float[] fl, float[] fr, bool floatStereo, rate) = FloatTake.Decode(master);
                    floatChannels = floatStereo ? [fl, fr] : [fl];
                }

                int frames = floatMaster ? floatChannels[0].Length : channels[0].Length;
                short[] all = floatMaster ? [] : [.. channels.SelectMany(c => c)];
                if (outFile is null && context.Isolated) throw new AmpleException("AMP5210", "This build keeps the folder of the files untouched: give --out for the master.");
                string target = outFile ?? Path.Combine(projectRoot, "out", Path.GetFileNameWithoutExtension(song) + ".wav");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
                AudioFile.WriteAs(master, target, token);
                string length = frames.ToString(CultureInfo.InvariantCulture), hertz = rate.ToString(CultureInfo.InvariantCulture);
                float[] floatAll = [.. floatChannels.SelectMany(c => c)];
                string peak = AudioMeter.Format(floatMaster ? AudioMeter.PeakDbfs(floatAll) : AudioMeter.PeakDbfs(all));
                double truePeakDb = floatMaster ? Loudness.TruePeakDb(floatChannels) : Loudness.TruePeakDb(channels);
                string truePeak = double.IsFinite(truePeakDb) ? truePeakDb.ToString("0.0", CultureInfo.InvariantCulture) + " dBTP" : "silent";
                string rms = AudioMeter.Format(floatMaster ? AudioMeter.RmsDbfs(floatAll) : AudioMeter.RmsDbfs(all));
                // legacy maths: the printed analysis of the CLI, never a sample
                double? lufs = !floatMaster
                    ? Loudness.IntegratedLufs(channels, rate, SampleMath.Legacy)
                    : frames < rate * 400 / 1000
                        ? null
                        : Loudness.IntegratedLufsOfWeighted([.. floatChannels.Select(c => Loudness.KWeight([.. c.Select(v => (double)v)], rate, SampleMath.Legacy))], rate, SampleMath.Legacy);
                string loudness = lufs is { } l ? l.ToString("0.0", CultureInfo.InvariantCulture) + " LUFS" : "n/a";
                output.WriteLine($"master: {length} samples at {hertz} Hz, peak {peak}, true peak {truePeak}, rms {rms}, loudness {loudness}; written to {target}");
                if (doc.Blocks.LastOrDefault(b => b.Type == "master" && !b.Skipped) is { } ceilingOf && MasterTruePeak.Warning(ceilingOf, truePeakDb) is { } overCeiling)
                {
                    output.WriteLine($"warning: {ceilingOf.Name}: {overCeiling}");
                }
            }

            if (only is not null && outFile is not null && !bakeFlag && report.Blocks.FirstOrDefault(b => b.Block == only)?.TakeId is { } blockTake)
            {
                TakeRecord blockRecord = bank.GetTake(blockTake);
                TakeDataRef picked = blockRecord.Data.FirstOrDefault(d => d.Role is "audio" or "out" or "mixed" or "mix") ?? blockRecord.Data[0];
                await using Stream blockData = bank.OpenData(picked.DataId);
                using MemoryStream blockBytes = new();
                await blockData.CopyToAsync(blockBytes, token);
                string blockTarget = Path.GetFullPath(outFile);
                AudioFile.WriteAs(blockBytes.ToArray(), blockTarget, token);
                output.WriteLine($"block {only}: {blockBytes.Length.ToString(CultureInfo.InvariantCulture)} bytes written to {blockTarget}");
            }

            if (bakeFlag && only is not null)
            {
                if (context.Isolated) throw new AmpleException("AMP5492", "bake changes the song source: use --project, not --root.");
                EditResult edit = Edits.AddFlag(doc, only, "bake");
                if (!edit.Ok)
                {
                    output.WriteLine($"AMP5252: {edit.Error}");
                    return 1;
                }

                using Journal journal = await Journal.OpenAsync(Fs, Clock, projectRoot, open.Manifest.Id.ToString("D"), cancellationToken: token);
                string relative = Path.GetRelativePath(projectRoot, song).Replace('\\', '/');
                // a baked import-amplet block gets its recipe (plan 4.7)
                string bakedText = ImportAmpletRecipes.Stamp(Edits.Apply(doc.Text, edit.Edits), projectRoot, spec);
                await new CommandBus(journal, new CommandContext(Fs, projectRoot, Clock), "cli").ExecuteAsync(new WriteFileCommand(relative, bakedText), token);
                output.WriteLine($"Baked '{only}': the song source now says bake.");
            }

            await context.SaveAsync(token);
            return 0;
        }
        catch (AmpleException ex)
        {
            output.WriteLine($"error {ex.DiagnosticCode}: {ex.Message}");
            return 1;
        }
    }

    private static async Task<bool> BuildThroughInstanceAsync(TextWriter output, string song, string projectRoot, string? outFile,
        bool requireInstance, string? expectedProjectId, CancellationToken token)
    {
        string manifestPath = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        ProjectManifest manifest = await ProjectFile.LoadAsync(manifestPath, token);
        InstanceRegistry registry = InstanceRegistry.ForCurrentUser(Clock);
        string projectId = manifest.Id.ToString("D");
        if (expectedProjectId is { Length: > 0 } && !string.Equals(expectedProjectId, projectId,
            StringComparison.OrdinalIgnoreCase)) throw new AmpleException("AMP5204",
            "The selected instance belongs to a different AMPLE project.");
        if (await registry.FindAsync(projectId, token) is null)
        {
            if (requireInstance) throw new AmpleException("AMP5204", "The selected AMPLE project instance is not running; no standalone build was started.");
            return false;
        }
        string? launchUrl = registry.ReadLaunchUrl(projectId);
        if (string.IsNullOrWhiteSpace(launchUrl)) throw new AmpleException("AMP5204", "The project instance is running, but its private launch URL is unavailable.");
        string relativeSong = Path.GetRelativePath(projectRoot, song);
        if (Path.IsPathRooted(relativeSong) || relativeSong == ".." || relativeSong.StartsWith(".." + Path.DirectorySeparatorChar,
            StringComparison.Ordinal)) throw new AmpleException("AMP5285",
            "The song must be inside the AMPLE project to build through its running instance.");
        Uri launch = new(launchUrl);
        string fragment = launch.Fragment.TrimStart('#');
        string? instanceToken = fragment.StartsWith("token=", StringComparison.Ordinal) ? Uri.UnescapeDataString(fragment.AsSpan(6)) : null;
        if (string.IsNullOrWhiteSpace(instanceToken)) throw new AmpleException("AMP5204", "The running project instance returned an invalid launch URL.");
        UriBuilder server = new(launch) { Fragment = string.Empty, Query = string.Empty };
        using HttpClient client = new();
        client.DefaultRequestHeaders.Add("X-Ample-Token", instanceToken);
        try
        {
            string json = System.Text.Json.JsonSerializer.Serialize(new { path = relativeSong.Replace('\\', '/'), intent = "bake" });
            using HttpResponseMessage built = await client.PostAsync(new Uri(server.Uri, "/api/build"), new StringContent(json, Encoding.UTF8, "application/json"), token);
            if (!built.IsSuccessStatusCode) throw await ServerBuildErrorAsync(built, token);
            using System.Text.Json.JsonDocument result = System.Text.Json.JsonDocument.Parse(await built.Content.ReadAsStringAsync(token));
            string? takeId = result.RootElement.TryGetProperty("masterTakeId", out System.Text.Json.JsonElement id) ? id.GetString() : null;
            if (string.IsNullOrWhiteSpace(takeId)) throw new AmpleException("AMP5287", "The running AMPLE server did not produce a master take.");
            using HttpResponseMessage audio = await client.GetAsync(new Uri(server.Uri, $"/api/takes/{Uri.EscapeDataString(takeId)}/download?format=wav"), token);
            if (!audio.IsSuccessStatusCode) throw await ServerBuildErrorAsync(audio, token);
            string target = outFile ?? Path.Combine(projectRoot, "out", Path.GetFileNameWithoutExtension(song) + ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
            await using FileStream outputFile = File.Create(target);
            await audio.Content.CopyToAsync(outputFile, token);
            output.WriteLine($"Built through the running AMPLE instance; written to {target}");
            return true;
        }
        catch (HttpRequestException ex)
        {
            throw new AmpleException("AMP5204", $"The running AMPLE instance disconnected during the build: {ex.Message}");
        }
    }

    private static async Task<AmpleException> ServerBuildErrorAsync(HttpResponseMessage response, CancellationToken token)
    {
        string message = $"The running AMPLE server returned HTTP {(int)response.StatusCode}.";
        try
        {
            using System.Text.Json.JsonDocument problem = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            if (problem.RootElement.TryGetProperty("code", out System.Text.Json.JsonElement code)
                && code.GetString() is { Length: > 0 } errorCode && problem.RootElement.TryGetProperty("detail",
                out System.Text.Json.JsonElement detail) && detail.GetString() is { Length: > 0 } errorDetail)
                return new AmpleException(AmpleException.RuntimeCodeOr(errorCode, "AMP5733"), AmpleException.IsRuntimeCode(errorCode) ? errorDetail : $"{errorCode}: {errorDetail}");
        }
        catch (System.Text.Json.JsonException) { }
        return new AmpleException("AMP5287", message);
    }

    // the channel count of a WAV, read from its fmt chunk (0 when there is none)
    private static int WavChannels(byte[] wav)
    {
        for (int at = 12; at + 8 <= wav.Length;)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(at + 4));
            if (wav.AsSpan(at, 4).SequenceEqual("fmt "u8) && at + 10 <= wav.Length - 2) return BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(at + 10));
            if (size < 0 || size > wav.Length - at - 8) return 0;
            at += 8 + size + (size & 1);
        }

        return 0;
    }

    private static (short[][] Channels, int Rate) MasterChannels(byte[] wav, bool stereo)
    {
        if (stereo)
        {
            (StereoBuffer both, int stereoRate) = StereoWav.Decode(wav);
            return ([both.Left, both.Right], stereoRate);
        }

        (short[] mono, int rate) = Wav.Decode(wav);
        return ([mono], rate);
    }
}
