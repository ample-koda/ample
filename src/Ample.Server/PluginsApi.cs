using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The plugin routes (#2544, step 15): the plugins that are found, the GPU status and release, the approvals of what a project asks of this machine,
/// and the plugin settings. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class PluginsApi
{
    /// <summary>The plugins that are found and any problems with them. (GET /api/plugins)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult List(ProjectSession s)
    {
        (IReadOnlyList<Ample.Plugins.DiscoveredPlugin> plugins, IReadOnlyList<string> problems) = Ample.Plugins.PluginHost.Discover(InstalledPluginFolders(s.AmpleRoot));
        return Ok(new
        {
            plugins = plugins.Select(p => new
            {
                p.Manifest.Id,
                p.Manifest.Title,
                p.Manifest.Version,
                p.Manifest.Kind,
                p.Manifest.Determinism,
                p.Manifest.Blocks,
                analyses = p.Manifest.Analyses,
                p.Manifest.Needs,
                settingsSchema = JsonDocument.Parse(p.Manifest.SettingsSchemaJson).RootElement
            }),
            problems
        });
    }

    /// <summary>The free and total GPU memory and the plugin processes kept warm. (GET /api/gpu)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult GpuStatus(ProjectSession s)
    {
        return Ok(s.GpuStatus());
    }

    /// <summary>Stops the kept-warm plugin processes now. (POST /api/gpu/release)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult GpuRelease(ProjectSession s)
    {
        return Ok(new { released = s.ReleaseGpu() });
    }

    /// <summary>What this project asks of this machine for its plugins and nobody approved yet. (GET /api/plugins/approvals)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult PendingApprovals(ProjectSession s)
    {
        return Ok(new { pending = s.PendingPluginApprovals().Select(r => new { plugin = r.Plugin, hash = r.Hash, text = Ample.Plugins.MachineSettings.Describe(r) }).ToArray() });
    }

    /// <summary>Approves, on this machine, exactly what was shown. (POST /api/plugins/approvals)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Approve(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string plugin = Str(b, "plugin"), hash = Str(b, "hash");
        Ample.Plugins.MachineRequest request = s.PendingPluginApprovals().FirstOrDefault(r => r.Plugin == plugin && r.Hash == hash)
            ?? throw new AmpleException("AMP5373", "The settings changed since they were shown: read them again.");
        Ample.Plugins.MachineSettings.Approve(s.Root, request);
        s.ForgetRenderers();
        return Ok(new { plugin, approved = true });
    }

    /// <summary>The settings schema of a plugin and the values stored in this project. (GET /api/plugins/settings)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult GetSettings(ProjectSession s, HttpContext c)
    {
        string id = c.Request.Query["id"].ToString();
        (IReadOnlyList<Ample.Plugins.DiscoveredPlugin> plugins, _) = Ample.Plugins.PluginHost.Discover([Path.Combine(s.AmpleRoot, "plugins")]);
        Ample.Plugins.DiscoveredPlugin p = plugins.FirstOrDefault(x => x.Manifest.Id == id) ?? throw new AmpleException("AMP5243", $"There is no plugin '{id}'.");
        (IReadOnlyList<string> errors, string filled) = Ample.Plugins.SettingsValidator.Validate(p.Manifest.SettingsSchemaJson, s.PluginSettingsJson(id));
        return Ok(new { id, schema = JsonDocument.Parse(p.Manifest.SettingsSchemaJson).RootElement, values = JsonDocument.Parse(filled).RootElement, errors });
    }

    /// <summary>Validates and stores the settings of a plugin in the project. (PUT /api/plugins/settings)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> PutSettings(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        string id = Str(b, "id");
        (IReadOnlyList<Ample.Plugins.DiscoveredPlugin> plugins, _) = Ample.Plugins.PluginHost.Discover([Path.Combine(s.AmpleRoot, "plugins")]);
        Ample.Plugins.DiscoveredPlugin p = plugins.FirstOrDefault(x => x.Manifest.Id == id) ?? throw new AmpleException("AMP5243", $"There is no plugin '{id}'.");
        string values = b.GetProperty("values").GetRawText();
        (IReadOnlyList<string> errors, string filled) = Ample.Plugins.SettingsValidator.Validate(p.Manifest.SettingsSchemaJson, values);
        if (errors.Count > 0)
        {
            throw new AmpleException("AMP5279", "The settings are not valid: " + string.Join("; ", errors));
        }

        string file = Path.Combine(s.Root, ".ample", "plugin-settings.json");
        JsonObject all;
        try { all = File.Exists(file) && StrictJson.Parse(File.ReadAllText(file)) is JsonObject existing ? existing : []; }
        catch (JsonException ex)
        {
            throw new AmpleException("AMP5279", $"{ProjectSession.PluginSettingsFile} cannot be read, so it is not written over: {ex.Message}");
        }

        all[id] = JsonNode.Parse(filled);
        await s.Bus.ExecuteAsync(new WriteFileCommand(ProjectSession.PluginSettingsFile, all.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n"), c.RequestAborted);
        s.ForgetRenderers();
        events.Publish("plugins.changed", new { id });
        return Ok(new { id, values = JsonDocument.Parse(filled).RootElement });
    }

    /// <summary>The route /api/ace/models. (GET /api/ace/models)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ListAceModels(ProjectSession s, HttpContext c)
    {
        return Ok(await AceModels.ListAsync(s, c.RequestAborted));
    }
}
