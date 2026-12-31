using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.BlackBox;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The build routes (#2544, step 5): build, estimate, status, the sound check and its fix. Routes.Declare keeps their registrations (the catalogue
/// and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class BuildApi
{
    /// <summary>Builds the song. (POST /api/build)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Build(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        string? buildId = Opt(b, "buildId");   // the page names its build, so it can ignore the events of a build it stopped
        DocSession d = await OpenFreshAsync(s, events!, Str(b, "path"), c.RequestAborted);
        string builtText = d.Text;   // the text this build is of: the song can change while it runs
        AmpleDocument parsed = s.ParseExpanded(d);
        IReadOnlyList<SkippedBlock> skippedBlocks = [];
        if (parsed.Diagnostics.Any(x => x.Severity == Severity.Error))
        {
            // a block with an error does not stop the build: it is left out, and the answer says so loudly (plan/editor-tabs.md, decision 8). An error that belongs to no block still stops it.
            using Ample.Engine.Modules.ModuleService modules = s.Modules();
            string? cleaned = BrokenBlocks.Skip(d.Text, s.Spec, text => modules.WrittenOptions(text, s.Spec), out skippedBlocks);
            if (cleaned is null || skippedBlocks.Count == 0) throw new AmpleException("AMP5287", "The song has errors; fix them first." + UnsavedNote(s));
            parsed = s.Modules().ParseExpanded(cleaned, s.Spec);
            if (parsed.Diagnostics.Any(x => x.Severity == Severity.Error)) throw new AmpleException("AMP5287", "The song has errors; fix them first." + UnsavedNote(s));
        }

        // a draft: one parameter of the parsed copy is replaced, so the song and its working copy stay as they are
        bool draft = b.TryGetProperty("override", out JsonElement draftOverride) && draftOverride.ValueKind == JsonValueKind.Object;
        // a Live Preview build of the code editor (plan/live-preview 6.2, 6.3): the same build and takes, but the song clock, the preview-build flag, the
        // build statistics and ample.lock stay as the last normal build left them, and its events say listen so other pages do not take them for their build state
        bool listen = b.TryGetProperty("listen", out JsonElement listenFlag) && listenFlag.ValueKind == JsonValueKind.True;
        if (listen && (draft || (b.TryGetProperty("forceRender", out JsonElement listenForce) && listenForce.ValueKind == JsonValueKind.True)))
        {
            throw new AmpleException("AMP5607", "A Live Preview build cannot be a draft or a forced render.");
        }

        // the first time a song is built with a component, that component is pinned in ample.lock (a later change of its code is AMP2203); written through the
        // command bus. A Live Preview build writes nothing: it says which components a normal build would pin (the lock never chooses code, plan 6.3)
        string[]? unpinned = listen ? [] : null;
        if (s.Modules() is { } pinning)
        {
            ExpandedSong expandedForPins = pinning.Expand(d.Text, s.Spec);
            if (listen)
            {
                unpinned = [.. pinning.MissingComponentPins(expandedForPins).Select(p => p.Id)];
            }
            else if (pinning.LockWithNewComponents(expandedForPins) is { } pinned)
            {
                await s.Bus.ExecuteAsync(new WriteFileCommand(Ample.Engine.Library.LockFile.FileName, pinned), c.RequestAborted);
            }
        }

        if (draft)
        {
            ApplyDraftParameter(parsed, Str(draftOverride, "block"), Str(draftOverride, "name"), Str(draftOverride, "value"));
        }

        IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(c.RequestAborted);
        ControlService control = s.NewControl(parsed, renderers);
        BarRange? range = b.TryGetProperty("range", out JsonElement r) && r.ValueKind == JsonValueKind.Object
            ? new BarRange(r.GetProperty("firstBar").GetInt32(), r.GetProperty("bars").GetInt32())
            : null;
        bool forceRender = b.TryGetProperty("forceRender", out JsonElement force) && force.ValueKind == JsonValueKind.True;
        if (forceRender
            && (string.IsNullOrWhiteSpace(Opt(b, "only"))
                || range is not null
                || parsed.Blocks.FirstOrDefault(block => block.Name == Opt(b, "only"))?.Type is not ("ace-music" or "ai-voice")))
        {
            throw new AmpleException("AMP5605", "Force render requires one complete ACE song or voice block.");
        }
        // the estimate that the page just asked for (GET /api/build/estimate) is used again for the same text; a draft or a forced render works it out afresh
        string estimateKey = $"{Str(b, "path")}|{d.Version}|{Opt(b, "intent") ?? "bake"}|{range?.FirstBar}-{range?.Bars}|{Opt(b, "only")}";
        Task<BuildEstimateReport> WorkOutEstimate() => StorageApi.EstimateAsync(s, parsed, renderers, control, Opt(b, "intent") ?? "bake", range, Opt(b, "only"), c.RequestAborted);
        BuildEstimateReport estimate = draft || forceRender ? await WorkOutEstimate() : await StorageApi.EstimateRememberedAsync(s, estimateKey, WorkOutEstimate);
        if (!estimate.Fits)
        {
            throw new AmpleException(
                "AMP5604",
                $"This build needs about {StorageApi.Size(estimate.Estimate.Bytes)} and the drive of the takebank has {StorageApi.Size(estimate.FreeBytes)} free. "
                + $"Free space (Projects, Storage can give back about {StorageApi.Size(estimate.ReclaimableBytes)}), move the takebank, or build a smaller part.");
        }

        if (!draft)
        {
            BuildEstimate est = estimate.Estimate;
            object announced = listen
                ? new { est.Blocks, est.Bytes, est.Seconds, est.Basis, est.Builds, estimate.FreeBytes, buildId, listen }
                : new { est.Blocks, est.Bytes, est.Seconds, est.Basis, est.Builds, estimate.FreeBytes, buildId };
            events!.Publish("build.estimate", announced);
        }

        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        // the events of a Live Preview build say listen; the events of a normal build keep their shape
        void Progress(string block, string status)
        {
            if (draft) return;
            events!.Publish("build.progress", listen ? new { block, status, buildId, listen } : new { block, status, buildId });
        }

        void BlockDetail(BlockProgress detail)
        {
            var steps = detail.Steps.Select(x => new { name = x.Name, fraction = x.Fraction });
            object shown = listen
                ? new { buildId, block = detail.Block, state = detail.State, fraction = detail.Fraction, steps, listen }
                : new { buildId, block = detail.Block, state = detail.State, fraction = detail.Fraction, steps };
            events!.Publish("build.block", shown);
        }

        BlockOverride? forced = forceRender ? new BlockOverride(Opt(b, "only")!, null, null, true, null) : null;
        BuildOptions buildOptions = new(Opt(b, "intent") ?? "bake", range, Opt(b, "only"), 0, renderers, Progress, control, forced, BlockDetail)
        {
            ModuleSources = s.ModuleSources(),
            PreRollBars = range is not null && b.TryGetProperty("preRoll", out JsonElement roll) && roll.TryGetInt32(out int bars) ? Math.Clamp(bars, 0, 64) : 0,
        };
        BuildReport report = await s.Engine.BuildAsync(parsed, buildOptions, c.RequestAborted);
        StorageApi.ForgetEstimate(s);   // the takes changed: the next estimate looks again
        if (!draft && !listen)
        {
            StorageApi.RecordBuild(s, parsed, report, clock.Elapsed.TotalSeconds);
            s.LastBuildAt[Str(b, "path")] = parsed.ParsedAt;
            if (range is null && string.IsNullOrWhiteSpace(buildOptions.Only) && report.MasterTakeId is { } master) s.MasterTakes[d.Path] = (master, MasterAnalysisApi.HashOf(builtText));
            s.PreviewBuilds[Str(b, "path")] = skippedBlocks.Count > 0 || s.Texts.Dirty().Count > 0;
            events!.Publish("build.done", new { report.Hits, report.Misses, report.MasterTakeId, buildId, elapsed = report.ElapsedSeconds });
        }
        else if (listen)
        {
            events!.Publish("build.done", new { report.Hits, report.Misses, report.MasterTakeId, buildId, elapsed = report.ElapsedSeconds, listen });   // nothing of the normal song state changes
        }

        object[] skippedReport =
        [
            .. skippedBlocks.Select(x => (object)new
            {
                block = x.Block,
                status = "skipped",
                message = $"has an error and was left out of this build: {x.Code} {x.Message} (line {x.Line})",
            }),
        ];
        return Ok(new
        {
            report.Hits,
            report.Misses,
            report.MasterTakeId,
            elapsed = report.ElapsedSeconds,
            timings = BuildTimings.Summarize(report).Describe(),
            blocks = report.Blocks.Cast<object>().Concat(skippedReport).ToArray(),
            builtWithErrors = skippedBlocks.Count > 0,
            unsavedInputs = s.Texts.DirtyWithHashes().Select(x => new { path = x.Path, x.Sha256 }),
            previewTake = skippedBlocks.Count > 0 || s.Texts.Dirty().Count > 0,
            skippedBlocks = skippedBlocks.Select(x => new { x.Block, x.Code, x.Message, x.Line }),
            unpinnedComponents = unpinned,   // only a Live Preview build: what a normal build would pin (null otherwise)
            clockAt = parsed.ParsedAt.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
        });
    }

    /// <summary>How long a build of the song will take. (GET /api/build/estimate)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Estimate(ProjectSession s, HttpContext c)
    {
        DocSession d = await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted);
        AmpleDocument parsed = s.ParseExpanded(d);
        if (parsed.Diagnostics.Any(x => x.Severity == Severity.Error))
        {
            return Ok(new { ok = false, message = "The song has errors; fix them first." });
        }

        IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(c.RequestAborted);
        ControlService control = s.NewControl(parsed, renderers);
        string askedIntent = c.Request.Query["intent"].ToString() is { Length: > 0 } i ? i : "bake";
        string asked = $"{c.Request.Query["path"]}|{d.Version}|{askedIntent}|-|";   // the key of a whole-song build: the build that follows finds this estimate
        BuildEstimateReport e = await StorageApi.EstimateRememberedAsync(s, asked, () => StorageApi.EstimateAsync(s, parsed, renderers, control, askedIntent, null, null, c.RequestAborted));
        return Ok(new
        {
            ok = true,
            blocks = e.Estimate.Blocks,
            bytes = e.Estimate.Bytes,
            seconds = e.Estimate.Seconds,
            basis = e.Estimate.Basis,
            builds = e.Estimate.Builds,
            freeBytes = e.FreeBytes,
            reclaimableBytes = e.ReclaimableBytes,
            fits = e.Fits,
            text = e.Text,
        });
    }

    /// <summary>The state of the build. (GET /api/build/status)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Status(ProjectSession s, HttpContext c)
    {
        DocSession d = await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted);
        AmpleDocument parsed = s.ParseExpanded(d);
        if (parsed.Diagnostics.Any(x => x.Severity == Severity.Error))
        {
            return Ok(new { ok = false, message = "The song has errors; fix them first.", blocks = Array.Empty<object>() });
        }

        IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(c.RequestAborted);
        ControlService control = s.NewControl(parsed, renderers);
        string intent = c.Request.Query["intent"].ToString() is { Length: > 0 } asked ? asked : "bake";
        BuildReport report = await s.Engine.BuildAsync(parsed, new BuildOptions(intent, null, null, 0, renderers, null, control, null, null) { PlanOnly = true }, c.RequestAborted);
        return Ok(new { ok = true, report.MasterTakeId, blocks = report.Blocks.Select(r => new { r.Block, r.Status, r.TakeId, r.Message }) });
    }

    /// <summary>The findings of the sound check. (GET /api/sound-check)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SoundCheck(ProjectSession s, HttpContext c)
    {
        DocSession d = await s.DocAsync(c.Request.Query["path"].ToString(), c.RequestAborted);
        AmpleDocument parsed = s.ParseExpanded(d);
        if (parsed.Diagnostics.Any(x => x.Severity == Severity.Error))
        {
            return Ok(new { ok = false, message = "The song has errors; fix them first.", findings = Array.Empty<object>(), master = (object?)null });
        }

        IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(c.RequestAborted);
        ControlService control = s.NewControl(parsed, renderers);
        BuildReport report = await s.Engine.BuildAsync(parsed, new BuildOptions("bake", null, null, 0, renderers, null, control, null, null) { PlanOnly = true }, c.RequestAborted);
        (IReadOnlyList<SoundFinding> found, MasterLevels? master) = await SoundAnalysis.AnalyseAsync(parsed, s.Spec, s.Bank, report, c.RequestAborted);
        int notBuilt = report.Blocks.Count(r => r.TakeId is null);
        return Ok(new
        {
            ok = true,
            notBuilt,
            findings = found.Select(f => new { f.Severity, f.Code, f.Block, f.Message, f.Fix }),
            master = master is null ? null : new { master.PeakDbfs, TruePeakDb = double.IsFinite(master.TruePeakDb) ? master.TruePeakDb : (double?)null, master.RmsDbfs, master.Lufs },
        });
    }

    /// <summary>Applies the fix of a sound check finding. (POST /api/sound-check/fix)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SoundCheckFix(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        DocSession d = await s.DocAsync(Str(b, "path"), c.RequestAborted);
        string fix = Str(b, "fix"), block = Str(b, "block");
        string text;
        lock (d)
        {
            text = d.Text;
        }

        string? failure;
        string? next = fix == "normalize"
            ? Edits.InsertEffectAfter(text, s.Spec, block, "normalize", block + "-normalize", [("peak", "-3")], out failure)
            : fix.StartsWith("volume:", StringComparison.Ordinal)
                ? Edits.InsertEffectAfter(text, s.Spec, block, "volume", block + "-lower", [("gain", fix["volume:".Length..])], out failure)
                : Fail("Unknown fix.", out failure);
        if (next is null)
        {
            throw new AmpleException("AMP5286", failure ?? "The fix could not be put into the song.");
        }

        string fixedText = next;
        ChangeDoc(d, b, versionRequired: false, basis: text, _ => fixedText, events);
        return Ok(DocView(d, s.Parse(d), s));
    }

    /// <summary>The route /api/build/text. (POST /api/build/text)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> BuildText(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        AmpleDocument parsed = s.Modules().ParseExpanded(Str(b, "text"), s.Spec);
        if (parsed.Diagnostics.Any(x => x.Severity == Severity.Error))
        {
            throw new AmpleException("AMP5287", "The text has errors; fix them first.");
        }

        string? only = Opt(b, "only");
        IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(c.RequestAborted);
        ControlService control = s.NewControl(parsed, renderers);
        string intent = Opt(b, "intent") == "bake" ? "bake" : "preview";
        BuildOptions options = new(intent, null, string.IsNullOrWhiteSpace(only) ? null : only, 0, renderers, (block, status) => { }, control, null, detail => { })
        {
            ModuleSources = s.ModuleSources(),
        };
        BuildReport report = await s.Engine.BuildAsync(parsed, options, c.RequestAborted);
        return Ok(new { report.MasterTakeId, blocks = report.Blocks, songBars = s.Engine.SongBars(parsed) });
    }
}
