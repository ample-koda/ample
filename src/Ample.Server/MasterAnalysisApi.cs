using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Plugins;
using Ample.Plugins.Analysis;
using Ample.Storage.Takes;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The analysis of the master (or of a chosen take) on the web: the list of analysers, start, state, stop, and the approval of an installed analysis plugin. The
/// audio is only ever a take of the project, named by its id; a path is only the song. <see cref="MasterAnalyses"/> holds the limits.
/// </summary>
internal static class MasterAnalysisApi
{
    private const int MaxBody = 16 * 1024;
    private static readonly string[] Usual = ["tempo", "key", "loudness", "spectrum"];

    /// <summary>The analysers and the installed analysis plugins. (GET /api/analysis/analysers)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult Analysers(ProjectSession s)
    {
        return Ok(new
        {
            analysers = s.Analyses.Analyzers.Select(a => new { a.Id, a.Version, a.Description, usual = Usual.Contains(a.Id) }),
            plugins = AnalysisPlugins.Installed(s.AmpleRoot).Select(p => PluginView(s, p)),
            limits = new { s.Analyses.Limits.MaxBytes, s.Analyses.Limits.MaxSeconds, seconds = (int)s.Analyses.TimeLimit.TotalSeconds },
        });
    }

    /// <summary>Starts an analysis. (POST /api/analysis/master)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Start(ProjectSession s, HttpContext c)
    {
        JsonElement b = await SmallBodyAsync(c);
        DiscoveredPlugin? plugin = Text(b, "plugin") is { } id ? Installed(s, id) : null;
        IReadOnlyList<string> kinds = Kinds(s, b, plugin);
        string options = Options(b);
        if (plugin is not null) RequireListed(s, plugin);   // said at once; every file is read when it is started
        DocSession d = await DoctorApi.SongAsync(s, Text(b, "path") ?? string.Empty, c.RequestAborted);
        (string take, bool stale) = Text(b, "take") is { } chosen ? (ChosenTake(s, chosen), false) : await MasterTakeAsync(s, d, c.RequestAborted);
        return Ok(s.Analyses.Start(new MasterAnalysisRequest(d.Path, take, stale, kinds, options, plugin)));
    }

    /// <summary>The state and the results of an analysis. (GET /api/analysis/master)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Status(ProjectSession s, HttpContext c)
    {
        return Ok(s.Analyses.Status(c.Request.Query["job"].ToString()) ?? new { state = "none", running = false });
    }

    /// <summary>Stops an analysis. (POST /api/analysis/cancel)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Cancel(ProjectSession s, HttpContext c)
    {
        return Ok(s.Analyses.Cancel(Text(await SmallBodyAsync(c), "job") ?? string.Empty));
    }

    /// <summary>Approves an installed analysis plugin for this project, exactly as it was shown. (POST /api/analysis/approvals)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Approve(ProjectSession s, HttpContext c)
    {
        JsonElement b = await SmallBodyAsync(c);
        DiscoveredPlugin plugin = Installed(s, Text(b, "plugin") ?? string.Empty);
        if (plugin.Manifest.Needs.Network) throw new AmpleException("AMP5340", $"The analysis plugin '{plugin.Manifest.Id}' needs the network and is not allowed to run here.");
        MachineRequest request = AnalysisPlugins.Request(plugin);
        if (request.Hash != Text(b, "hash")) throw new AmpleException("AMP5373", "The plugin changed since it was shown: read it again.");
        MachineSettings.Approve(s.Root, request, s.Analyses.Approvals);
        return Ok(PluginView(s, plugin));
    }

    /// <summary>The fingerprint of a song's text, to say whether it changed since a build.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The hash.</returns>
    internal static string HashOf(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static object PluginView(ProjectSession s, DiscoveredPlugin p)
    {
        bool network = p.Manifest.Needs.Network;
        MachineRequest? request = null;
        string? problem = network ? "It needs the network, which is not allowed here." : null;
        try
        {
            if (!network) request = AnalysisPlugins.Listed(p);
        }
        catch (AmpleException ex)
        {
            problem = PathText.Clean(s, ex.Message);
        }

        return new
        {
            p.Manifest.Id,
            p.Manifest.Title,
            p.Manifest.Version,
            kinds = AnalysisPlugins.Kinds.Where(k => AnalysisPlugins.Offers(p.Manifest, k)),
            approved = request is not null && MachineSettings.IsApproved(s.Root, request, s.Analyses.Approvals),
            hash = request?.Hash,
            asks = request?.Values.Select(v => new { name = v.Key, value = PathText.Clean(s, v.Value) }),
            problem,
        };
    }

    // the early answer of a start; the decision is AnalysisPlugins.RequireApproved, just before the plugin starts
    private static void RequireListed(ProjectSession s, DiscoveredPlugin plugin)
    {
        if (plugin.Manifest.Needs.Network || !MachineSettings.IsApproved(s.Root, AnalysisPlugins.Listed(plugin), s.Analyses.Approvals))
        {
            AnalysisPlugins.RequireApproved(s.Root, plugin, s.Analyses.Approvals);
        }
    }

    private static DiscoveredPlugin Installed(ProjectSession s, string id) =>
        AnalysisPlugins.Installed(s.AmpleRoot).FirstOrDefault(p => p.Manifest.Id == id) ?? throw new AmpleException("AMP5344", "There is no installed analysis plugin with that name.");

    private static async Task<JsonElement> SmallBodyAsync(HttpContext c)
    {
        if (c.Request.ContentLength > MaxBody) throw new AmpleException("AMP5346", "The request is too large.");
        byte[] bytes;
        try
        {
            bytes = await ReadBodyAsync(c, MaxBody);
        }
        catch (Exception ex) when (ex is AmpleException or BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
        {
            throw new AmpleException("AMP5346", "The request is too large.");
        }

        using JsonDocument body = JsonDocument.Parse(bytes);
        return body.RootElement.ValueKind == JsonValueKind.Object ? body.RootElement.Clone() : throw new AmpleException("AMP5285", "The request must be a JSON object.");
    }

    private static string? Text(JsonElement b, string name) => !b.TryGetProperty(name, out JsonElement v) || v.ValueKind == JsonValueKind.Null
        ? null
        : v.ValueKind == JsonValueKind.String ? v.GetString() : throw new AmpleException("AMP5285", $"'{name}' must be a text.");

    private static string[] Kinds(ProjectSession s, JsonElement b, DiscoveredPlugin? plugin)
    {
        string[] known = plugin is null ? [.. s.Analyses.Analyzers.Select(a => a.Id)] : [.. AnalysisPlugins.Kinds.Where(k => AnalysisPlugins.Offers(plugin.Manifest, k))];
        if (!b.TryGetProperty("analysers", out JsonElement asked) || asked.ValueKind == JsonValueKind.Null) return plugin is null ? [.. known.Where(Usual.Contains)] : known;
        if (asked.ValueKind != JsonValueKind.Array || asked.GetArrayLength() is < 1 or > 16 || asked.EnumerateArray().Any(a => a.ValueKind != JsonValueKind.String))
        {
            throw new AmpleException("AMP5285", "'analysers' must be a list of analyser names.");
        }

        string[] kinds = [.. asked.EnumerateArray().Select(a => a.GetString()!).Distinct(StringComparer.Ordinal)];
        // the unknown name is not repeated: it is text of the request
        return kinds.All(known.Contains) ? kinds : throw new AmpleException("AMP5341", $"There is no such analyser. Known: {string.Join(", ", known)}.");
    }

    // only the tempo can be given; the JSON the analysers get is made here, so nothing else of the request reaches them (or a plugin)
    private static string Options(JsonElement b)
    {
        if (!b.TryGetProperty("tempo", out JsonElement tempo) || tempo.ValueKind == JsonValueKind.Null) return "{}";
        if (tempo.ValueKind != JsonValueKind.Number || !tempo.TryGetDouble(out double bpm) || bpm is not (>= 20 and <= 400))
        {
            throw new AmpleException("AMP5285", "'tempo' must be a number from 20 to 400.");
        }

        return "{\"tempo\":" + bpm.ToString("0.###", CultureInfo.InvariantCulture) + "}";
    }

    // any take of the project, also one that another song made: takes are named by their content and songs share them, so none belongs to one song.
    // The project is the boundary (as for /api/takes/{id}); the path only says which song the page has open
    private static string ChosenTake(ProjectSession s, string id)
    {
        if (!Takebank.IsId(id)) throw new AmpleException("AMP5223", "That is not the id of a take.");
        return s.Bank.GetTake(id).TakeId;
    }

    // the master of the last whole build of this session; after a restart the takes on the disk are asked (a plan, nothing is rendered)
    private static async Task<(string Take, bool Stale)> MasterTakeAsync(ProjectSession s, DocSession d, CancellationToken cancellationToken)
    {
        string text;
        lock (d)
        {
            text = d.Text;
        }

        if (s.MasterTakes.TryGetValue(d.Path, out (string Take, string TextHash) built))
        {
            try
            {
                return (s.Bank.GetTake(built.Take).TakeId, built.TextHash != HashOf(text));
            }
            catch (AmpleException)
            {
                s.MasterTakes.TryRemove(d.Path, out _);   // cleaned up since
            }
        }

        AmpleDocument parsed = s.ParseExpanded(d, cancellationToken);
        if (!parsed.Diagnostics.Any(x => x.Severity == Severity.Error))
        {
            IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(cancellationToken).ConfigureAwait(false);
            ControlService control = s.NewControl(parsed, renderers);
            BuildOptions plan = new("bake", null, null, 0, renderers, null, control, null, null) { PlanOnly = true };
            BuildReport report = await s.Engine.BuildAsync(parsed, plan, cancellationToken).ConfigureAwait(false);
            if (report.MasterTakeId is { } found) return (found, false);
        }

        throw new AmpleException("AMP5342", "Build the song first: there is no master to analyse yet.");
    }
}
