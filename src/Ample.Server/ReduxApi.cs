using System.Security.Cryptography;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The AMPLE Redux routes (#2544, step 13): storage status, compaction and its preview, the record search and the edit-history lookup. Routes.Declare keeps their
/// registrations (the catalogue and openapi.json are made from those) and calls these handlers; the search helpers move with them.
/// </summary>
internal static class ReduxApi
{
    /// <summary>Aggregate AMPLE Redux storage use and budget thresholds. (GET /api/redux/status)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Status(ProjectSession s, HttpContext c)
    {
        ProjectManifest manifest = ProjectFile.Parse(await File.ReadAllTextAsync(Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), c.RequestAborted));
        long used = await JournalRetention.StorageBytesAsync(s.Context.Fs, s.Root, c.RequestAborted);
        long budget = manifest.Settings.BlackBox.BudgetBytes;
        long warnAt = JournalRetention.WarnAtBytes(budget);
        string state = used >= budget ? "limit" : used >= warnAt ? "warning" : "ok";
        return Ok(new { usedBytes = used, warnAtBytes = warnAt, budgetBytes = budget, state });
    }

    /// <summary>What an explicit compaction would affect. (GET /api/redux/compact-preview)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> CompactPreview(ProjectSession s, HttpContext c)
    {
        ProjectManifest manifest = ProjectFile.Parse(await File.ReadAllTextAsync(Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), c.RequestAborted));
        return Ok(await s.Journal.PreviewCompactionAsync(manifest.Settings.BlackBox, c.RequestAborted));
    }

    /// <summary>Explicitly compacts AMPLE Redux. (POST /api/redux/compact)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Compact(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement b = Obj(await Body(c));
        ProjectManifest manifest = ProjectFile.Parse(await File.ReadAllTextAsync(Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), c.RequestAborted));
        CompactionResult result = await s.Journal.CompactAsync(manifest.Settings.BlackBox, b.GetProperty("expectedSequence").GetInt64(), c.RequestAborted);
        events.Publish("redux.changed", new { kind = "compact" });
        return Ok(result);
    }

    /// <summary>Exact-hash lookup of saved song or module states. (GET /api/redux/edit-history)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> EditHistory(ProjectSession s, HttpContext c)
    {
        string path = c.Request.Query["path"].ToString();
        bool songOrModule = path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".module", StringComparison.OrdinalIgnoreCase);
        bool escapes = Path.IsPathRooted(path) || path.Replace('\\', '/').Split('/').Contains("..", StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(path) || escapes || ProjectPath.IsPrivate(path) || !songOrModule)
            throw new AmpleException("AMP5285", "Edit history is available for project song and module files only.");
        HashSet<string> wanted = new(StringComparer.Ordinal);
        foreach (string? value in c.Request.Query["hash"])
        {
            string hash = value ?? throw new AmpleException("AMP5285", "Each edit-history hash must be a SHA-256 value.");
            if (hash.Length != 64 || hash.Any(character => !Uri.IsHexDigit(character))) throw new AmpleException("AMP5285", "Each edit-history hash must be a SHA-256 value.");
            wanted.Add(hash.ToLowerInvariant());
        }

        if (wanted.Count is < 1 or > 100) throw new AmpleException("AMP5285", "Request between 1 and 100 edit-history hashes at a time.");
        Dictionary<string, (string Ar, DateTimeOffset At)> matches = new(StringComparer.Ordinal);
        long through = s.Journal.Head.Seq, before = through + 1;
        while (wanted.Count > 0)
        {
            IReadOnlyList<JournalRecord> batch = await s.Journal.ReadPageAsync(
                through, before, record => record.Kind == "file.write" && record.Phase == "start" && ReduxRecordPath(record) == path, 200, c.RequestAborted).ConfigureAwait(false);
            if (batch.Count == 0) break;
            foreach (JournalRecord record in batch)
            {
                foreach (string hash in ReduxSongHashes(record, path))
                {
                    if (wanted.Remove(hash)) matches[hash] = (record.CompactArId, record.At);
                }
            }

            before = batch[^1].Seq;
            if (batch.Count < 200) break;
        }

        return Ok(new { records = matches.Select(match => new { ar = match.Value.Ar, at = match.Value.At, hash = match.Key }) });
    }

    /// <summary>The query of a Redux search: scope, references, dates and limit.</summary>
    /// <param name="c">The request.</param>
    /// <param name="defaultScope">The scope when the request names none.</param>
    /// <returns>The query.</returns>
    internal static ReduxArchiveQuery ReduxQuery(HttpContext c, string defaultScope)
    {
        string scope = c.Request.Query["scope"].ToString();
        if (string.IsNullOrWhiteSpace(scope)) scope = defaultScope;
        DateTimeOffset? from = QueryDate(c.Request.Query["from"].ToString(), "from");
        DateTimeOffset? to = QueryDate(c.Request.Query["to"].ToString(), "to");
        int limit = int.TryParse(c.Request.Query["limit"], out int requestedLimit) ? requestedLimit : 50;
        return new ReduxArchiveQuery(scope, c.Request.Query["ar"].ToString(), c.Request.Query["task"].ToString(), c.Request.Query["session"].ToString(),
            c.Request.Query["path"].ToString(), c.Request.Query["block"].ToString(), c.Request.Query["field"].ToString(),
            from, to, c.Request.Query["q"].ToString(), limit, c.Request.Query["cursor"].ToString());
    }

    /// <summary>The records page of a Redux search, as the routes answer it (project scope, or a task context).</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="query">The query.</param>
    /// <param name="taskContext">Whether the search belongs to an AI task.</param>
    /// <returns>The answer object.</returns>
    internal static async Task<object> ReduxSearchView(ProjectSession s, HttpContext c, ReduxArchiveQuery query, bool taskContext)
    {
        bool includePayload = string.Equals(c.Request.Query["includePayload"], "true", StringComparison.OrdinalIgnoreCase);
        if (!taskContext && query.Scope != "project") throw new AmpleException("AMP5285", "Use a task-scoped AMPLE Redux search for task or session scope.");
        ReduxArchivePage page = taskContext
            ? await s.Ai.ReduxSearch(c.Request.Headers["X-Ample-Context"].ToString(), query, c.RequestAborted).ConfigureAwait(false)
            : await ReduxArchive.SearchAsync(s.Journal, query, c.RequestAborted).ConfigureAwait(false);
        if (includePayload && (string.IsNullOrWhiteSpace(query.Reference) || page.Records.Any(r => r.PayloadJson.Length + (r.PreImageJson?.Length ?? 0) > 2_000_000)))
            throw new AmpleException("AMP5285", "Payload detail requires one AR reference and is limited to 2 MB.");
        return new
        {
            through = page.ThroughSequence,
            nextCursor = page.NextCursor,
            records = page.Records.Select(r => includePayload
            ? (object)new { r.Seq, r.ArId, r.CompactArId, r.At, r.Actor, r.Kind, r.Phase, r.Correlation, r.PayloadJson, r.PreImageJson, r.Error }
            : new { r.Seq, r.ArId, r.CompactArId, r.At, r.Actor, r.Kind, r.Phase, r.Correlation })
        };
    }

    private static DateTimeOffset? QueryDate(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        System.Globalization.DateTimeStyles styles = System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal;
        if (!DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, styles, out DateTimeOffset parsed))
            throw new AmpleException("AMP5285", $"The AMPLE Redux {name} timestamp is invalid.");
        return parsed;
    }

    private static string? ReduxRecordPath(JournalRecord record)
    {
        try
        {
            using JsonDocument payload = JsonDocument.Parse(record.PayloadJson);
            return payload.RootElement.TryGetProperty("path", out JsonElement path) && path.ValueKind == JsonValueKind.String ? path.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static IEnumerable<string> ReduxSongHashes(JournalRecord record, string path)
    {
        if (record.PreImageJson is null) yield break;
        JsonDocument image;
        try { image = JsonDocument.Parse(record.PreImageJson); }
        catch (JsonException) { yield break; }
        using (image)
        {
            JsonElement root = image.RootElement;
            if (!root.TryGetProperty("path", out JsonElement imagePath) || imagePath.ValueKind != JsonValueKind.String || imagePath.GetString() != path
                || !root.TryGetProperty("text", out JsonElement text) || text.ValueKind != JsonValueKind.String) yield break;
            yield return Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.GetString() ?? string.Empty)));
        }
    }
}
