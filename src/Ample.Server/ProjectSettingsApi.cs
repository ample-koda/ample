using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The project settings routes (#2544, step 8): first run, the faer status, the settings, the interface state and the automatic
/// checkpoints. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class ProjectSettingsApi
{
    /// <summary>Whether the project still shows its first run. (GET /api/project/first-run)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> FirstRun(ProjectSession s, HttpContext c)
    {
        FirstRunSettings first = (await ReadManifest(s, c.RequestAborted)).Settings.FirstRun;
        return Ok(new { pending = first.Pending, origin = first.Origin, wizardVersion = FirstRunSettings.WizardVersion, doneVersion = first.DoneVersion, doneAt = first.DoneAt });
    }

    /// <summary>Marks the first run as done. (POST /api/project/first-run/complete)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> CompleteFirstRun(ProjectSession s, HttpContext c)
    {
        ProjectManifest m = await ReadManifest(s, c.RequestAborted);
        FirstRunSettings first = m.Settings.FirstRun;
        string? start = c.Request.HasJsonContentType() && c.Request.ContentLength != 0 ? Opt(await Body(c), "start") : null;
        if (start is not (null or "demo" or SongTemplates.BeatId)) throw new AmpleException("AMP5285", "A new project starts with demo or beat.");
        // the Beat of the first start: only for a project that was made just now, and only once (a second call finds the song)
        string? beat = null;
        if (start == SongTemplates.BeatId && first.Origin == "new")
        {
            beat = SongTemplates.BeatId + ".amplet";
            if (first.Pending && !File.Exists(ProjectPath.Resolve(s.Fs, s.Root, beat))) await CreateSongAsync(s, SongTemplates.BeatId, SongTemplates.BeatId, c.RequestAborted);
            if (!File.Exists(ProjectPath.Resolve(s.Fs, s.Root, beat))) beat = null;
        }

        if (first.Pending) await s.Bus.ExecuteAsync(new SetSettingsCommand(m.Settings with { FirstRun = first.Completed(DateTimeOffset.UtcNow) }), c.RequestAborted);
        bool demo = first.Origin == "new" && File.Exists(Path.Combine(s.Root, Ample.Storage.Projects.DemoSongRules.FileName));
        if (beat is not null) return Ok(new { pending = false, origin = first.Origin, open = beat, play = false });
        return Ok(new { pending = false, origin = first.Origin, open = demo ? Ample.Storage.Projects.DemoSongRules.FileName : null, play = demo });
    }

    /// <summary>The state of faer. (GET /api/faer/status)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> FaerStatus(ProjectSession s, HttpContext c)
    {
        Ample.Plugins.FaerProfile? profile = Ample.Plugins.FaerProfile.LoadLocal();
        if (profile is null) return Ok(new { configured = false, connected = false });
        try
        {
            using Ample.Plugins.FaerClient client = profile.CreateClient();
            JsonElement status = await client.StatusAsync(c.RequestAborted);
            return Ok(new { configured = true, connected = true, status });
        }
        catch (Exception ex) when (ex is HttpRequestException or CryptographicException)
        {
            return Ok(new { configured = true, connected = false });
        }
    }

    /// <summary>Saves the project settings. (POST /api/project/settings)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveSettings(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ProjectManifest m = await ProjectFile.LoadAsync(Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), c.RequestAborted);
        ProjectSettings old = m.Settings;
        BlackBoxSettings bb = new(
            b.TryGetProperty("blackBoxBudget", out JsonElement budget) ? budget.GetInt64() : old.BlackBox.BudgetBytes,
            b.TryGetProperty("fullDetailDays", out JsonElement full) ? full.GetInt32() : old.BlackBox.FullDetailDays,
            b.TryGetProperty("thinnedDays", out JsonElement thin) ? thin.GetInt32() : old.BlackBox.ThinnedDays);
        if (bb.BudgetBytes < 1024 * 1024 || bb.FullDetailDays < 1 || bb.ThinnedDays < bb.FullDetailDays)
        {
            throw new AmpleException("AMP5285", "The AMPLE Redux budget must be at least 1 MiB and the thinned period at least as long as the full detail period.");
        }

        ProjectPanelSettings panel = old.ProjectPanel;
        if (b.TryGetProperty("projectPanel", out JsonElement panelJson))
        {
            string[] allowed = ["name", "kind", "size", "length", "modified", "usedBy", "path", "sha256"];
            ProjectPanelColumn[] columns = panelJson.GetProperty("columns").EnumerateArray()
                .Select(column => new ProjectPanelColumn(column.GetProperty("id").GetString()!, column.GetProperty("width").GetInt32()))
                .ToArray();
            panel = new ProjectPanelSettings(
                panelJson.GetProperty("view").GetString()!,
                panelJson.GetProperty("tileSize").GetInt32(),
                panelJson.GetProperty("sortColumn").GetString()!,
                panelJson.GetProperty("sortDescending").GetBoolean(),
                columns);
            if (panel.View is not ("tiles" or "details")
                || panel.TileSize is < 0 or > 4
                || !allowed.Contains(panel.SortColumn, StringComparer.Ordinal)
                || panel.Columns.Count is < 1 or > 8
                || panel.Columns.Any(column => !allowed.Contains(column.Id, StringComparer.Ordinal) || column.Width is < 72 or > 640)
                || panel.Columns.Select(column => column.Id).Distinct(StringComparer.Ordinal).Count() != panel.Columns.Count)
                throw new AmpleException("AMP5285", "The Project panel layout contains an unsupported view, column, width or size.");
        }

        FaerRoutes faer = old.Faer;
        if (b.TryGetProperty("faer", out JsonElement faerJson))
        {
            // the default models are kept when the request does not mention them, cleared when they are empty; a model that is not a family or a .gguf name is refused (AMP5383)
            faer = new FaerRoutes(faerJson.GetProperty("song").GetString()!, faerJson.GetProperty("voice").GetString()!, faerJson.GetProperty("separation").GetString()!)
            {
                SongModel = DefaultModel(faerJson, "songModel", "ace-music", old.Faer.SongModel),
                VoiceModel = DefaultModel(faerJson, "voiceModel", "ai-voice", old.Faer.VoiceModel),
            };
            if (new[] { faer.Song, faer.Voice }.Any(route => route is not ("local" or "faer" or "faer-else-local")) || faer.Separation is not ("local" or "faer"))
            {
                throw new AmpleException("AMP5285", "Faer routes must be local or faer (the song and the voice may also be faer-else-local).");
            }
        }

        KodaSettings koda = old.Koda;
        if (b.TryGetProperty("koda", out JsonElement kodaJson))
        {
            if (kodaJson.TryGetProperty("language", out JsonElement kodaLanguage))
            {
                if (!KodaSettings.IsKnown(kodaLanguage.GetString())) throw new AmpleException("AMP5285", "Koda speaks en or nl.");
                koda = koda with { Language = kodaLanguage.GetString()! };
            }

            // the model and the thinking level Koda starts with (explicitly chosen in its menu; empty: the setting of the assistant)
            if (kodaJson.TryGetProperty("model", out JsonElement kodaModel) && kodaModel.ValueKind == JsonValueKind.String)
            {
                string model = kodaModel.GetString()!.Trim();
                if (model.Length > 100 || model.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_' or ':' or '/'))) throw new AmpleException("AMP5285", "That is not a model name.");
                koda = koda with { Model = model };
            }

            if (kodaJson.TryGetProperty("effort", out JsonElement kodaEffort) && kodaEffort.ValueKind == JsonValueKind.String)
            {
                string effort = kodaEffort.GetString()!.Trim();
                if (effort is not ("" or "default" or "minimal" or "low" or "medium" or "high" or "xhigh"))
                {
                    throw new AmpleException("AMP5285", "The thinking level is default, low, medium, high or xhigh.");
                }
                koda = koda with { Effort = effort };
            }
        }

        if (b.TryGetProperty("braveSearchApiKey", out JsonElement braveKey) && braveKey.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(braveKey.GetString()))
        {
            AiProjectSecretStore.Save(s.Library.Home, m.Id, braveKey.GetString()!.Trim());
        }
        if (b.TryGetProperty("clearBraveSearchApiKey", out JsonElement clearBraveKey) && clearBraveKey.ValueKind == JsonValueKind.True) AiProjectSecretStore.Clear(s.Library.Home, m.Id);
        AiAssistantSettings ai = old.Ai with
        {
            ExposeTakebankCache = b.TryGetProperty("exposeTakebankCache", out JsonElement exposeCache) ? exposeCache.GetBoolean() : old.Ai.ExposeTakebankCache,
        };
        int? parallelism = old.BuildParallelism;
        if (b.TryGetProperty("buildParallelism", out JsonElement parallelismJson))
        {
            if (parallelismJson.ValueKind == JsonValueKind.Null)
            {
                parallelism = null;
            }
            else if (parallelismJson.ValueKind == JsonValueKind.Number
                && parallelismJson.TryGetInt32(out int asked)
                && asked >= 1
                && (asked <= Ample.Engine.Engine.BuildParallelism.ServerLimit || asked == old.BuildParallelism))
            {
                parallelism = asked;
            }
            else
            {
                throw new AmpleException(
                    "AMP5941",
                    $"The build parallelism must be a whole number from 1 to {Ample.Engine.Engine.BuildParallelism.ServerLimit} (what this server allows), or null for the number of the server.");
            }
        }

        bool safePlugins = old.SafePluginMode;
        if (b.TryGetProperty("safePluginMode", out JsonElement safeJson))
        {
            if (safeJson.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new AmpleException("AMP5285", "Safe mode is true or false.");
            safePlugins = safeJson.ValueKind == JsonValueKind.True;
        }

        string? workflow = old.Workflow;
        if (b.TryGetProperty("workflow", out JsonElement workflowJson))
        {
            // how the Studio is laid out for this project: "ample", "nectar", or null for no preference
            if (workflowJson.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)
                || (workflowJson.ValueKind == JsonValueKind.String && ProjectWorkflows.Known(workflowJson.GetString()) is null))
            {
                throw new AmpleException("AMP5285", "The workflow of a project is ample, nectar or null.");
            }

            workflow = workflowJson.ValueKind == JsonValueKind.Null ? null : workflowJson.GetString();
        }

        string manyLines = old.ManyLines;
        if (b.TryGetProperty("manyLines", out JsonElement manyJson))
        {
            // how the Playlist and the mixer show a song with many lines
            if (manyJson.ValueKind != JsonValueKind.String || !ProjectManyLines.All.Contains(manyJson.GetString()!)) throw new AmpleException("AMP5285", "Many lines is auto, open or sounding.");
            manyLines = manyJson.GetString()!;
        }

        string blockWaves = old.BlockWaves;
        if (b.TryGetProperty("blockWaves", out JsonElement wavesJson))
        {
            if (wavesJson.ValueKind != JsonValueKind.String || !ProjectBlockWaves.All.Contains(wavesJson.GetString()!))
                throw new AmpleException("AMP5285", "Block waves is " + string.Join(", ", ProjectBlockWaves.All) + ".");
            blockWaves = wavesJson.GetString()!;
        }

        string liveNotReady = old.LiveNotReady;
        if (b.TryGetProperty("liveNotReady", out JsonElement lateJson))
        {
            // an unknown value is refused, never written
            if (lateJson.ValueKind != JsonValueKind.String || !ProjectLiveNotReady.All.Contains(lateJson.GetString()!))
                throw new AmpleException("AMP5285", ProjectLiveNotReady.Label + " is " + string.Join(", ", ProjectLiveNotReady.All) + ".");
            liveNotReady = lateJson.GetString()!;
        }

        int manyFrom = old.ManyLinesFrom;
        if (b.TryGetProperty("manyLinesFrom", out JsonElement fromJson))
        {
            if (fromJson.ValueKind != JsonValueKind.Number || !fromJson.TryGetInt32(out manyFrom) || manyFrom is < ProjectManyLines.LeastFrom or > ProjectManyLines.MostFrom)
            {
                throw new AmpleException("AMP5285", $"Many lines begins at {ProjectManyLines.LeastFrom} to {ProjectManyLines.MostFrom} lines.");
            }
        }

        ProjectSettings next = old with
        {
            ManyLines = manyLines,
            ManyLinesFrom = manyFrom,
            BlockWaves = blockWaves,
            LiveNotReady = liveNotReady,
            Workflow = workflow,
            SafePluginMode = safePlugins,
            BuildParallelism = parallelism,
            BlackBox = bb,
            DefaultEngine = b.TryGetProperty("defaultEngine", out JsonElement e) && e.ValueKind is JsonValueKind.String or JsonValueKind.Null
                ? (string.IsNullOrWhiteSpace(e.GetString()) ? null : e.GetString())
                : old.DefaultEngine,
            ProjectPanel = panel,
            Faer = faer,
            Koda = koda,
            Ai = ai,
        };
        await s.Bus.ExecuteAsync(new SetSettingsCommand(next, old), c.RequestAborted);
        if (b.TryGetProperty("webWithoutApproval", out JsonElement webFree))
        {
            ProjectAccessStore.Update(s.Root, r => r with { WebWithoutApproval = webFree.ValueKind == JsonValueKind.True });
        }

        return Ok(new { saved = true });
    }

    /// <summary>The saved state of the interface. (GET /api/project/ui-state)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> UiState(ProjectSession s, HttpContext c)
    {
        string file = Path.Combine(s.Root, ProjectLayout.AmpleFolder, "ui-state.json");
        return Ok(File.Exists(file) ? JsonDocument.Parse(await File.ReadAllTextAsync(file, c.RequestAborted)).RootElement.Clone() : JsonDocument.Parse("{}").RootElement.Clone());
    }

    /// <summary>Saves the state of the interface. (POST /api/project/ui-state)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveUiState(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        if (b.ValueKind != JsonValueKind.Object) throw new AmpleException("AMP5243", "The Studio state is a JSON object.");
        string text = b.GetRawText();
        if (text.Length > 262144) throw new AmpleException("AMP5243", "The Studio state is larger than 256 KB.");
        string file = Path.Combine(s.Root, ProjectLayout.AmpleFolder, "ui-state.json");
        PrivateFile.ReplaceText(s.Root, file, text);   // a link in its place is replaced, not followed (finding 221)
        return Ok(new { saved = true });
    }

    /// <summary>Sets the automatic checkpoints. (POST /api/project/auto-checkpoint)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveAutoCheckpoint(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ProjectManifest m = await ProjectFile.LoadAsync(Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), c.RequestAborted);
        AutoCheckpointSettings old = m.Settings.AutoCheckpoint;
        AutoCheckpointSettings next = new(b.TryGetProperty("enabled", out JsonElement e) ? e.GetBoolean() : old.Enabled, b.TryGetProperty("minutes", out JsonElement mi) ? mi.GetInt32() : old.Minutes);
        if (!AutoCheckpointSettings.Steps.Contains(next.Minutes))
        {
            throw new AmpleException("AMP5285", "The autosave interval must be one of: " + string.Join(", ", AutoCheckpointSettings.Steps) + " minutes.");
        }

        await s.Bus.ExecuteAsync(new SetSettingsCommand(m.Settings with { AutoCheckpoint = next }), c.RequestAborted);
        return Ok(new { enabled = next.Enabled, minutes = next.Minutes, steps = AutoCheckpointSettings.Steps });
    }

    /// <summary>The route /api/project/settings. (GET /api/project/settings)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult GetSettings(ProjectSession s)
    {
        ProjectManifest m = ProjectFile.Load(Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile));
        (bool Project, bool Server, string Source) braveStatus = AiService.BraveKeyStatus(s.Library.Home, m.Id);
        return Ok(new
        {
            m.Name,
            masterSeed = m.MasterSeed,
            m.Settings.BlackBox,
            m.Settings.Mounts,
            m.Settings.DefaultEngine,
            m.Settings.ProjectPanel,
            m.Settings.Faer,
            koda = m.Settings.Koda,
            buildParallelism = m.Settings.BuildParallelism,
            parallelismLimit = Ample.Engine.Engine.BuildParallelism.ServerLimit,
            cores = Ample.Engine.Engine.BuildParallelism.Cores,
            ai = AiProjectSettings.Of(m.Settings.Ai, s.Root),
            safePluginMode = m.Settings.SafePluginMode,
            workflow = m.Settings.Workflow,
            manyLines = m.Settings.ManyLines,
            manyLinesFrom = m.Settings.ManyLinesFrom,
            blockWaves = m.Settings.BlockWaves,
            liveNotReady = m.Settings.LiveNotReady,
            liveNotReadyChoices = new
            {
                label = ProjectLiveNotReady.Label,
                help = ProjectLiveNotReady.Help,
                values = ProjectLiveNotReady.Choices.Select(c => new { value = c.Value, label = c.Label, help = c.Help }),
            },
            language = new   // the layers a parse of a song of this project reads, for a Studio that has only a mirror of the project
            {
                capabilities = m.Settings.Capabilities,
                limits = m.Settings.Limits,
                experimental = s.ExperimentalAllowed ? m.Settings.Experimental : [],
                strict = m.Settings.Strict,
                observation = m.Settings.Observation,
            },
            braveSearchKeyStoreAvailable = OperatingSystem.IsWindows(),
            braveSearchKeyConfigured = braveStatus.Source != "none",
            braveSearchProjectKey = braveStatus.Project,
            braveSearchServerKey = braveStatus.Server,
            braveSearchSource = braveStatus.Source,
        });
    }

    /// <summary>The route /api/project/auto-checkpoint. (GET /api/project/auto-checkpoint)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult GetAutoCheckpoint(ProjectSession s)
    {
        AutoCheckpointSettings config = AutoCheckpoint.Read(s.Root);
        return Ok(new { enabled = config.Enabled, minutes = config.Minutes, steps = AutoCheckpointSettings.Steps });
    }

    /// <summary>The route /api/beats. (GET /api/beats)</summary>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Beats(HttpContext c)
    {
        JsonObject query = [];
        foreach ((string key, Microsoft.Extensions.Primitives.StringValues value) in c.Request.Query)
        {
            query[key] = value.ToString();
        }

        return Ok(Ample.Audio.Engine.BeatsCatalog.Run(query));
    }

    /// <summary>The route /api/sample-sources. (GET /api/sample-sources)</summary>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult SampleSources(HttpContext c)
    {
        return Ok(Ample.Audio.Engine.SampleSources.Run(new JsonObject { ["text"] = c.Request.Query["text"].ToString() }));
    }
}
